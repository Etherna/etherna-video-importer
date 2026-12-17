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

using Etherna.VideoImporter.Services;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import.Steps
{
    /// <summary>
    /// Create the chunks of the files of an encoded video, and complete them with their receipt. A video whose files
    /// stay on Swarm, or already in chunks from a run before, doesn't need it
    /// </summary>
    internal sealed class ContentChunksStep(
        IReceiptService receiptService,
        IVideoUploaderService videoUploaderService)
        : ImportStepBase("chunks")
    {
        // Methods.
        public override bool IsNeededBy(VideoImport import) => import is { IsManifestOnly: false, IsContentInChunks: false };

        public override async Task RunAsync(VideoImport import, ImportRun run, CancellationToken cancellationToken)
        {
            var projectDirectory = import.ProjectDirectory!;
            await videoUploaderService.CreateContentChunksAsync(import.Video!, projectDirectory, cancellationToken);
            await receiptService.CompleteContentChunksAsync(import.Video!, import.SourceState, projectDirectory);
            import.IsContentInChunks = true;
        }
    }
}
