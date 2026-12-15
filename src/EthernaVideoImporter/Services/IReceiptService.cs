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

using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.Receipts;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// The receipts that the steps of the import of a video leave in its directory when they complete. The next run
    /// goes on from the last one, and the files of the steps before it are deleted
    /// </summary>
    internal interface IReceiptService
    {
        /// <summary>
        /// Complete the chunks of the files of a video: the encoded video is deleted, since its chunks hold it
        /// </summary>
        /// <param name="video">The video, whose files have their Swarm reference</param>
        /// <param name="sourceState">The state of its source, null when it can't be known: no run takes the chunks again</param>
        /// <param name="projectDirectory">The directory of the video</param>
        Task CompleteContentChunksAsync(
            SourceVideo video,
            string[]? sourceState,
            ProjectDirectory projectDirectory);

        /// <summary>
        /// Complete the download of a YouTube video
        /// </summary>
        Task CompleteDownloadAsync(
            DownloadReceiptDto receipt,
            ProjectDirectory projectDirectory);

        /// <summary>
        /// Complete the encoding of a video, with its thumbnails and its subtitles: what the importer wrote to encode
        /// it is deleted
        /// </summary>
        /// <param name="video">The encoded video</param>
        /// <param name="sourceState">The state of its source, null when it can't be known: no run takes the files again</param>
        /// <param name="projectDirectory">The directory of the video</param>
        Task CompleteEncodingAsync(
            SourceVideo video,
            string[]? sourceState,
            ProjectDirectory projectDirectory);

        /// <summary>
        /// Save the postage batch of the chunks of a video
        /// </summary>
        Task SavePostageBatchAsync(
            PostageBatchReceiptDto receipt,
            ProjectDirectory projectDirectory);

        /// <summary>
        /// The completed download of a YouTube video, null when there is none. Its file is deleted once the video is
        /// encoded
        /// </summary>
        Task<DownloadReceiptDto?> TryGetDownloadAsync(ProjectDirectory projectDirectory);

        /// <summary>
        /// The video whose encoding a run completed, when this run would make the same, else null
        /// </summary>
        Task<SourceVideo?> TryGetEncodedVideoAsync(
            VideoMetadataBase videoMetadata,
            string[]? sourceState,
            ProjectDirectory projectDirectory);

        /// <summary>
        /// The postage batch that a run bought for the chunks of a video, null when there is none
        /// </summary>
        Task<PostageBatchReceiptDto?> TryGetPostageBatchAsync(ProjectDirectory projectDirectory);

        /// <summary>
        /// The video whose files a run put in chunks, when this run would make the same, else null: the chunks are
        /// deleted then
        /// </summary>
        Task<SourceVideo?> TryGetVideoInChunksAsync(
            VideoMetadataBase videoMetadata,
            string[]? sourceState,
            ProjectDirectory projectDirectory);
    }
}
