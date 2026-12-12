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

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// Uploader services
    /// </summary>
    internal interface IVideoUploaderService
    {
        /// <summary>
        /// Pin a video on the gateway, trying again after a failure: a failure that goes on is written, and doesn't
        /// fail the video. A video already pinned is pinned again, the gateway records its pin once
        /// </summary>
        /// <param name="videoManifestReference">The manifest of the video, pinned with all the files it references</param>
        public Task FundPinningAsync(SwarmReference videoManifestReference);

        /// <summary>
        /// Start to upload all video data (manifest, video with all available resolutions, thumbnail, index).
        /// </summary>
        /// <param name="video">Video data</param>
        /// <param name="fundPinning">Pin video</param>
        /// <param name="fundDownload">Offer video contents for free</param>
        /// <param name="ownerEthAddress">Owner eth address</param>
        /// <param name="batchId">Use existing batch id</param>
        public Task UploadVideoAsync(
            SourceVideo video,
            bool fundPinning,
            bool fundDownload,
            string ownerEthAddress,
            ProjectDirectory projectDirectory,
            PostageBatchId? batchId = null);
    }
}
