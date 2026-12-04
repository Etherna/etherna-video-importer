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

using Etherna.VideoImporter.Core.Models.Domain;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Core.Services
{
    /// <summary>
    /// Reports the result of each video of a run as soon as it completes, so a run that ends early leaves the
    /// results of what it did
    /// </summary>
    public interface IResultReporterService
    {
        /// <summary>
        /// Report the result of the import of a video.
        /// </summary>
        /// <param name="importResult">The result</param>
        Task ReportResultAsync(
            VideoImportResultBase importResult);

        /// <summary>
        /// Report the result of the removal of a video from the index.
        /// </summary>
        /// <param name="removalResult">The result</param>
        Task ReportResultAsync(
            VideoRemovalResult removalResult);

        /// <summary>
        /// Start the report of a run, before its first result: the output is left with the results of this run
        /// alone.
        /// </summary>
        Task StartReportAsync();
    }
}
