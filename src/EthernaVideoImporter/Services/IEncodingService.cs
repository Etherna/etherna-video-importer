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

using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.VideoImporter.Models.Domain.Directories;
using System.Threading.Tasks;
using System.Threading;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    internal interface IEncodingService
    {
        Task<SubtitleFile[]> EncodeSubtitlesFromSourceVariantAsync(
            VideoVariantBase sourceVariant,
            ClosedCaptionTrackInfo[] subtitleTracks,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken);
        
        Task<ThumbnailFile[]> EncodeThumbnailsAsync(
            BasicUUri sourceThumbnailUri,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken);
        
        Task<VideoEncodingBase> EncodeVideoAsync(
            VideoEncodingBase sourceEncoding,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken,
            VideoType outputEncoding = EncodingService.DefaultVideoType);
        
        Task<VideoEncodingBase> EncodeVideoAsync(
            VideoVariantBase sourceVariant,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken,
            VideoType outputEncoding = EncodingService.DefaultVideoType);

        /// <summary>
        /// The settings that a video is encoded with, the options of the user included: an encoding made with other
        /// ones is not the same
        /// </summary>
        string[] GetVideoEncodingSettings();
    }
}
