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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using System.Threading.Tasks;
using System.Threading;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// Uploader services
    /// </summary>
    internal interface IVideoUploaderService
    {
        /// <summary>
        /// Create the chunks of the files of a video in its directory, and give each file its Swarm reference. The
        /// chunks that a run before left there are deleted. The chunks of all the files are compacted together, at
        /// the level of the options
        /// </summary>
        /// <param name="video">The encoded video</param>
        /// <param name="projectDirectory">The directory of the video</param>
        /// <param name="cancellationToken">The cancellation token</param>
        public Task CreateContentChunksAsync(
            SourceVideo video,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken);

        /// <summary>
        /// Pin a video on the gateway, trying again after a failure: a failure that goes on is written, and doesn't
        /// fail the video. A video already pinned is pinned again, the gateway records its pin once
        /// </summary>
        /// <param name="videoManifestReference">The manifest of the video, pinned with all the files it references</param>
        /// <param name="cancellationToken">The cancellation token</param>
        public Task FundPinningAsync(SwarmReference videoManifestReference, CancellationToken cancellationToken);

        /// <summary>
        /// Upload a video with its manifest, and list it on the index. The manifest is compacted in the buckets that
        /// the other chunks of its postage batch leave free
        /// </summary>
        /// <param name="video">The video, whose files have their Swarm reference</param>
        /// <param name="isContentUploaded">True when the files of the video are already on Swarm, and only its manifest
        /// is uploaded, false to upload the chunks of its files too</param>
        /// <param name="fundPinning">Pin video</param>
        /// <param name="fundDownload">Offer video contents for free</param>
        /// <param name="ownerEthAddress">Owner eth address</param>
        /// <param name="projectDirectory">The directory of the video</param>
        /// <param name="cancellationToken">The cancellation token</param>
        /// <param name="batchId">The postage batch of the published video, to upload with it: the node tells the
        /// chunks that its buckets hold, and a chunk that finds its bucket full fails the upload. Null to take the
        /// batch that a run before bought for the video, or to buy one</param>
        /// <exception cref="Etherna.SwarmSdk.Exceptions.PostageBucketFullException">
        /// A chunk has no place in the given postage batch. Nothing is uploaded.
        /// </exception>
        public Task UploadVideoAsync(
            SourceVideo video,
            bool isContentUploaded,
            bool fundPinning,
            bool fundDownload,
            string ownerEthAddress,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken,
            PostageBatchId? batchId = null);
    }
}
