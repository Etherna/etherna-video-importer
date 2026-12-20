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
using Etherna.Sdk.Tools.Video.Services;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import.Steps
{
    /// <summary>
    /// Check a video: take its directory, compare it with the index, and decide what its import needs. A skipped
    /// video ends here. A video whose manifest alone changes goes to the upload, with the files that its published
    /// manifest references. A video imported in full goes on from the step after the last one a run before completed,
    /// but for a better quality of the video. Every video starts here: the run takes the place of the check for it
    /// </summary>
    internal sealed class CheckStep(
        Hasher hasher,
        IIoService ioService,
        IReceiptService receiptService,
        ISwarmClient swarmClient,
        TimeProvider timeProvider,
        IVideoManifestService videoManifestService,
        IVideoMappingService videoMappingService,
        IVideoUploaderService videoUploaderService)
        : ImportStepBase("check")
    {
        // Consts.
        /// <summary>
        /// The first version of the importer whose manifests are updated: a video published by an older one, or by a
        /// version that is not known, is imported again in full. A version written with two parts ("0.4") is the same
        /// </summary>
        private static readonly Version FirstUpdatableClientVersion = new(0, 4);

        // Fields.
        private readonly IReadOnlyChunkStore chunkStore = new SwarmClientChunkStore(swarmClient);

        // Methods.
        public override bool IsNeededBy(VideoImport import) => true;

        public override async Task RunAsync(VideoImport import, ImportRun run, CancellationToken cancellationToken)
        {
            var sourceMetadata = import.SourceMetadata;

            ioService.WriteLine(
                $"Processing video #{import.Number} of #{run.VideoCount}. Source Id: {sourceMetadata.SourceId}");

            // Take the directory of the video, with the work a run before left in it.
            //another run working on the same video would spoil its files
            var projectDirectory = run.WorkingDirectory.GetProjectDirectory(sourceMetadata, hasher);
            try
            {
                import.ProjectDirectoryLock = projectDirectory.Lock();
            }
            catch (IOException e)
            {
                throw new InvalidOperationException(
                    $"Unable to take the directory \"{projectDirectory.DirPath}\" of the video: another run may be importing it",
                    e);
            }
            import.ProjectDirectory = projectDirectory;
            Directory.SetLastWriteTimeUtc(projectDirectory.DirPath, timeProvider.GetUtcNow().UtcDateTime);

            // Search already uploaded video. Compare the personal data of its manifest with the source video.
            var alreadyIndexedVideo = run.UserVideosOnIndex.FirstOrDefault(
                indexedVideo => indexedVideo.PersonalData is not null &&
                                sourceMetadata.IsSourceOf(indexedVideo.PersonalData, hasher));
            import.IndexedVideo = alreadyIndexedVideo;

            // Check minimal required operation, fetching from source only the data it needs.
            // Title and description are enough to find that an uploaded video hasn't changed.
            var requiredOperation = OperationType.ImportAll;
            if (alreadyIndexedVideo is not null && !run.ForceVideoUpload)
            {
                if (!sourceMetadata.IsTextFetched)
                    await FetchSourceMetadataAsync(sourceMetadata, cancellationToken);

                if (Version.TryParse(alreadyIndexedVideo.PersonalData?.ClientVersion, out var clientVersion) &&
                    clientVersion >= FirstUpdatableClientVersion)
                    requiredOperation = alreadyIndexedVideo.HasEqualMetadata(sourceMetadata, hasher) ?
                        OperationType.Skip :
                        OperationType.UpdateManifest;
            }
            if (requiredOperation != OperationType.Skip && !sourceMetadata.IsDataFetched)
                await FetchSourceMetadataAsync(sourceMetadata, cancellationToken);

            ioService.WriteLine($"Title: {sourceMetadata.Title}", false);

            // Validate metadata, before any operation that uploads.
            // The index refuses a manifest whose title or description exceeds its limits.
            if (requiredOperation != OperationType.Skip)
            {
                if (sourceMetadata.Title.Length > run.VideoTitleMaxLength)
                    throw new InvalidOperationException(
                        $"Error: Title too long, max length: {run.VideoTitleMaxLength}");
                if (sourceMetadata.Description.Length > run.VideoDescriptionMaxLength)
                    throw new InvalidOperationException(
                        $"Error: Description too long, max length: {run.VideoDescriptionMaxLength}");
            }

            // Read the manifest published for the video, when a new one replaces it.
            // The new manifest starts from it: the index is not the source of what a manifest says.
            //a manifest that can't be read is replaced as a whole, but not when the session is over, or the run is canceled
            if (alreadyIndexedVideo?.LastValidManifestReference is not null &&
                requiredOperation != OperationType.Skip)
            {
                try
                {
                    import.LastValidManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                        alreadyIndexedVideo.LastValidManifestReference.Value,
                        chunkStore,
                        cancellationToken);
                }
                catch (Exception e) when (e.FindSessionEnded() is null && !cancellationToken.IsCancellationRequested) { }
            }

            //no source tells whether a video is safe for work: a published one keeps its marker
            sourceMetadata.IsNsfw = import.LastValidManifest?.Manifest?.IsNsfw ?? false;

            //a default text doesn't replace the one of the published video
            if (sourceMetadata.HasDefaultText && import.LastValidManifest?.Manifest is { } publishedManifest)
                sourceMetadata.KeepPublishedText(publishedManifest.Title, publishedManifest.Description);

            // Try to minimize operations as much as possible.
            if (alreadyIndexedVideo is not null && !run.ForceVideoUpload)
            {
                ioService.WriteLine("Video already uploaded on etherna");

                switch (requiredOperation)
                {
                    case OperationType.Skip:
                        ioService.WriteLine($"Metadata hasn't changed, skip the import");
                        var manifestReference = alreadyIndexedVideo.LastValidManifestReference!.Value;

                        //the pin of an uploaded video can be missing: it is required again
                        if (run.FundPinning)
                            await videoUploaderService.FundPinningAsync(manifestReference, cancellationToken);

                        import.Result = VideoImportResultSucceeded.Skipped(
                            sourceMetadata,
                            alreadyIndexedVideo.Id,
                            manifestReference);
                        return;

                    case OperationType.UpdateManifest:
                        ioService.WriteLine($"Metadata has changed, update the video manifest");

                        //the files of the published video stay on Swarm, with the references they have there. A
                        //manifest that can't be read falls back on the full import, but not when the session is over,
                        //or the run is canceled
                        if (import.LastValidManifest?.Manifest is not null)
                        {
                            try
                            {
                                var publishedVideo = await videoMappingService.BuildVideoAsync(
                                    import.LastValidManifest,
                                    chunkStore,
                                    cancellationToken);
                                import.Video = new SourceVideo(
                                    sourceMetadata,
                                    publishedVideo.SubtitleFiles.ToArray(),
                                    publishedVideo.ThumbnailFiles.ToArray(),
                                    publishedVideo.VideoEncoding);
                                import.IsManifestOnly = true;
                                return;
                            }
                            catch (Exception e) when (e.FindSessionEnded() is null && !cancellationToken.IsCancellationRequested) { }
                        }
                        break;
                }
            }

            // Import the video in full, going on from the work a run before left.
            //the steps that a run before completed are not made again, but for a better quality of the video
            if (await run.VideoProvider.IsBetterQualityAvailableAsync(
                    sourceMetadata,
                    projectDirectory,
                    cancellationToken))
                projectDirectory.DeleteWork();
            import.SourceState = run.VideoProvider.TryGetSourceState(sourceMetadata);

            import.Video = await receiptService.TryGetVideoInChunksAsync(
                sourceMetadata,
                import.SourceState,
                projectDirectory);
            if (import.Video is not null)
            {
                import.IsContentInChunks = true;
                return;
            }

            //an encoded video goes on from its chunks, and one not encoded from its download
            import.Video = await receiptService.TryGetEncodedVideoAsync(
                sourceMetadata,
                import.SourceState,
                projectDirectory);
        }

        // Helpers.
        private async Task FetchSourceMetadataAsync(
            VideoMetadataBase sourceMetadata,
            CancellationToken cancellationToken)
        {
            if (!await sourceMetadata.TryFetchMetadataAsync(ioService, cancellationToken))
                throw new InvalidOperationException("Can't fetch source metadata");
        }
    }
}
