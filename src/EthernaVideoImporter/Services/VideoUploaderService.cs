// Copyright 2022-present Etherna SA
// This file is part of Etherna Video Importer.
// 
// Etherna Video Importer is free software: you can redistribute it and/or modify it under the terms of the
// GNU Affero General Public License as published by the Free Software Foundation,
// either version 3 of the License, or (at your option) any later version.
// 
// Etherna Video Importer is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY;
// without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See the GNU Affero General Public License for more details.
// 
// You should have received a copy of the GNU Affero General Public License along with Etherna Video Importer.
// If not, see <https://www.gnu.org/licenses/>.

using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.SwarmSdk.Exceptions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Hashing.Postage;
using Etherna.SwarmSdk.Hashing.Signer;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.Receipts;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Utilities;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    internal sealed class VideoUploaderService(
        IAppVersionService appVersionService,
        IChunkService chunkService,
        IEthernaUserIndexClient ethernaIndexClient,
        IGatewayService gatewayService,
        Hasher hasher,
        IIoService ioService,
        VideoUploaderServiceOptions options,
        IReceiptService receiptService,
        TimeProvider timeProvider,
        IVideoManifestService videoManifestService,
        IVideoMappingService videoMappingService)
        : IVideoUploaderService
    {
        // Const.
        private const int BeeMaxRetry = 10;
        public const ushort ChunkBatchMaxSize = 500;

        /// <summary>
        /// The time that a postage batch bought by a run before must still last to be used again, as a fraction of the
        /// one that a new batch is bought for
        /// </summary>
        public const double MinReusedPostageBatchTtlFactor = 0.5;
        private readonly TimeSpan UploadRetryTimeSpan = TimeSpan.FromSeconds(5);

        // Public methods.
        public async Task CreateContentChunksAsync(
            SourceVideo video,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(video);

            //every chunk of the directory is uploaded: none stays of another encoding
            projectDirectory.ChunksDirectory.DeleteIfExists();
            var chunksStore = new LocalDirectoryChunkStore(
                projectDirectory.ChunksDirectory.ContentDir.CreateDirectory().FullName);

            //one issuer counts the chunks of every file in the buckets of a postage batch: the compaction places each
            //chunk in the bucket with the fewest of them all, and not of its file alone, which would spread nothing
            var stampIssuer = new PostageStampIssuer(PostageBatch.MaxDepthInstance);

            //video source files, exclude already uploaded Swarm files
            var hlsEncoding = video.VideoEncoding as HlsVideoEncoding;
            if (hlsEncoding is { MasterFile.SwarmReference: null })
            {
                ioService.WriteLine($"Creating chunks of master playlist in progress...");
                await CreateFileChunksAsync(hlsEncoding.MasterFile, chunksStore, stampIssuer, cancellationToken);
            }
            foreach (var variant in video.VideoEncoding.Variants.Where(v => v.EntryFile.SwarmReference is null))
            {
                ioService.WriteLine($"Creating chunks of {variant.QualityLabel} video variant in progress...");
                
                //common entry file
                await CreateFileChunksAsync(variant.EntryFile, chunksStore, stampIssuer, cancellationToken);
                
                //additional files.
                switch (variant)
                {
                    case HlsVideoVariant hlsVariant:
                        foreach (var mediaFile in hlsVariant.MediaFiles)
                            await CreateFileChunksAsync(mediaFile, chunksStore, stampIssuer, cancellationToken);
                        break;
                    case SingleFileVideoVariant: break;
                    default: throw new InvalidOperationException();
                }
            }

            //the other streams of an HLS encoding, as the audio rendition that its variants share: without them the
            //video misses what its master playlist lists, and is muted. A file that another stream lists too, as the
            //segments of a variant in its i-frame playlist, is already in chunks
            if (hlsEncoding is not null)
                foreach (var otherStream in hlsEncoding.Renditions
                             .Concat<HlsStreamBase>(hlsEncoding.AudioVariants)
                             .Concat(hlsEncoding.IFramePlaylists)
                             .Where(s => s.PlaylistFile.SwarmReference is null))
                {
                    var streamName = otherStream switch
                    {
                        HlsAudioVariant => "audio variant",
                        HlsIFramePlaylist => "i-frame playlist",
                        HlsRendition { Type: HlsRenditionType.Audio } => "audio rendition",
                        HlsRendition { Type: HlsRenditionType.Subtitles } => "subtitles rendition",
                        HlsRendition => "video rendition",
                        _ => throw new InvalidOperationException()
                    };
                    ioService.WriteLine($"Creating chunks of {streamName} in progress...");

                    foreach (var file in otherStream.MediaFiles.Prepend(otherStream.PlaylistFile)
                                 .Where(f => f.SwarmReference is null))
                        await CreateFileChunksAsync(file, chunksStore, stampIssuer, cancellationToken);
                }
            
            //thumbnail source files, exclude already uploaded Swarm files 
            ioService.WriteLine($"Creating chunks of thumbnail in progress...");
            foreach (var thumbnailFile in video.ThumbnailFiles.Where(f => f.SwarmReference is null))
                await CreateFileChunksAsync(thumbnailFile, chunksStore, stampIssuer, cancellationToken);
            
            //subtitle source files, exclude already uploaded Swarm files 
            ioService.WriteLine($"Creating chunks of subtitles in progress...");
            foreach (var subtitleFile in video.SubtitleFiles.Where(f => f.SwarmReference is null))
                await CreateFileChunksAsync(subtitleFile, chunksStore, stampIssuer, cancellationToken);
        }

        public async Task FundPinningAsync(SwarmReference videoManifestReference, CancellationToken cancellationToken)
        {
            for (int i = 0; i < BeeMaxRetry; i++)
            {
                try
                {
                    //in dry mode the gateway pins nothing, and answers as when it doesn't find the video
                    var isVideoFound = await gatewayService.CreatePinAsync(
                        videoManifestReference,
                        cancellationToken: cancellationToken);
                    if (isVideoFound || gatewayService.IsDryMode)
                        ioService.WriteLine("Funded video pinning");
                    else
                        ioService.WriteErrorLine("Error funding video pinning: the video was not found");

                    break;
                }
                catch (Exception e) when (e.FindSessionEnded() is null && !cancellationToken.IsCancellationRequested)
                {
                    ioService.WriteErrorLine("Error funding video pinning");
                    ioService.WriteException(e);

                    if (i + 1 < BeeMaxRetry)
                    {
                        ioService.WriteLine("Retry...");
                        await Task.Delay(UploadRetryTimeSpan, cancellationToken);
                    }
                }
            }
        }

        public async Task UploadVideoAsync(
            SourceVideo video,
            bool isContentUploaded,
            bool fundPinning,
            bool fundDownload,
            string ownerEthAddress,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken,
            PostageBatchId? batchId = null)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(video);

            // Count the chunks that the postage batch of the upload holds before the manifest.
            //one stamper counts them and the ones of the manifest, which is compacted in the buckets they leave free,
            //and counts once a chunk of the manifest that repeats one of them. A given batch is the one of the
            //published video, with the chunks of every upload made with it: the node tells its buckets. No bucket has
            //a limit here: the fullest one tells the depth that the batch needs, and a given batch that is less deep
            //is diluted to it before the upload, where its node would give a chunk the stamp of another one, or
            //refuse it
            var givenBatchBuckets = batchId is null ?
                null :
                await gatewayService.GetPostageBatchBucketsAsync(batchId.Value, cancellationToken);
            using var postageBuckets = new PostageBuckets(givenBatchBuckets?.Collisions.ToArray());
            var postageStamper = new PostageStamper(
                new FakeSigner(),
                new PostageStampIssuer(PostageBatch.MaxDepthInstance, buckets: postageBuckets),
                new MemoryStampStore());

            //the batch that a run before bought, when this one takes it again, holds the chunks of the files in the
            //directory, which that run can have stamped with it also when this one uploads the manifest alone, and the
            //manifest of each run. The node gives a chunk the stamp it already has in the batch, so the ones uploaded
            //again take no more place
            var batchReceipt = batchId is null ? await receiptService.TryGetPostageBatchAsync(projectDirectory) : null;

            //the chunks of the files from their names, since a run before can have created them
            List<string> chunkFiles = [];
            if (!isContentUploaded ||
                (batchReceipt is not null && projectDirectory.ChunksDirectory.ContentDir.Exists()))
            {
                var contentChunksStore = new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ContentDir.DirPath);
                foreach (var hash in await contentChunksStore.GetAllHashesAsync())
                {
                    if (!isContentUploaded)
                        chunkFiles.Add(GetChunkFilePath(contentChunksStore, hash));
                    postageStamper.Stamp(hash);
                }
            }
            foreach (var hash in batchReceipt?.ManifestChunkHashes ?? [])
                postageStamper.Stamp(SwarmHash.FromString(hash));

            //personal data
            var sourceIds = video.Metadata.BuildPublishedSourceIds(hasher, video.IndexedPersonalData);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                appVersionService.CurrentVersion.ToString(),
                video.Metadata.PublishedSourceName,
                sourceIds.VideoId,
                sourceIds.ChannelId,
                sourceIds.PlaylistId);
            
            //video manifest
            //a manifest updating a published one keeps the first creation date of the video
            var manifestDateTime = timeProvider.GetUtcNow();
            var videoManifest = videoMappingService.BuildVideoManifest(
                video,
                ownerEthAddress,
                video.FirstCreatedAt ?? manifestDateTime,
                personalData.Serialize(),
                video.FirstCreatedAt is null ? null : manifestDateTime);

            //the manifest of a run before is not kept: it holds its date, and the metadata the video had
            var manifestChunksStore = new LocalDirectoryChunkStore(
                projectDirectory.ChunksDirectory.ManifestDir.CreateEmptyDirectory().FullName);
            var videoManifestReference = await videoManifestService.CreateVideoManifestChunksAsync(
                videoManifest,
                manifestChunksStore.DirectoryPath,
                postageStamper: postageStamper,
                compactLevel: options.CompactLevel,
                cancellationToken: cancellationToken);
            var manifestChunkHashes = (await manifestChunksStore.GetAllHashesAsync()).ToArray();
            chunkFiles.AddRange(manifestChunkHashes.Select(hash => GetChunkFilePath(manifestChunksStore, hash)));
            video.EthernaPermalinkReference = videoManifestReference;
            
            // Dilute the given batch, if it is less deep than its chunks need.
            var requiredBatchDepth = postageStamper.StampIssuer.Buckets.RequiredPostageBatchDepth;
            if (givenBatchBuckets is not null && requiredBatchDepth > givenBatchBuckets.Depth)
                await DilutePostageBatchAsync(
                    batchId!.Value,
                    givenBatchBuckets.Depth,
                    requiredBatchDepth,
                    cancellationToken);

            // Take the batch of a run before, or create a new one, if required.
            batchId ??= await GetPostageBatchAsync(
                batchReceipt,
                requiredBatchDepth,
                chunkFiles.Select(chunkPath => SwarmHash.FromString(Path.GetFileNameWithoutExtension(chunkPath))),
                manifestChunkHashes.Select(hash => hash.ToString()).ToArray(),
                projectDirectory,
                cancellationToken);
            
            // Upload chunks. Pin only video manifest hash, if required.
            ioService.WriteLine($"Start uploading {chunkFiles.Count} chunks...");
            
            int totalUploaded = 0;
            var uploadStartDateTime = timeProvider.GetUtcNow();
            var lastUpdateDateTime = uploadStartDateTime;
            //the gateway in dry mode would upload nothing
            while (!gatewayService.IsDryMode && totalUploaded < chunkFiles.Count)
            {
                var now = timeProvider.GetUtcNow();
                if (now - lastUpdateDateTime > TimeSpan.FromSeconds(1))
                {
                    PrintProgressLine(
                        "Uploading chunks",
                        totalUploaded,
                        chunkFiles.Count,
                        uploadStartDateTime);
                    lastUpdateDateTime = now;
                }

                var chunkBatchFiles = chunkFiles.Skip(totalUploaded).Take(ChunkBatchMaxSize).ToArray();
                List<SwarmChunk> chunkBatch = [];
                foreach (var chunkPath in chunkBatchFiles)
                {
                    chunkBatch.Add(new SwarmCac(
                        Path.GetFileNameWithoutExtension(chunkPath),
                        await File.ReadAllBytesAsync(chunkPath, cancellationToken)));
                }

                //only the request is tried again: a chunk that can't be read from the disk fails the upload at once
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await gatewayService.ChunksBulkUploadAsync(
                            chunkBatch.ToArray(),
                            batchId.Value,
                            cancellationToken);
                        break;
                    }
                    catch (Exception e) when (
                        attempt < BeeMaxRetry && //the failure of the last attempt fails the upload
                        UploadRetrier.IsTransientError(e) && //a failure of the network, or an answer a retry can change
                        e.FindSessionEnded() is null && //no retry can succeed when the session is over
                        !cancellationToken.IsCancellationRequested) //a canceled run doesn't retry
                    {
                        ioService.WriteErrorLine($"Error uploading chunks");
                        ioService.WriteException(e);
                        ioService.WriteLine("Retry...");
                        await Task.Delay(UploadRetryTimeSpan, cancellationToken);
                    }
                }

                totalUploaded += chunkBatchFiles.Length;
            }
            
            // Fund pinning.
            if (fundPinning)
                await FundPinningAsync(videoManifestReference, cancellationToken);

            // Fund downloads.
            if (fundDownload)
            {
                try
                {
                    await gatewayService.FundResourceDownloadAsync(
                        videoManifestReference,
                        cancellationToken: cancellationToken);
                    ioService.WriteLine("Funded public download");
                }
                catch (Exception e) when (e.FindSessionEnded() is null && !cancellationToken.IsCancellationRequested)
                {
                    ioService.WriteErrorLine("Error funding public download");
                    ioService.WriteException(e);
                }
            }
            
            // Upload completed.
            ioService.WriteLine($"Chunks upload completed!");
            ioService.WriteLine($"Published on (permalink): {UrlBuilder.BuildNormalPermalinkUrl(video.EthernaPermalinkReference.Value)}");

            // List on index.
            if (!options.IsDryRun)
            {
                if (video.EthernaIndexId is null)
                    video.EthernaIndexId = await ethernaIndexClient.PublishNewVideoAsync(
                        video.EthernaPermalinkReference!.Value,
                        batchId,
                        cancellationToken);
                else
                    await ethernaIndexClient.UpdateVideoManifestAsync(
                        video.EthernaIndexId,
                        video.EthernaPermalinkReference!.Value,
                        cancellationToken);
            }
            else
            {
                video.EthernaIndexId = "0000000";
            }

            ioService.WriteLine($"Listed on etherna index with Id: {video.EthernaIndexId}");
        }

        // Helpers.
        /// <summary>
        /// Ask the user to confirm an operation on a postage batch, unless they are all accepted
        /// </summary>
        /// <param name="operation">The name of the operation</param>
        /// <param name="cancellationToken">The cancellation token</param>
        /// <exception cref="InvalidOperationException">The user denied the operation</exception>
        private void ConfirmBatchOperation(string operation, CancellationToken cancellationToken)
        {
            if (options.AcceptPurchaseOfAllBatches)
                return;

            while (true)
                switch (ioService.ReadKey(
                            $"Confirm the batch {operation}? Y to confirm, A to confirm all, N to deny [Y|a|n]",
                            cancellationToken))
                {
                    case { Key: ConsoleKey.Y or ConsoleKey.Enter }:
                        return;
                    case { Key: ConsoleKey.A }:
                        options.AcceptPurchaseOfAllBatches = true;
                        return;
                    case { Key: ConsoleKey.N }:
                        throw new InvalidOperationException($"Batch {operation} denied");
                    default:
                        ioService.WriteLine("Invalid selection");
                        break;
                }
        }

        /// <summary>
        /// Create the chunks of a file, compacted, and give the file its Swarm reference
        /// </summary>
        /// <param name="file">The file</param>
        /// <param name="chunksStore">The store of the chunks</param>
        /// <param name="stampIssuer">The issuer that counts the chunks of every file in the buckets of a postage
        /// batch</param>
        /// <param name="cancellationToken">The cancellation token</param>
        private async Task CreateFileChunksAsync(
            FileBase file,
            LocalDirectoryChunkStore chunksStore,
            PostageStampIssuer stampIssuer,
            CancellationToken cancellationToken)
        {
            //each file has a stamper of its own, which remembers its chunks only while they are created: the stamps
            //of a whole video would take hundreds of bytes for each of its chunks
            await using var stream = await file.ReadToStreamAsync(cancellationToken);
            file.SwarmReference = await chunkService.WriteDataChunksAsync(
                chunksStore,
                stream,
                new PostageStamper(new FakeSigner(), stampIssuer, new MemoryStampStore()),
                options.CompactLevel,
                cancellationToken: cancellationToken);
        }

        private async Task<PostageBatchId> CreatePostageBatchAsync(
            int batchDepth,
            Action<PostageBatchId> onBatchCreated,
            CancellationToken cancellationToken)
        {
            var chainState = await gatewayService.GetChainStateAsync(cancellationToken);
            ioService.WriteLine($"Current chain price: {chainState.CurrentPrice.ToPlurString()}");
            
            var amount = PostageBatch.CalculateAmount(chainState.CurrentPrice, options.TtlPostageStamp);
            var bzzPrice = PostageBatch.CalculatePrice(amount, batchDepth);

            //user confirmation
            ioService.WriteLine($"Creating postage batch... Depth: {batchDepth}, Amount: {amount.ToPlurString()}, BZZ price: {bzzPrice}");
            ConfirmBatchOperation("purchase", cancellationToken);

            //create batch
            var (batchId, _) = await gatewayService.BuyPostageBatchAsync(
                amount,
                batchDepth,
                label: null,
                onWaitingBatchCreation: () => ioService.Write("Waiting for batch created... (it may take a while)"),
                onBatchCreated: id =>
                {
                    ioService.WriteLine(". Done");
                    onBatchCreated(id);
                },
                onWaitingBatchUsable: () => ioService.Write("Waiting for batch being usable... (it may take a while)"),
                onBatchUsable: () => ioService.WriteLine(". Done"),
                cancellationToken: cancellationToken);
            ioService.WriteLine($"Postage batch: {batchId}");
            return batchId;
        }

        /// <summary>
        /// Dilute a postage batch to a higher depth, with the confirmation of the user, and wait until its node
        /// gives it with the new depth
        /// </summary>
        /// <param name="batchId">The batch</param>
        /// <param name="depth">The depth of the batch</param>
        /// <param name="newDepth">The depth to dilute the batch to</param>
        /// <param name="cancellationToken">The cancellation token</param>
        private async Task DilutePostageBatchAsync(
            PostageBatchId batchId,
            int depth,
            int newDepth,
            CancellationToken cancellationToken)
        {
            //a dilution costs no BZZ: it splits what the batch has left over twice the chunks for each level it
            //adds, so the batch lasts half the time, with every file of the video on it. A batch that can't be read
            //now tells no time, and its node can't dilute it
            var response = await gatewayService.GetPostageBatchAsync(batchId, cancellationToken);
            if (response.Error is not null)
                throw new InvalidOperationException($"Unable to read postage batch {batchId}: {response.Error}");
            var ttl = response.PostageBatch.Ttl;

            //user confirmation
            ioService.WriteLine($"Postage batch {batchId} has no place for the chunks to upload");
            ioService.WriteLine(
                $"Diluting postage batch... Depth: from {depth} to {newDepth}, " +
                $"days to the expiration: from {ttl.TotalDays:N1} to {(ttl / (1 << (newDepth - depth))).TotalDays:N1}");
            ConfirmBatchOperation("dilution", cancellationToken);

            //in dry mode the gateway dilutes nothing, and the batch would never have the new depth
            if (gatewayService.IsDryMode)
                return;

            await gatewayService.DilutePostageBatchAsync(batchId, newDepth, cancellationToken: cancellationToken);

            //the nodes take a chunk in the new places of the batch once they have read its dilution from the chain,
            //as its node, which gives it with the new depth then. An answer with an error doesn't come from the
            //node: its depth is the one that the dilution asked for
            ioService.Write("Waiting for batch diluted... (it may take a while)");
            var waitStartTimestamp = timeProvider.GetTimestamp();
            while (true)
            {
                response = await gatewayService.GetPostageBatchAsync(batchId, cancellationToken);
                if (response.Error is null && response.PostageBatch.Depth >= newDepth)
                    break;

                if (timeProvider.GetElapsedTime(waitStartTimestamp) >= PostageBatchUsablePoller.DefaultTimeout)
                    throw new TimeoutException(
                        $"Postage batch {batchId} did not reach depth {newDepth} within {PostageBatchUsablePoller.DefaultTimeout}");

                await Task.Delay(PostageBatchUsablePoller.DefaultPollInterval, timeProvider, cancellationToken);
            }
            ioService.WriteLine(". Done");
        }

        private static string GetChunkFilePath(LocalDirectoryChunkStore chunkStore, SwarmHash hash) =>
            Path.Combine(chunkStore.DirectoryPath, hash + LocalDirectoryChunkStore.CacFileExtension);

        /// <summary>
        /// Get the postage batch for the chunks of a video: the one that a run before bought for them, when it can
        /// still be used, else a new one
        /// </summary>
        /// <param name="receipt">The batch that a run before bought, null when there is none</param>
        /// <param name="heldChunksDepth">The depth for every chunk counted for the upload: the ones to upload, and
        /// with a batch of a run before every other one that it can hold</param>
        /// <param name="uploadedChunkHashes">The hashes of the chunks to upload</param>
        /// <param name="manifestChunkHashes">The hashes of the chunks of the manifest</param>
        /// <param name="projectDirectory">The directory of the video</param>
        /// <param name="cancellationToken">The cancellation token</param>
        private async Task<PostageBatchId> GetPostageBatchAsync(
            PostageBatchReceiptDto? receipt,
            int heldChunksDepth,
            IEnumerable<SwarmHash> uploadedChunkHashes,
            string[] manifestChunkHashes,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            // Take the batch of a run before.
            if (receipt is not null)
            {
                var batchId = PostageBatchId.FromString(receipt.BatchId);
                if (await CanReusePostageBatchAsync(
                        batchId,
                        receipt.CreatedAt,
                        heldChunksDepth,
                        cancellationToken))
                {
                    await SavePostageBatchAsync(
                        batchId,
                        receipt.CreatedAt,
                        receipt.ManifestChunkHashes.Union(manifestChunkHashes).ToArray());
                    return batchId;
                }
            }

            // Create a new batch.
            //it holds the chunks to upload alone, and none of the other ones that were counted for the batch of a run
            //before
            var newBatchDepth = heldChunksDepth;
            if (receipt is not null)
            {
                var uploadedChunksIssuer = new PostageStampIssuer(PostageBatch.MaxDepthInstance);
                foreach (var hash in uploadedChunkHashes.Distinct())
                    uploadedChunksIssuer.IncrementBucketCount(hash);
                newBatchDepth = uploadedChunksIssuer.Buckets.RequiredPostageBatchDepth;
            }

            //it is saved as soon as it is created, while the purchase waits for it to be usable: a run stopped meanwhile
            //leaves it to the next one. The purchase tells it with no wait for the saving, which ends with the purchase
            Task? savingTask = null;
            try
            {
                return await CreatePostageBatchAsync(
                    newBatchDepth,
                    id => savingTask = SavePostageBatchAsync(id, timeProvider.GetUtcNow(), manifestChunkHashes),
                    cancellationToken);
            }
            finally
            {
                if (savingTask is not null)
                    await savingTask;
            }

            async Task SavePostageBatchAsync(
                PostageBatchId batchId,
                DateTimeOffset createdAt,
                string[] stampedManifestChunkHashes)
            {
                //in dry mode no batch is bought
                if (gatewayService.IsDryMode)
                    return;

                //the batch is paid: the upload goes on with it, also when it can't be saved for another run
                try
                {
                    await receiptService.SavePostageBatchAsync(
                        new PostageBatchReceiptDto
                        {
                            BatchId = batchId.ToString(),
                            CreatedAt = createdAt,
                            ManifestChunkHashes = stampedManifestChunkHashes
                        },
                        projectDirectory);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    ioService.WriteErrorLine(
                        $"Warning: unable to save the postage batch {batchId}, another run will not take it again");
                    ioService.WriteException(e);
                }
            }
        }

        /// <summary>
        /// Check if a batch that a run before bought can still be used. A failure to read it is not a batch to
        /// replace: it fails the upload, and the next run looks for it again
        /// </summary>
        private async Task<bool> CanReusePostageBatchAsync(
            PostageBatchId batchId,
            DateTimeOffset createdAt,
            int requiredDepth,
            CancellationToken cancellationToken)
        {
            ioService.WriteLine($"Found postage batch {batchId} bought by a run before");

            // Read the batch.
            //a batch is known to the node, and usable, only some time after its creation: a run stopped meanwhile left
            //a good one. Until then the node doesn't find it, then gives it as not usable: it is waited for as the
            //purchase does, also while the gateway answers it with the error of a node that can't read it now
            PostageBatch? batch = null;
            var remainingCreationTime = createdAt + PostageBatchUsablePoller.DefaultTimeout - timeProvider.GetUtcNow();
            if (remainingCreationTime > TimeSpan.Zero)
                batch = await PostageBatchUsablePoller.WaitUntilUsableAsync(
                    batchId,
                    async (id, token) => (await gatewayService.GetPostageBatchAsync(id, token)).PostageBatch,
                    remainingCreationTime,
                    timeProvider: timeProvider,
                    cancellationToken: cancellationToken);
            else
            {
                //an expired batch is not found: the gateway forgets it
                try
                {
                    var response = await gatewayService.GetPostageBatchAsync(batchId, cancellationToken);
                    batch = response.Error is null ?
                        response.PostageBatch :
                        throw new InvalidOperationException($"Unable to read postage batch {batchId}: {response.Error}");
                }
                catch (SwarmSdkApiException e) when (e.StatusCode == 404) { }
            }

            // Check that it has place for the chunks, and that it lasts enough.
            var minTtl = options.TtlPostageStamp * MinReusedPostageBatchTtlFactor;
            var refusal =
                batch is not { Exists: true, IsUsable: true } ? "it is expired" :
                batch.Depth is null || batch.Depth < requiredDepth ? $"its depth is {batch.Depth}, {requiredDepth} is required" :
                batch.Ttl < minTtl ? $"it expires in {batch.Ttl.TotalDays:N1} days, at least {minTtl.TotalDays:N1} are required" :
                null;
            ioService.WriteLine(refusal is null ?
                $"Use it again, it expires in {batch!.Ttl.TotalDays:N1} days" :
                $"Can't use it again: {refusal}");
            return refusal is null;
        }

        private void PrintProgressLine(string message, long uploadedChunks, long totalChunks, DateTimeOffset startDateTime)
        {
            // Calculate ETA.
            var elapsedTime = timeProvider.GetUtcNow() - startDateTime;
            TimeSpan? eta = null;
            var progressStatus = (double)uploadedChunks / totalChunks;
            if (progressStatus != 0)
            {
                var totalRequiredTime = TimeSpan.FromSeconds(elapsedTime.TotalSeconds / progressStatus);
                eta = totalRequiredTime - elapsedTime;
            }

            // Print update.
            var strBuilder = new StringBuilder();

            strBuilder.Append(CultureInfo.InvariantCulture,
                $"{message} ({(progressStatus * 100):N2}%) {uploadedChunks} chunks of {totalChunks}.");

            if (eta is not null)
                strBuilder.Append(CultureInfo.InvariantCulture, $" ETA: {eta.Value.ToDurationString()}");

            ioService.WriteProgress(strBuilder.ToString());
        }
    }
}
