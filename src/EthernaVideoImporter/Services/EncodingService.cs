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

using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.VideoImporter.Models.Domain.Directories;
using System.Threading;
using System;
using System.Linq;
using System.Threading.Tasks;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    internal sealed class EncodingService(
        IFFmpegService ffMpegService,
        IIoService ioService)
        : IEncodingService
    {
        // Consts.
        public const VideoType DefaultVideoType = VideoType.Hls;
        public static readonly int[] ThumbnailHeightResolutions = [480, 960, 1280];
        public static readonly int[] VideoHeightResolutions = [360, 480, 720, 1080, 1440, 2160, 4320];

        // Methods.
        public async Task<SubtitleFile[]> EncodeSubtitlesFromSourceVariantAsync(
            VideoVariantBase sourceVariant,
            ClosedCaptionTrackInfo[] subtitleTracks,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(subtitleTracks);

            if (subtitleTracks.Length == 0)
                return [];

            ioService.WriteLine($"Encoding subtitles [{string.Join(", ", subtitleTracks.Select(t => t.Language.Name))}]...");

            //the subtitles a run before encoded are encoded again
            encodedDirectory.SubtitlesDir.CreateEmptyDirectory();
            var encodedSubFiles = await ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                sourceVariant,
                subtitleTracks,
                encodedDirectory.SubtitlesDir,
                cancellationToken);
            
            ioService.WriteLine($"Encoded subtitles");

            return encodedSubFiles;
        }

        public Task<ThumbnailFile[]> EncodeThumbnailsAsync(
            BasicUUri sourceThumbnailUri,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sourceThumbnailUri);

            //the thumbnails a run before encoded are encoded again
            encodedDirectory.ThumbnailDir.CreateEmptyDirectory();
            return ffMpegService.EncodeThumbnailsAsync(
                sourceThumbnailUri,
                ThumbnailHeightResolutions,
                encodedDirectory.ThumbnailDir,
                cancellationToken);
        }

        public Task<VideoEncodingBase> EncodeVideoAsync(
            VideoEncodingBase sourceEncoding,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken,
            VideoType outputEncoding = DefaultVideoType) =>
            EncodeVideoAsync(sourceEncoding.BestVariant, encodedDirectory, cancellationToken, outputEncoding);

        public async Task<VideoEncodingBase> EncodeVideoAsync(
            VideoVariantBase sourceVariant,
            EncodedDirectory encodedDirectory,
            CancellationToken cancellationToken,
            VideoType outputEncoding = DefaultVideoType)
        {
            ArgumentNullException.ThrowIfNull(sourceVariant);

            var encodedVideo = await ffMpegService.EncodeVideoAsync(
                sourceVariant,
                VideoHeightResolutions.OrderDescending()
                                      .ToArray(),
                outputEncoding,
                encodedDirectory.VideoDir,
                cancellationToken);

            foreach (var variant in encodedVideo.Variants)
                ioService.WriteLine($"Encoded video variant {variant.Width}x{variant.Height}, size: {variant.TotalByteSize} byte");
            if (encodedVideo is HlsVideoEncoding hlsEncoding)
                foreach (var audioRendition in hlsEncoding.AudioRenditions)
                    ioService.WriteLine($"Encoded audio rendition, size: {audioRendition.TotalByteSize} byte");

            return encodedVideo;
        }

        public string[] GetVideoEncodingSettings() => ffMpegService.GetHlsEncodingSettings(VideoHeightResolutions);
    }
}
