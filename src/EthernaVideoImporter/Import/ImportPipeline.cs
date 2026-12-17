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
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Import.Steps;
using Etherna.VideoImporter.Models.Domain;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import
{
    /// <summary>
    /// The steps of the import of the videos, in their order, working at the same time, each on a different video.
    /// A video takes the place of the next step before leaving the one it holds: so a completed step waits for the
    /// next one to be free, and doesn't start another video meanwhile. The lines of each step start with the prefix
    /// of the step and of the video. A video that fails leaves the steps alone, and the end of the session stops every
    /// step, failing the videos in progress with it. A canceled run stops them, keeping their work for the next run
    /// </summary>
    internal sealed class ImportPipeline(
        CheckStep checkStep,
        ContentChunksStep contentChunksStep,
        DownloadStep downloadStep,
        EncodingStep encodingStep,
        IIoService ioService,
        UploadStep uploadStep,
        UploadWaitingStep uploadWaitingStep)
    {
        // Fields.
        //the steps after the check, in their order
        private readonly ImportStepBase[] stepsAfterCheck =
            [downloadStep, encodingStep, contentChunksStep, uploadWaitingStep, uploadStep];

        // Methods.
        /// <summary>
        /// Import the videos of a run, each one as soon as the check is free. None starts once the session is over or
        /// the run is canceled, and a canceled run waits for the videos in progress to stop
        /// </summary>
        public async Task ImportVideosAsync(IEnumerable<VideoMetadataBase> videosMetadata, ImportRun run)
        {
            ArgumentNullException.ThrowIfNull(run);

            var imports = new List<Task>();
            foreach (var (sourceMetadata, i) in videosMetadata.Select((m, i) => (m, i)))
            {
                //the video holding the place of the check leaves it also when it stops for the cancellation, and the
                //run waits for it anyway
                await checkStep.TakePlaceAsync();
                if (run.Cancellation.IsCancellationRequested)
                {
                    checkStep.LeavePlace();
                    break;
                }

                imports.Add(ImportVideoAsync(new VideoImport(i + 1, sourceMetadata), run));
            }

            await Task.WhenAll(imports);
        }

        // Helpers.
        /// <summary>
        /// Import a video through the steps it needs, starting holding the place of the check, taken for it by the
        /// run. Its result is added to the ones of the run as it ends, but for a canceled run
        /// </summary>
        private async Task ImportVideoAsync(VideoImport import, ImportRun run)
        {
            var cancellationToken = run.Cancellation.Token;
            ImportStepBase heldStep = checkStep;
            try
            {
                using (ioService.BeginPrefix($"{checkStep.Name} #{import.Number}"))
                    await checkStep.RunAsync(import, run, cancellationToken);

                //a skipped video ends at the check
                if (import.Result is null)
                    foreach (var step in stepsAfterCheck)
                    {
                        if (!step.IsNeededBy(import))
                            continue;

                        heldStep = await step.TakePlaceFromAsync(heldStep, cancellationToken);
                        using (ioService.BeginPrefix($"{step.Name} #{import.Number}"))
                            await step.RunAsync(import, run, cancellationToken);
                    }

                using (ioService.BeginPrefix($"{heldStep.Name} #{import.Number}"))
                    ioService.WriteSuccessLine("Video imported successfully");
            }
            //a canceled run is not a failed import: the run ends, keeping the work on the video for the next one
            catch (Exception ex) when (!run.CancellationToken.IsCancellationRequested)
            {
                using var prefix = ioService.BeginPrefix($"{heldStep.Name} #{import.Number}");

                //with the session over no request of the user can succeed: every step stops, and the videos in
                //progress fail with it
                if (ex.FindSessionEnded() is { } sessionEnded && await run.StopAtTheEndOfTheSessionAsync(sessionEnded))
                    ioService.WriteErrorLine("The session is over: the import stops, sign in again to go on");
                if (ex is OperationCanceledException && run.SessionEndedException is not null)
                {
                    import.Result = new VideoImportResultFailed(import.SourceMetadata, run.SessionEndedException);
                    ioService.WriteErrorLine($"Import of video {import.SourceMetadata.SourceId} stopped");
                }
                else
                {
                    import.Result = new VideoImportResultFailed(import.SourceMetadata, ex);
                    ioService.WriteErrorLine($"Exception importing video {import.SourceMetadata.SourceId}");
                    ioService.WriteException(ex);
                }
            }
            finally
            {
                heldStep.LeavePlace();

                // Release the directory of the video.
                //the work on a video not imported is kept for the next run, and a directory taken by another run is
                //left to it
                if (import.ProjectDirectoryLock is not null)
                    using (ioService.BeginPrefix($"{heldStep.Name} #{import.Number}"))
                    {
                        import.ProjectDirectoryLock.Dispose();
                        var projectDirectory = import.ProjectDirectory!;
                        try
                        {
                            if (import.Result is not VideoImportResultSucceeded && projectDirectory.HoldsWork())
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

            //every import that isn't canceled ends with a result, of success or of failure
            await run.Results.AddAsync(import.Result!);
        }
    }
}
