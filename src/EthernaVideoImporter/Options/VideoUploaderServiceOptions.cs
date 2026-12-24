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

namespace Etherna.VideoImporter.Options
{
    internal sealed class VideoUploaderServiceOptions
    {
        // Consts.
        /// <summary>
        /// The highest level: a chunk tries its keys only until one places it in a bucket with the fewest chunks, so
        /// a lower limit spares little work, and leaves the buckets less even
        /// </summary>
        public const ushort DefaultCompactLevel = ushort.MaxValue;
        public static readonly TimeSpan DefaultTtlPostageStamp = TimeSpan.FromDays(365);

        // Properties.
        /// <summary>
        /// Whether every purchase and every dilution of a postage batch is accepted, without asking the user
        /// </summary>
        public bool AcceptPurchaseOfAllBatches { get; set; }

        /// <summary>
        /// The compaction level of the chunks of an upload: the keys tried for each chunk, to place it in the bucket
        /// of the postage batch with the fewest chunks, 0 for none. A compacted chunk is encrypted with its key, and
        /// the reference of its file holds it
        /// </summary>
        public ushort CompactLevel { get; set; } = DefaultCompactLevel;
        public bool IsDryRun { get; set; } //move on IndexService when ready https://etherna.atlassian.net/browse/EVI-109
        public TimeSpan TtlPostageStamp { get; set; } = DefaultTtlPostageStamp;
    }
}
