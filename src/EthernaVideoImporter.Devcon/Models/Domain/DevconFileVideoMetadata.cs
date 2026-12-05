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

using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Core.Utilities;
using System;
using System.Collections.Generic;

namespace Etherna.VideoImporter.Devcon.Models.Domain
{
    internal sealed class DevconFileVideoMetadata : YouTubeVideoMetadataBase
    {
        // Constructor.
        public DevconFileVideoMetadata(
            string title,
            string description,
            string devconFilePath,
            string devconFileRelativePath,
            IYoutubeDownloader youtubeDownloader,
            string youtubeId,
            SwarmHash? swarmHash,
            IVideoProvider videoProvider)
            : base(youtubeDownloader, "https://youtu.be/" + youtubeId, null, videoProvider, description, title)
        {
            if (string.IsNullOrWhiteSpace(devconFileRelativePath))
                throw new ArgumentException("Value cannot be null or whitespace.", nameof(devconFileRelativePath));
            
            // Generate Id and old Ids.
            SourceId = ToSourceId(devconFileRelativePath);
            SourceOldIds = ToSourceOldIds(devconFileRelativePath);

            DevconFilePath = devconFilePath;
            DevconFileRelativePath = devconFileRelativePath;
            SwarmHash = swarmHash;
        }

        // Properties.
        public string DevconFilePath { get; }
        public string DevconFileRelativePath { get; }
        public override string SourceId { get; }
        public override IEnumerable<string> SourceOldIds { get; }
        public SwarmHash? SwarmHash { get; }

        // Static methods.
        /// <summary>
        /// The id of the video of a file, from the path of the file relative to the archive. The same file has the
        /// same ids, whatever the system that listed it, and whether it can be read or not
        /// </summary>
        public static string ToSourceId(string devconFileRelativePath) =>
            devconFileRelativePath.Replace('\\', '/'); //use unix-like path

        /// <summary>
        /// The old ids of the video of a file, from the path of the file relative to the archive
        /// </summary>
        public static IEnumerable<string> ToSourceOldIds(string devconFileRelativePath) =>
            [devconFileRelativePath.Replace('/', '\\')]; //migrate from windows-like path
    }
}
