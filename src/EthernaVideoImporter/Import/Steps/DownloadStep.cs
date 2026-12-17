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
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import.Steps
{
    /// <summary>
    /// Download a video from its source into its directory. A video already encoded by a run before doesn't need it
    /// </summary>
    internal sealed class DownloadStep() : ImportStepBase("download")
    {
        // Methods.
        public override bool IsNeededBy(VideoImport import) => import.Video is null;

        public override Task RunAsync(VideoImport import, ImportRun run, CancellationToken cancellationToken) =>
            run.VideoProvider.DownloadVideoAsync(import.SourceMetadata, import.ProjectDirectory!, cancellationToken);
    }
}
