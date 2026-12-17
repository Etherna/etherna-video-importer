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
using Etherna.Sdk.Users.Index.Clients;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Import;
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
        ICleanerVideoService cleanerVideoService,
        IEthernaUserIndexClient ethernaIndexClient,
        IEthernaSignInService ethernaSignInService,
        ImportOutcome importOutcome,
        ImportPipeline importPipeline,
        IIoService ioService,
        IOptions<EthernaVideoImporterOptions> options,
        IResultReporterService resultReporterService,
        TimeProvider timeProvider)
        : IEthernaVideoImporter
    {
        // Fields.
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

            // Import the videos, every step working at the same time, each on a different video.
            ioService.WriteLine("Start importing videos");

            using var results = new ImportResults(importOutcome, ioService, resultReporterService);
            using var run = new ImportRun(
                videoProvider,
                workingDirectory,
                totalSourceVideo,
                userEthAddress,
                userVideosOnIndex,
                ethernaIndexParameters.VideoTitleMaxLength,
                ethernaIndexParameters.VideoDescriptionMaxLength,
                forceVideoUpload,
                fundDownload,
                fundPinning,
                results,
                cancellationToken);
            await importPipeline.ImportVideosAsync(sourceListing.VideosMetadata, run);
            var sessionEndedException = run.SessionEndedException;
            var importSummaryModelView = new ImportSummaryModelView();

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
                            await results.AddAsync(removalResult);
                        }

                    if (removeUnrecognizedVideos)
                        await foreach (var removalResult in cleanerVideoService.DeleteExogenousVideosAsync(
                                           userVideosOnIndex,
                                           unpinRemovedVideos,
                                           cancellationToken))
                        {
                            if (removalResult.IsRemoved)
                                importSummaryModelView.TotDeletedExogenous++;
                            await results.AddAsync(removalResult);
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
                 
                 Total video processed: {results.VideoImportResults.Count}
                 Total video imported: {results.VideoImportResults.OfType<VideoImportResultSucceeded>().Count(r => r is { IsManifestUploaded: true, IsContentUploaded: true })}
                 Total video updated: {results.VideoImportResults.OfType<VideoImportResultSucceeded>().Count(r => r is { IsManifestUploaded: true, IsContentUploaded: false })}
                 Total video skipped (already present): {results.VideoImportResults.OfType<VideoImportResultSucceeded>().Count(r => r is { IsManifestUploaded: false, IsContentUploaded: false })}
                 Total video with errors: {results.VideoImportResults.OfType<VideoImportResultFailed>().Count()}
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
    }
}
