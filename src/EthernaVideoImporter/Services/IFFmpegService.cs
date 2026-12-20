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
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using System.Threading.Tasks;
using System.Threading;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    internal interface IFFmpegService
    {
        // Methods.
        Task<VideoEncodingBase> DecodeVideoEncodingFromUUriAsync(
            BasicUUri mainFileUri,
            CancellationToken cancellationToken,
            SwarmAddress? swarmAddress = null);
        
        Task<SubtitleFile[]> EncodeSubtitlesFromSourceVariantAsync(
            VideoVariantBase inputVariant,
            ClosedCaptionTrackInfo[] subtitleTracks,
            EncodedSubtitlesDirectory outputDirectory,
            CancellationToken cancellationToken);

        /// <summary>
        /// Encode an image as a jpeg thumbnail for each width, with the aspect ratio of the image, and the blurhash
        /// of the image
        /// </summary>
        /// <param name="inputImageUri">The image, local or online</param>
        /// <param name="outputWidths">The width of each thumbnail</param>
        /// <param name="outputDirectory">The directory of the thumbnails, each named after its height</param>
        /// <param name="cancellationToken">The cancellation token, which kills FFmpeg</param>
        /// <returns>The thumbnails, in the order of their widths</returns>
        Task<ThumbnailFile[]> EncodeThumbnailsAsync(
            BasicUUri inputImageUri,
            int[] outputWidths,
            EncodedThumbnailDirectory outputDirectory,
            CancellationToken cancellationToken);

        /// <summary>
        /// Encode a video variant at each height. The encoding of the same command that completed in the output
        /// directory is taken as it is, when its input is a local file not written since; else what the directory
        /// holds is deleted, and the video encoded
        /// </summary>
        /// <param name="inputVideoVariant">The variant to encode</param>
        /// <param name="outputHeights">The height of each variant</param>
        /// <param name="outputType">The type of the encoding</param>
        /// <param name="outputDirectory">The directory of the encoding</param>
        /// <param name="cancellationToken">The cancellation token, which kills FFmpeg</param>
        Task<VideoEncodingBase> EncodeVideoAsync(
            VideoVariantBase inputVideoVariant,
            int[] outputHeights,
            VideoType outputType,
            EncodedVideoDirectory outputDirectory,
            CancellationToken cancellationToken);
        
        /// <summary>
        /// Extract a frame of a video as a jpeg, with the resolution of the video, among the files that are deleted once
        /// the video is encoded
        /// </summary>
        /// <returns>The path of the image</returns>
        Task<string> ExtractThumbnailAsync(
            VideoVariantBase inputVideoVariant,
            SourceDirectory outputDirectory,
            CancellationToken cancellationToken);
        
        Task<string> GetFFmpegBinaryPathAsync();
        
        Task<string> GetFFprobeBinaryPathAsync();

        /// <summary>
        /// The settings of an HLS encoding: the args of FFmpeg for the same input, whatever the video. They change
        /// with the options of the user, and with the way the importer encodes
        /// </summary>
        /// <param name="outputHeights">The height of each variant</param>
        string[] GetHlsEncodingSettings(int[] outputHeights);

        /// <summary>
        /// Read how the streams of a file are encoded: their codecs, the format of the pixels and the order of the fields
        /// </summary>
        Task<FFProbeResultDto> GetStreamsInfoAsync(string videoFileAbsoluteUri, CancellationToken cancellationToken);
        
        Task<FFProbeResultDto> GetVideoInfoAsync(string videoFileAbsoluteUri, CancellationToken cancellationToken);
    }
}