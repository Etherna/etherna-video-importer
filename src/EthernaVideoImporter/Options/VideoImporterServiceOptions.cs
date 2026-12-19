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

namespace Etherna.VideoImporter.Options
{
    internal sealed class VideoImporterServiceOptions
    {
        public string? ApiKey { get; set; }
        public string? CustomWorkingDirectory { get; set; }
        public bool ForceVideoUpload { get; set; }
        public bool FundDownload { get; set; }
        public bool FundPinning { get; set; }
        public bool RemoveMissingVideosFromSource { get; set; }
        public bool RemoveUnrecognizedVideos { get; set; }
        public bool UnpinRemovedVideos { get; set; }
    }
}
