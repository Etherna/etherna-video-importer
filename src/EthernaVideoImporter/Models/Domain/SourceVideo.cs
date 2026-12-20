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
using Etherna.SwarmSdk.Models;
using System;

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// The video of a source: the video of the SDK, built with the texts of its source metadata, plus what the
    /// importer knows of it on the index
    /// </summary>
    internal sealed class SourceVideo(
        VideoMetadataBase metadata,
        SubtitleFile[] subtitleFiles,
        ThumbnailFile[] thumbnailFiles,
        VideoEncodingBase videoEncoding)
        : Video(
            metadata.Title,
            metadata.Description,
            metadata.IsNsfw,
            subtitleFiles,
            thumbnailFiles,
            videoEncoding)
    {
        // Properties.
        public string? EthernaIndexId { get; set; }
        public SwarmReference? EthernaPermalinkReference { get; set; }
        /// <summary>
        /// The date the video was created the first time, when a manifest is already published for it:
        /// the creation date of that manifest, which the new one keeps
        /// </summary>
        public DateTimeOffset? FirstCreatedAt { get; set; }
        /// <summary>
        /// The personal data of the video already on the index, when the video is on it
        /// </summary>
        public VideoManifestPersonalData? IndexedPersonalData { get; set; }
        public VideoMetadataBase Metadata { get; } = metadata;
    }
}
