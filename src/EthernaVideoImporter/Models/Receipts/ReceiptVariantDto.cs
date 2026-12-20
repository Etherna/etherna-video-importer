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

namespace Etherna.VideoImporter.Models.Receipts
{
    internal sealed class ReceiptVariantDto
    {
        // Properties.
        public required int Height { get; init; }
        public required int Width { get; init; }
        public required string? Codecs { get; init; }
        public required ReceiptStreamDto Stream { get; init; }

        /// <summary>
        /// The position of the audio rendition of the variant among the renditions of the video, null when it has none
        /// </summary>
        public required int? AudioRendition { get; init; }
    }
}
