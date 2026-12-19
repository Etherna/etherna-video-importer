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

using Etherna.VideoImporter.Commands;
using Etherna.VideoImporter.Commands.Evi;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// Launches an import for the command of its source: it configures the services of the import with the options of the
    /// commands, builds them, and leaves the import to <see cref="IVideoImporterService"/>
    /// </summary>
    internal interface IImportLauncherService
    {
        /// <summary>
        /// Launch the import of the videos of a source, and wait for its end
        /// </summary>
        /// <param name="source">The source of the videos</param>
        /// <param name="eviOptions">The options of the evi command</param>
        /// <param name="importOptions">The options of the import command</param>
        /// <param name="cancellationToken">The cancellation token of the run</param>
        /// <typeparam name="TVideoProvider">The provider listing the videos of the source</typeparam>
        /// <typeparam name="TSource">The type of the source</typeparam>
        Task LaunchAsync<TVideoProvider, TSource>(
            TSource source,
            EviCommandOptions eviOptions,
            ImportCommandOptions importOptions,
            CancellationToken cancellationToken)
            where TVideoProvider : IVideoProvider<TSource>;
    }
}
