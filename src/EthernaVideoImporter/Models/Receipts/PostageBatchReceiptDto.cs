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
    /// The postage batch bought to upload a video, written as soon as it is created: a run that goes on with the same
    /// chunks takes it again
    /// </summary>
    internal sealed class PostageBatchReceiptDto
    {
        // Properties.
        public required string BatchId { get; init; }
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>
        /// The hashes of the chunks of every manifest uploaded with the batch: each run makes its own manifest, and the
        /// chunks of the ones before keep their place in the batch
        /// </summary>
        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required string[] ManifestChunkHashes { get; init; }
    }
}
