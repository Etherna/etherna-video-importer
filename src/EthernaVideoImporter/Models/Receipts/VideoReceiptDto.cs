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

using System;
using System.Diagnostics.CodeAnalysis;

namespace Etherna.VideoImporter.Models.Receipts
{
    /// <summary>
    /// A video whose encoding is complete, with its thumbnails and its subtitles, or whose files are in chunks too:
    /// what its manifest says of the files, so that they can be deleted once they are in chunks
    /// </summary>
    internal sealed class VideoReceiptDto
    {
        // Properties.
        /// <summary>
        /// What the files depend on, the source of the video and the settings of its encoding: a run takes them when
        /// it would make the same
        /// </summary>
        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required string[] Origin { get; init; }

        /// <summary>
        /// The number of the chunks of the files, null while they are not in chunks
        /// </summary>
        public required int? ChunksCount { get; init; }

        public required TimeSpan Duration { get; init; }
        public required ReceiptFileDto MasterPlaylist { get; init; }

        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required ReceiptVariantDto[] Variants { get; init; }

        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required ReceiptAudioVariantDto[] AudioVariants { get; init; }

        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required ReceiptRenditionDto[] Renditions { get; init; }

        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required ReceiptStreamDto[] IFramePlaylists { get; init; }

        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required ReceiptThumbnailDto[] Thumbnails { get; init; }

        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required ReceiptSubtitleDto[] Subtitles { get; init; }
    }
}
