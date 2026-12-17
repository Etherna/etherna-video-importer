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

using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Users.Index.Models;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using System;

namespace Etherna.VideoImporter.Import
{
    /// <summary>
    /// A video going through the steps of its import: what the check finds, the work of the steps on it, and its
    /// result
    /// </summary>
    internal sealed class VideoImport(int number, VideoMetadataBase sourceMetadata)
    {
        // Properties.
        public IndexedVideo? IndexedVideo { get; set; }
        public bool IsContentInChunks { get; set; }
        public bool IsManifestOnly { get; set; } //the files of the video stay on Swarm
        public PublishedVideoManifest? LastValidManifest { get; set; }
        public int Number { get; } = number;
        public ProjectDirectory? ProjectDirectory { get; set; }
        public IDisposable? ProjectDirectoryLock { get; set; }
        public VideoImportResultBase? Result { get; set; }
        public VideoMetadataBase SourceMetadata { get; } = sourceMetadata;
        public string[]? SourceState { get; set; }
        public SourceVideo? Video { get; set; }
    }
}
