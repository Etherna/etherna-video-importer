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

using System.Threading;
using System;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    internal interface IAppVersionService
    {
        // Properties.
        Version CurrentVersion { get; }

        // Methods.
        /// <summary>
        /// Write the last release published on GitHub when it is newer than the running version
        /// </summary>
        /// <param name="cancellationToken">The cancellation token of the run. A check that fails, or that GitHub
        /// doesn't answer in time, is reported without throwing, but a canceled run throws</param>
        /// <returns>True when a newer release is available</returns>
        Task<bool> CheckNewVersionAsync(CancellationToken cancellationToken);
    }
}
