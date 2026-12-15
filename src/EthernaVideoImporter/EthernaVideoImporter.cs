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

using Etherna.Authentication.Native;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.ModelView;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    internal class EthernaVideoImporter(
        IAppVersionService appVersionService,
        ISwarmClient beeClient,
        ICleanerVideoService cleanerVideoService,
        IEthernaUserIndexClient ethernaIndexClient,
        IEthernaSignInService ethernaSignInService,
        Hasher hasher,
        ImportOutcome importOutcome,
        IIoService ioService,
        IOptions<EthernaVideoImporterOptions> options,
        IReceiptService receiptService,
        IResultReporterService resultReporterService,
        TimeProvider timeProvider,
        IVideoManifestService videoManifestService,
        IVideoMappingService videoMappingService,
        IVideoUploaderService videoUploaderService)
        : IEthernaVideoImporter
    {
        // Consts.
        /// <summary>
        /// The first version of the importer whose manifests are updated: a video published by an older one, or by a
        /// version that is not known, is imported again in full. A version written with two parts ("0.4") is the same
        /// </summary>
        private static readonly Version FirstUpdatableClientVersion = new(0, 4);

        // Fields.
        private readonly IReadOnlyChunkStore chunkStore = new SwarmClientChunkStore(beeClient);
        private readonly EthernaVideoImporterOptions options = options.Value;

        // Public methods.
        public async Task RunAsync(
            IVideoProvider videoProvider,
            IEnumerable<string> sourceUris,
            bool removeUnrecognizedVideos,
            bool removeMissingVideosFromSource,
            bool forceVideoUpload,
            bool fundDownload,
            bool fundPinning,
            bool unpinRemovedVideos,
            bool ignoreAppUpdates,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(videoProvider);

            //a run canceled before the import imports nothing
            cancellationToken.ThrowIfCancellationRequested();

            // Startup operations.
            PrintStartupHeader();

            //the output of the results is ready before anything can fail: a wrong path fails the run at once
            await resultReporterService.StartReportAsync();

            var newVersionAvailable = await CheckNewAppVersionsAsync(cancellationToken);
            if (newVersionAvailable && !ignoreAppUpdates)
            {
                //the run stops, importing nothing
                importOutcome.IsStopped = true;
                return;
            }
            
            await SignInUserAsync(cancellationToken);

            // Get info from authenticated user.
            var userEthAddress = await ethernaIndexClient.AuthenticatedUser.GetEtherAddressAsync(cancellationToken);
            var userName = await ethernaIndexClient.AuthenticatedUser.GetUsernameAsync(cancellationToken);

            ioService.WriteLine($"User {userName} authenticated");
            
            // Create workspace.
            //the work on a video that a run doesn't import is kept there for the next one, for a while
            var workingDirectory = new WorkingDirectory(
                options.CustomWorkingDirectory ??
                WorkingDirectory.BuildDefaultDirPath(Environment.GetEnvironmentVariable));
            workingDirectory.CreateDirectory();
            DeleteExpiredProjectDirectories(workingDirectory);

            // Get videos info.
            ioService.WriteLine($"Get videos metadata from {videoProvider.SourceName}");

            var sourceListing = await videoProvider.GetVideosMetadataAsync(
                sourceUris,
                workingDirectory,
                cancellationToken);
            var totalSourceVideo = sourceListing.VideosMetadata.Count;

            ioService.WriteLine($"Found {totalSourceVideo} valid distinct videos from source");

            // Get information from etherna index.
            ioService.WriteLine("Reading user videos from etherna index... (it may take a while)");

            var userVideosOnIndex = await ethernaIndexClient.GetAllVideosByOwnerAsync(
                userEthAddress,
                cancellationToken: cancellationToken);
            var ethernaIndexParameters = await ethernaIndexClient.GetIndexParametersAsync(cancellationToken);

            ioService.WriteLine($"Found {userVideosOnIndex.Length} videos already published on etherna index");

            // Import each video.
            ioService.WriteLine("Start importing videos");

            var importSummaryModelView = new ImportSummaryModelView();
            var results = new List<VideoImportResultBase>();
            EthernaSessionEndedException? sessionEndedException = null;
            foreach (var (sourceMetadata, i) in sourceListing.VideosMetadata.Select((m, i) => (m, i)))
            {
                //a canceled run imports no other video
                cancellationToken.ThrowIfCancellationRequested();

                VideoImportResultBase? importResult = null;
                var projectDirectory = workingDirectory.GetProjectDirectory(sourceMetadata, hasher);
                IDisposable? projectDirectoryLock = null;

                try
                {
                    ioService.WriteLine("===============================", false);
                    ioService.WriteLine($"Processing video #{i + 1} of #{totalSourceVideo}. Source Id: {sourceMetadata.SourceId}");

                    // Take the directory of the video, with the work a run before left in it.
                    //another run working on the same video would spoil its files
                    try
                    {
                        projectDirectoryLock = projectDirectory.Lock();
                    }
                    catch (IOException e)
                    {
                        throw new InvalidOperationException(
                            $"Unable to take the directory \"{projectDirectory.DirPath}\" of the video: another run may be importing it",
                            e);
                    }
                    Directory.SetLastWriteTimeUtc(projectDirectory.DirPath, timeProvider.GetUtcNow().UtcDateTime);

                    // Search already uploaded video. Compare the personal data of its manifest with the source video.
                    var alreadyIndexedVideo = userVideosOnIndex.FirstOrDefault(
                        indexedVideo => indexedVideo.PersonalData is not null &&
                                        sourceMetadata.IsSourceOf(indexedVideo.PersonalData, hasher));

                    // Check minimal required operation, fetching from source only the data it needs.
                    // Title and description are enough to find that an uploaded video hasn't changed.
                    var requiredOperation = OperationType.ImportAll;
                    if (alreadyIndexedVideo is not null && !forceVideoUpload)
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
                        if (sourceMetadata.Title.Length > ethernaIndexParameters.VideoTitleMaxLength)
                            throw new InvalidOperationException(
                                $"Error: Title too long, max length: {ethernaIndexParameters.VideoTitleMaxLength}");
                        if (sourceMetadata.Description.Length > ethernaIndexParameters.VideoDescriptionMaxLength)
                            throw new InvalidOperationException(
                                $"Error: Description too long, max length: {ethernaIndexParameters.VideoDescriptionMaxLength}");
                    }

                    // Read the manifest published for the video, when a new one replaces it.
                    // The new manifest starts from it: the index is not the source of what a manifest says.
                    //a manifest that can't be read is replaced as a whole, but not when the session is over
                    PublishedVideoManifest? lastValidManifest = null;
                    if (alreadyIndexedVideo?.LastValidManifestReference is not null &&
                        requiredOperation != OperationType.Skip)
                    {
                        try
                        {
                            lastValidManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                                alreadyIndexedVideo.LastValidManifestReference.Value,
                                chunkStore);
                        }
                        catch (Exception e) when (e.FindSessionEnded() is null) { }
                    }
                    
                    // Try to minimize operations as much as possible.
                    if (alreadyIndexedVideo is not null && !forceVideoUpload)
                    {
                        ioService.WriteLine("Video already uploaded on etherna");

                        switch (requiredOperation)
                        {
                            case OperationType.Skip:
                                ioService.WriteLine($"Metadata hasn't changed, skip the import");
                                var manifestReference = alreadyIndexedVideo.LastValidManifestReference!.Value;

                                //the pin of an uploaded video can be missing: it is required again
                                if (fundPinning)
                                    await videoUploaderService.FundPinningAsync(manifestReference, cancellationToken);

                                importResult = VideoImportResultSucceeded.Skipped(
                                    sourceMetadata,
                                    alreadyIndexedVideo.Id,
                                    manifestReference);
                                break;
                            
                            case OperationType.UpdateManifest:
                                ioService.WriteLine($"Metadata has changed, update the video manifest");

                                var updatedPermalinkHash = await TryMigrateManifestAsync(
                                    alreadyIndexedVideo,
                                    lastValidManifest,
                                    sourceMetadata,
                                    userEthAddress,
                                    fundDownload,
                                    fundPinning,
                                    projectDirectory,
                                    cancellationToken);

                                if (updatedPermalinkHash != null)
                                    importResult = VideoImportResultSucceeded.ManifestUpdated(
                                        sourceMetadata,
                                        alreadyIndexedVideo.Id,
                                        updatedPermalinkHash.Value);
                                break;
                        }
                    }
                    
                    //else, full upload the new video on etherna
                    if(importResult is null)
                    {
                        // Get and encode video from source, and create the chunks of its files.
                        //the steps that a run before completed are not made again, but for a better quality of the video
                        if (await videoProvider.IsBetterQualityAvailableAsync(
                                sourceMetadata,
                                projectDirectory,
                                cancellationToken))
                            projectDirectory.DeleteWork();
                        var sourceState = videoProvider.TryGetSourceState(sourceMetadata);
                        var video = await receiptService.TryGetVideoInChunksAsync(
                            sourceMetadata,
                            sourceState,
                            projectDirectory);
                        if (video is null)
                        {
                            video = await receiptService.TryGetEncodedVideoAsync(
                                sourceMetadata,
                                sourceState,
                                projectDirectory);
                            if (video is null)
                            {
                                await videoProvider.DownloadVideoAsync(
                                    sourceMetadata,
                                    projectDirectory,
                                    cancellationToken);
                                video = await videoProvider.EncodeVideoAsync(
                                    sourceMetadata,
                                    projectDirectory,
                                    cancellationToken);
                                await receiptService.CompleteEncodingAsync(video, sourceState, projectDirectory);
                            }

                            await videoUploaderService.CreateContentChunksAsync(
                                video,
                                projectDirectory,
                                cancellationToken);
                            await receiptService.CompleteContentChunksAsync(video, sourceState, projectDirectory);
                        }
                        video.EthernaIndexId = alreadyIndexedVideo?.Id;
                        video.FirstCreatedAt = lastValidManifest?.Manifest?.CreatedAt;
                        video.IndexedSourceVideoId = alreadyIndexedVideo?.PersonalData?.SourceVideoId;

                        // Upload video and all related data.
                        await videoUploaderService.UploadVideoAsync(
                            video,
                            isContentUploaded: false,
                            fundPinning,
                            fundDownload,
                            userEthAddress,
                            projectDirectory,
                            cancellationToken);

                        importResult = VideoImportResultSucceeded.FullUploaded(
                            sourceMetadata,
                            video.EthernaIndexId!,
                            video.EthernaPermalinkReference!.Value);
                    }

                    // Import succeeded.
                    ioService.WriteSuccessLine($"#{i + 1} Video imported successfully");
                }
                //a canceled import is not a failed one: the run ends, keeping the work on the video for the next one
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    importResult = new VideoImportResultFailed(sourceMetadata, ex);
                    
                    ioService.WriteErrorLine($"Exception importing video {sourceMetadata.SourceId}");
                    ioService.WriteException(ex);

                    //with the session over no request of the user can succeed: the run imports no other video
                    sessionEndedException = ex.FindSessionEnded();
                }
                finally
                {
                    projectDirectoryLock?.Dispose();

                    //the work on a video not imported is kept for the next run, and a directory taken by another run
                    //is left to it
                    if (projectDirectoryLock is not null)
                    {
                        try
                        {
                            if (importResult is not VideoImportResultSucceeded && projectDirectory.HoldsWork())
                                ioService.WriteLine(
                                    $"The work on the video is kept for the next run, in \"{projectDirectory.DirPath}\"");
                            else
                                projectDirectory.Delete();
                        }
                        catch (Exception e)
                        {
                            ioService.WriteException(e);
                            ioService.WriteErrorLine(
                                $"Warning: unable to delete some files in \"{projectDirectory.DirPath}\".");
                        }
                    }
                }
                
                // Report import result.
                /*
                 * Report etherna references even if video is already present on index.
                 * This handle cases where references are missing for some previous execution error.
                 */
                results.Add(importResult);
                if (importResult is VideoImportResultFailed)
                    importOutcome.HasFailedResults = true;
                await TryReportResultAsync(
                    () => resultReporterService.ReportResultAsync(importResult),
                    "Unable to report etherna import result");

                if (sessionEndedException is not null)
                {
                    ioService.WriteErrorLine("The session is over: the import stops, sign in again to go on");
                    break;
                }
            }

            // Clean up user channel on etherna index.
            //a canceled run removes nothing from the index, and neither does a run whose session is over
            cancellationToken.ThrowIfCancellationRequested();
            if (sessionEndedException is null)
            {
                try
                {
                    //only the videos actually removed from the index are counted
                    if (removeMissingVideosFromSource)
                        await foreach (var removalResult in cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                                           sourceListing,
                                           userVideosOnIndex,
                                           unpinRemovedVideos,
                                           cancellationToken))
                        {
                            if (removalResult.IsRemoved)
                                importSummaryModelView.TotDeletedRemovedFromSource++;
                            await ReportRemovalResultAsync(removalResult);
                        }

                    if (removeUnrecognizedVideos)
                        await foreach (var removalResult in cleanerVideoService.DeleteExogenousVideosAsync(
                                           userVideosOnIndex,
                                           unpinRemovedVideos,
                                           cancellationToken))
                        {
                            if (removalResult.IsRemoved)
                                importSummaryModelView.TotDeletedExogenous++;
                            await ReportRemovalResultAsync(removalResult);
                        }
                }
                catch (Exception ex) when (ex.FindSessionEnded() is { } sessionEnded)
                {
                    ioService.WriteErrorLine("The session is over: the removal stops, sign in again to go on");
                    ioService.WriteException(ex);
                    sessionEndedException = sessionEnded;
                }
            }

            // Print summary.
            ioService.WriteSuccessLine(
                $"""
                 {(sessionEndedException is null ? "Import completed." : "Import stopped.")}
                 
                 Total video processed: {results.Count}
                 Total video imported: {results.OfType<VideoImportResultSucceeded>().Count(r => r is { IsManifestUploaded: true, IsContentUploaded: true })}
                 Total video updated: {results.OfType<VideoImportResultSucceeded>().Count(r => r is { IsManifestUploaded: true, IsContentUploaded: false })}
                 Total video skipped (already present): {results.OfType<VideoImportResultSucceeded>().Count(r => r is { IsManifestUploaded: false, IsContentUploaded: false })}
                 Total video with errors: {results.OfType<VideoImportResultFailed>().Count()}
                 Total video deleted for missing in source: {importSummaryModelView.TotDeletedRemovedFromSource}
                 Total video deleted because not from this tool: {importSummaryModelView.TotDeletedExogenous}
                 """);

            //the run fails, with the end of the session as its reason
            if (sessionEndedException is not null)
                ExceptionDispatchInfo.Throw(sessionEndedException);
        }

        // Helpers.
        private async Task<bool> CheckNewAppVersionsAsync(CancellationToken cancellationToken)
        {
            try
            {
                var (lastVersion, lastVersionUrl) = await appVersionService.GetLastVersionAsync(cancellationToken);
                if (lastVersion > appVersionService.CurrentVersion)
                {
                    ioService.WriteLine(
                        $"""
                         A new release is available: {lastVersion}
                         Upgrade now, or check out the release page at:
                          {lastVersionUrl}
                         """, false);

                    return true;
                }
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                ioService.WriteErrorLine("Unable to verify last version on GitHub");
                ioService.WriteException(e);
            }

            return false;
        }

        /// <summary>
        /// Delete the directories of the videos that no run took for their lifetime, but the ones another run has
        /// taken now. A directory that can't be deleted is left, with a warning
        /// </summary>
        private void DeleteExpiredProjectDirectories(WorkingDirectory workingDirectory)
        {
            var expirationTime = timeProvider.GetUtcNow() - WorkingDirectory.ProjectDirectoryLifetime;
            foreach (var projectDirectory in workingDirectory.GetAllProjectDirectories())
            {
                if (Directory.GetLastWriteTimeUtc(projectDirectory.DirPath) >= expirationTime.UtcDateTime)
                    continue;

                //the directory that another run has taken can't be taken again
                try
                {
                    projectDirectory.Lock().Dispose();
                }
                catch (IOException)
                {
                    continue;
                }

                try
                {
                    projectDirectory.Delete();
                }
                catch (Exception e)
                {
                    ioService.WriteException(e);
                    ioService.WriteErrorLine(
                        $"Warning: unable to delete the expired directory \"{projectDirectory.DirPath}\".");
                }
            }
        }

        private async Task FetchSourceMetadataAsync(
            VideoMetadataBase sourceMetadata,
            CancellationToken cancellationToken)
        {
            if (!await sourceMetadata.TryFetchMetadataAsync(ioService, cancellationToken))
                throw new InvalidOperationException("Can't fetch source metadata");
        }
        
        private async Task ReportRemovalResultAsync(VideoRemovalResult removalResult)
        {
            if (!removalResult.IsRemoved)
                importOutcome.HasFailedResults = true;
            await TryReportResultAsync(
                () => resultReporterService.ReportResultAsync(removalResult),
                "Unable to report etherna removal result");
        }

        private void PrintStartupHeader()
        {
            ioService.WriteLine(
                $"""

                 Etherna Video Importer (v{appVersionService.CurrentVersion})

                 """, false);
        }

        private async Task SignInUserAsync(CancellationToken cancellationToken)
        {
            //a browser that can't be opened fails the "code" flow too, advising the API key
            try
            {
                if (options.ApiKey is null) //"code" grant flow
                    await ethernaSignInService.SignInAsync(cancellationToken);
                else //"password" grant flow
                    await ethernaSignInService.SignInAsync(options.ApiKey, cancellationToken);
            }
            catch (InvalidOperationException e)
            {
                ioService.WriteErrorLine("Error during authentication");
                ioService.WriteException(e);
                throw;
            }
        }

        /// <summary>
        /// Report a result, going on with the run when it can't: the run completes, with its results incomplete
        /// </summary>
        private async Task TryReportResultAsync(Func<Task> reportResult, string errorMessage)
        {
            try
            {
                await reportResult();
            }
            catch (Exception ex)
            {
                ioService.WriteErrorLine(errorMessage);
                ioService.WriteException(ex);
                importOutcome.IsReportIncomplete = true;
            }
        }

        private async Task<SwarmReference?> TryMigrateManifestAsync(
            IndexedVideo alreadyIndexedVideo,
            PublishedVideoManifest? lastValidManifest,
            VideoMetadataBase sourceMetadata,
            string userEthAddress,
            bool fundDownload,
            bool fundPinning,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            //a manifest that can't be read falls back on the full import
            if (lastValidManifest?.Manifest is null)
                return null;
            
            // Rebuild the published video: its files stay on Swarm, with the references they have there.
            SourceVideo video;
            try
            {
                var publishedVideo = await videoMappingService.BuildVideoAsync(lastValidManifest, chunkStore);

                video = new SourceVideo(
                    sourceMetadata,
                    publishedVideo.SubtitleFiles.ToArray(),
                    publishedVideo.ThumbnailFiles.ToArray(),
                    publishedVideo.VideoEncoding)
                {
                    EthernaIndexId = alreadyIndexedVideo.Id,
                    FirstCreatedAt = lastValidManifest.Manifest.CreatedAt,
                    IndexedSourceVideoId = alreadyIndexedVideo.PersonalData?.SourceVideoId
                };
            }
            catch (Exception e) when (e.FindSessionEnded() is null) { return null; }

            // Upload new manifest.
            await videoUploaderService.UploadVideoAsync(
                video,
                isContentUploaded: true,
                fundPinning,
                fundDownload,
                userEthAddress,
                projectDirectory,
                cancellationToken,
                alreadyIndexedVideo.BatchId);

            return video.EthernaPermalinkReference;
        }
    }
}
