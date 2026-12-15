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

using System.IO;

namespace Etherna.VideoImporter.Models.Domain.Directories
{
    internal class ChunksDirectory : DirectoryBase
    {
        // Consts.
        public const string DirName = "chunks";
        public const string PostageBatchReceiptFileName = "batch.json";

        // Constructor.
        public ChunksDirectory(string parentDirPath)
            : base(parentDirPath, DirName)
        {
            ContentDir = new(DirPath);
            ManifestDir = new(DirPath);
        }

        // Properties.
        /// <summary>
        /// The chunks of the files of the video, which a run takes from the one before
        /// </summary>
        public ContentChunksDirectory ContentDir { get; }

        /// <summary>
        /// The chunks of the manifest of the video, made again by every run
        /// </summary>
        public ManifestChunksDirectory ManifestDir { get; }

        /// <summary>
        /// The receipt of the postage batch bought for the chunks. It is with them since it is of no use without: the
        /// batch has no place for other ones
        /// </summary>
        public string PostageBatchReceiptPath => Path.Combine(DirPath, PostageBatchReceiptFileName);

        /// <summary>
        /// The receipt of the chunks of the files of the video, written when they are all there
        /// </summary>
        public string ReceiptPath => Path.Combine(DirPath, ReceiptFileName);
    }
}
