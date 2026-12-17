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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import
{
    /// <summary>
    /// The results of a run, each one reported as soon as it completes, one at a time. A failed result fails the
    /// outcome of the run, and a result that can't be reported leaves the report incomplete, while the run goes on
    /// </summary>
    internal sealed class ImportResults(
        ImportOutcome importOutcome,
        IIoService ioService,
        IResultReporterService resultReporterService)
        : IDisposable
    {
        // Fields.
        private readonly SemaphoreSlim reportLock = new(1, 1);
        private readonly List<VideoImportResultBase> videoImportResults = [];

        // Properties.
        public IReadOnlyList<VideoImportResultBase> VideoImportResults => videoImportResults;

        // Methods.
        /// <summary>
        /// Add the result of the import of a video, and report it. Etherna references are reported also for a video
        /// already on the index, so that a run fills in the ones a run before missed for an error
        /// </summary>
        public async Task AddAsync(VideoImportResultBase importResult)
        {
            await reportLock.WaitAsync(CancellationToken.None);
            try
            {
                videoImportResults.Add(importResult);
                if (importResult is VideoImportResultFailed)
                    importOutcome.HasFailedResults = true;
                await TryReportAsync(
                    () => resultReporterService.ReportResultAsync(importResult),
                    "Unable to report etherna import result");
            }
            finally
            {
                reportLock.Release();
            }
        }

        /// <summary>
        /// Add the result of the removal of a video from the index, and report it
        /// </summary>
        public async Task AddAsync(VideoRemovalResult removalResult)
        {
            ArgumentNullException.ThrowIfNull(removalResult);

            await reportLock.WaitAsync(CancellationToken.None);
            try
            {
                if (!removalResult.IsRemoved)
                    importOutcome.HasFailedResults = true;
                await TryReportAsync(
                    () => resultReporterService.ReportResultAsync(removalResult),
                    "Unable to report etherna removal result");
            }
            finally
            {
                reportLock.Release();
            }
        }

        public void Dispose() => reportLock.Dispose();

        // Helpers.
        private async Task TryReportAsync(Func<Task> report, string errorMessage)
        {
            try
            {
                await report();
            }
            catch (Exception ex)
            {
                ioService.WriteErrorLine(errorMessage);
                ioService.WriteException(ex);
                importOutcome.IsReportIncomplete = true;
            }
        }
    }
}
