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
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    internal interface IMigrationService
    {
        // Methods.
        OperationType DecideOperation(IndexedVideo alreadyIndexedVideo, VideoMetadataBase sourceMetadata);

        Task<SubtitleFile> DownloadSubtitleFileAsync(
            SwarmReference manifestReference,
            SwarmUri captionSourceUri,
            VideoManifestCaptionSource captionSource,
            EncodedSubtitlesDirectory subtitlesDirectory);
        
        Task<ThumbnailFile> DownloadThumbnailFile(SwarmReference manifestReference, SwarmUri thumbSourceUri);

        Task<VideoEncodingBase> DownloadVideoEncodingFromManifestAsync(
            SwarmReference manifestReference,
            VideoManifest manifest);
    }
}
