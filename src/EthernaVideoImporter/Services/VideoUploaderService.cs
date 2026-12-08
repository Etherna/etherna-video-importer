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
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Hashing.Postage;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Utilities;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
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
        IOptions<VideoUploaderServiceOptions> options,
        TimeProvider timeProvider,
        IVideoManifestService videoManifestService)
        : IVideoUploaderService
    {
        // Const.
        private const int BeeMaxRetry = 10;
        public const ushort ChunkBatchMaxSize = 500;
        private readonly TimeSpan UploadRetryTimeSpan = TimeSpan.FromSeconds(5);

        // Fields.
        private readonly VideoUploaderServiceOptions options = options.Value;

        // Public methods.
        public async Task UploadVideoAsync(
            Video video,
            bool fundPinning,
            bool fundDownload,
            string ownerEthAddress,
            ProjectDirectory projectDirectory,
            PostageBatchId? batchId = null)
        {
            ArgumentNullException.ThrowIfNull(video);
            
            // Create chunks. Do as first thing, also to evaluate required postage batch depth.
            var chunksDirectory = projectDirectory.ChunksDirectory.CreateDirectory();
            var chunksStore = new LocalDirectoryChunkStore(chunksDirectory.FullName);
            var stampIssuer = new PostageStampIssuer(PostageBatch.MaxDepthInstance);
            
            //video source files, exclude already uploaded Swarm files
            if (video.VideoEncoding.MasterFile is { SwarmReference: null })
            {
                ioService.WriteLine($"Creating chunks of master playlist in progress...");

                await using var stream = await video.VideoEncoding.MasterFile.ReadToStreamAsync();
                video.VideoEncoding.MasterFile.SwarmReference = await chunkService.WriteDataChunksAsync(
                    chunksStore,
                    stream,
                    postageStampIssuer: stampIssuer);
            }
            foreach (var variant in video.VideoEncoding.Variants.Where(v => v.EntryFile.SwarmReference is null))
            {
                ioService.WriteLine($"Creating chunks of {variant.QualityLabel} video variant in progress...");
                
                //common entry file
                await using var stream = await variant.EntryFile.ReadToStreamAsync();
                variant.EntryFile.SwarmReference = await chunkService.WriteDataChunksAsync(
                    chunksStore,
                    stream,
                    postageStampIssuer: stampIssuer);
                
                //additional files.
                switch (variant)
                {
                    case HlsVideoVariant hlsVariant:
                        foreach (var segment in hlsVariant.HlsSegmentFiles)
                        {
                            await using var segStream = await segment.ReadToStreamAsync();
                            segment.SwarmReference = await chunkService.WriteDataChunksAsync(
                                chunksStore,
                                segStream,
                                postageStampIssuer: stampIssuer);
                        }
                        break;
                    case SingleFileVideoVariant: break;
                    default: throw new InvalidOperationException();
                }
            }
            
            //thumbnail source files, exclude already uploaded Swarm files 
            ioService.WriteLine($"Creating chunks of thumbnail in progress...");
            foreach (var thumbnailFile in video.ThumbnailFiles.Where(f => f.SwarmReference is null))
            {
                await using var stream = await thumbnailFile.ReadToStreamAsync();
                thumbnailFile.SwarmReference = await chunkService.WriteDataChunksAsync(
                    chunksStore,
                    stream,
                    postageStampIssuer: stampIssuer);
            }
            
            //subtitle source files, exclude already uploaded Swarm files 
            ioService.WriteLine($"Creating chunks of subtitles in progress...");
            foreach (var subtitleFile in video.SubtitleFiles.Where(f => f.SwarmReference is null))
            {
                await using var stream = await subtitleFile.ReadToStreamAsync();
                subtitleFile.SwarmReference = await chunkService.WriteDataChunksAsync(
                    chunksStore,
                    stream,
                    postageStampIssuer: stampIssuer);
            }
            
            //new video manifest (at first without batchId. See: https://etherna.atlassian.net/browse/EVMS-8).
            //personal data
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                appVersionService.CurrentVersion.ToString(),
                video.Metadata.SourceName,
                video.Metadata.BuildSourceVideoId(hasher, video.IndexedSourceVideoId));
            
            //video manifest video sources
            var manifestVideoSources = video.VideoEncoding.Variants.Select(v =>
                new VideoManifestVideoSource(
                    GetManifestRelativePath(video.VideoEncoding, v.EntryFile),
                    video.VideoEncoding switch
                    {
                        Mp4VideoEncoding _ => VideoType.Mp4,
                        HlsVideoEncoding _ => VideoType.Hls,
                        _ => throw new InvalidOperationException()
                    },
                    v.QualityLabel,
                    v.TotalByteSize,
                    v switch
                    {
                        HlsVideoVariant hlsV => hlsV.HlsSegmentFiles.Select(segment =>
                                new VideoManifestVideoSourceAdditionalFile(
                                    GetManifestRelativePath(video.VideoEncoding, segment),
                                    segment.SwarmReference ??
                                    throw new InvalidOperationException("Swarm hash can't be null here")))
                            .ToArray(),
                        _ => []
                    },
                    v.EntryFile.SwarmReference ?? throw new InvalidOperationException("Swarm hash can't be null here")));
            if (video.VideoEncoding.MasterFile != null)
            {
                var masterFile = video.VideoEncoding.MasterFile;
                manifestVideoSources = manifestVideoSources.Prepend(new VideoManifestVideoSource(
                    masterFile.FileName,
                    video.VideoEncoding switch
                    {
                        HlsVideoEncoding _ => VideoType.Hls,
                        _ => throw new InvalidOperationException()
                    },
                    null,
                    0, //need to be 0 with manifest v2, to be recognizable
                    [],
                    masterFile.SwarmReference ?? throw new InvalidOperationException("Swarm hash can't be null here")));
            }
            
            //video manifest thumbnail
            var manifestThumbnail = new VideoManifestImage(
                video.ThumbnailAspectRatio,
                video.ThumbnailBlurhash,
                video.ThumbnailFiles.Select(t =>
                    new VideoManifestImageSource(
                    t.FileName,
                    t.ImageType,
                    t.Width,
                    t.SwarmReference ?? throw new InvalidOperationException("Swarm hash can't be null here"))));
            
            //video manifest captions
            var manifestSubtitleSources = video.SubtitleFiles.Select(s =>
                new VideoManifestCaptionSource(
                    s.Label,
                    s.LanguageCode,
                    s.FileName,
                    s.SwarmReference ?? throw new InvalidOperationException("Swarm hash can't be null here")));
            
            //video manifest
            //a manifest updating a published one keeps the first creation date of the video
            var manifestDateTime = timeProvider.GetUtcNow();
            var videoManifest = new VideoManifest(
                video.AspectRatio,
                video.FirstCreatedAt ?? manifestDateTime,
                video.Metadata.Description,
                video.Metadata.Duration,
                video.Metadata.Title,
                ownerEthAddress,
                personalData.Serialize(),
                manifestVideoSources,
                manifestThumbnail,
                manifestSubtitleSources,
                video.FirstCreatedAt is null ? null : manifestDateTime);

            var videoManifestReference = await videoManifestService.CreateVideoManifestChunksAsync(
                videoManifest,
                chunksDirectory.FullName,
                postageStampIssuer: stampIssuer);
            video.EthernaPermalinkReference = videoManifestReference;
            
            // Create new batch if required.
            batchId ??= await CreatePostageBatchAsync(stampIssuer.Buckets.RequiredPostageBatchDepth);
            
            // Upload chunks. Pin only video manifest hash, if required.
            var chunkFiles = (await chunksStore.GetAllHashesAsync()).Select(
                h => Path.Combine(chunksDirectory.FullName, h + LocalDirectoryChunkStore.CacFileExtension)).ToArray();
            
            ioService.WriteLine($"Start uploading {chunkFiles.Length} chunks...");
            
            int totalUploaded = 0;
            var uploadStartDateTime = timeProvider.GetUtcNow();
            for (int retry = 0; totalUploaded < chunkFiles.Length; retry++)
            {
                // Skip with dry run.
                if (options.IsDryRun)
                    break;

                try
                {
                    var lastUpdateDateTime = timeProvider.GetUtcNow();
                    
                    while (totalUploaded < chunkFiles.Length)
                    {
                        var now = timeProvider.GetUtcNow();
                        if (now - lastUpdateDateTime > TimeSpan.FromSeconds(1))
                        {
                            PrintProgressLine(
                                "Uploading chunks",
                                totalUploaded,
                                chunkFiles.Length,
                                uploadStartDateTime);
                            lastUpdateDateTime = now;
                        }
                        
                        var chunkBatchFiles = chunkFiles.Skip(totalUploaded).Take(ChunkBatchMaxSize).ToArray();

                        List<SwarmChunk> chunkBatch = [];
                        foreach (var chunkPath in chunkBatchFiles)
                        {
                            chunkBatch.Add(new SwarmCac(
                                Path.GetFileNameWithoutExtension(chunkPath),
                                await File.ReadAllBytesAsync(chunkPath)));
                        }

                        await gatewayService.ChunksBulkUploadAsync(
                            chunkBatch.ToArray(),
                            batchId.Value);
                        retry = 0;
                        
                        totalUploaded += chunkBatchFiles.Length;
                    }
                }
                catch (Exception e) when (
                    retry + 1 < BeeMaxRetry && //the failure of the last attempt fails the upload
                    (e is HttpRequestException
                        or InvalidOperationException
                        or WebSocketException
                        or OperationCanceledException
                        or TimeoutException) &&
                    e.FindSessionEnded() is null) //no retry can succeed when the session is over
                {
                    ioService.WriteErrorLine($"Error uploading chunks");
                    ioService.WriteException(e);
                    ioService.WriteLine("Retry...");
                    await Task.Delay(UploadRetryTimeSpan);
                }
            }
            
            // Fund pinning.
            if (fundPinning)
            {
                for (int i = 0; i < BeeMaxRetry; i++)
                {
                    try
                    {
                        await gatewayService.CreatePinAsync(videoManifestReference);
                        ioService.WriteLine("Funded video pinning");
                        
                        break;
                    }
                    catch (Exception e) when (e.FindSessionEnded() is null)
                    {
                        ioService.WriteErrorLine("Error funding video pinning");
                        ioService.WriteException(e);
            
                        if (i + 1 < BeeMaxRetry)
                        {
                            ioService.WriteLine("Retry...");
                            await Task.Delay(UploadRetryTimeSpan);
                        }
                    }
                }
            }
            
            // Fund downloads.
            if (fundDownload)
            {
                try
                {
                    await gatewayService.FundResourceDownloadAsync(videoManifestReference.Hash);
                    ioService.WriteLine("Funded public download");
                }
                catch (Exception e) when (e.FindSessionEnded() is null)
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
                        batchId);
                else
                    await ethernaIndexClient.UpdateVideoManifestAsync(video.EthernaIndexId, video.EthernaPermalinkReference!.Value);
            }
            else
            {
                video.EthernaIndexId = "0000000";
            }

            ioService.WriteLine($"Listed on etherna index with Id: {video.EthernaIndexId}");
        }

        // Helpers.
        private async Task<PostageBatchId> CreatePostageBatchAsync(int batchDepth)
        {
            var chainState = await gatewayService.GetChainStateAsync();
            ioService.WriteLine($"Current chain price: {chainState.CurrentPrice.ToPlurString()}");
            
            var amount = PostageBatch.CalculateAmount(chainState.CurrentPrice, options.TtlPostageStamp);
            var bzzPrice = PostageBatch.CalculatePrice(amount, batchDepth);

            //user confirmation
            ioService.WriteLine($"Creating postage batch... Depth: {batchDepth}, Amount: {amount.ToPlurString()}, BZZ price: {bzzPrice}");
            if (!options.AcceptPurchaseOfAllBatches)
            {
                bool validSelection = false;

                while (validSelection == false)
                {
                    ioService.WriteLine($"Confirm the batch purchase? Y to confirm, A to confirm all, N to deny [Y|a|n]");

                    switch (ioService.ReadKey())
                    {
                        case { Key: ConsoleKey.Y }:
                        case { Key: ConsoleKey.Enter }:
                            validSelection = true;
                            break;
                        case { Key: ConsoleKey.A }:
                            options.AcceptPurchaseOfAllBatches = true;
                            validSelection = true;
                            break;
                        case { Key: ConsoleKey.N }:
                            throw new InvalidOperationException("Batch purchase denied");
                        default:
                            ioService.WriteLine("Invalid selection");
                            break;
                    }
                }
            }

            //create batch
            var (batchId, _) = await gatewayService.BuyPostageBatchAsync(
                amount,
                batchDepth,
                label: null,
                onWaitingBatchCreation: () => ioService.Write("Waiting for batch created... (it may take a while)"),
                onBatchCreated: _ => ioService.WriteLine(". Done"),
                onWaitingBatchUsable: () => ioService.Write("Waiting for batch being usable... (it may take a while)"),
                onBatchUsable: () => ioService.WriteLine(". Done"));
            ioService.WriteLine($"Postage batch: {batchId}");
            return batchId;
        }

        /// <summary>
        /// Get the path of a file of an encoding in the video manifest: the one relative to the directory of the
        /// encoding, with '/' as separator on every system
        /// </summary>
        /// <param name="videoEncoding">The encoding of the file</param>
        /// <param name="file">A file of the encoding</param>
        /// <returns>The path of the file in the manifest</returns>
        private static string GetManifestRelativePath(VideoEncodingBase videoEncoding, FileBase file) =>
            videoEncoding.EncodingDirectoryPath is null ?
                file.UUri.OriginalUri :
                //the system joins a relative path with its own separator, while a manifest path is a uri
                Path.GetRelativePath(videoEncoding.EncodingDirectoryPath, file.UUri.OriginalUri)
                    .Replace(Path.DirectorySeparatorChar, '/');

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
