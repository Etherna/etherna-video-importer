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
using Etherna.VideoImporter.Services;
using System.Collections.Generic;

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// The videos of the files of a directory. The directory owns every published video of its files, also when
    /// published from the file alone, and none of the other directories, the ones it contains included
    /// </summary>
    internal sealed class DirectorySourceListing(
        IVideoProvider videoProvider,
        IEnumerable<VideoMetadataBase> videosMetadata,
        string directoryId)
        : SourceListing(videoProvider, videosMetadata)
    {
        // Methods.
        public override bool Owns(VideoManifestPersonalData personalData) =>
            base.Owns(personalData) &&
            personalData.SourceChannelId == directoryId;
    }
}
