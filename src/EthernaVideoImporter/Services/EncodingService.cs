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
using Etherna.VideoImporter.Options;
using Microsoft.Extensions.Options;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    internal sealed class EncodingService(
        IFFmpegService ffMpegService,
        IIoService ioService,
        IOptions<EncoderServiceOptions> options)
        : IEncodingService
    {
        // Consts.
        public const VideoType DefaultVideoType = VideoType.Hls;
        public static readonly int[] ThumbnailHeightResolutions = [480, 960, 1280];
        public static readonly int[] VideoHeightResolutions = [360, 480, 720, 1080, 1440, 2160, 4320];

        // Fields.
        [SuppressMessage("CodeQuality", "IDE0052:Remove unread private members", Justification = "Will be used")]
        [SuppressMessage("Performance", "CA1823:Avoid unused private fields")]
        private readonly EncoderServiceOptions options = options.Value;

        // Methods.
        public async Task<SubtitleFile[]> EncodeSubtitlesFromSourceVariantAsync(
            VideoVariantBase sourceVariant,
            ClosedCaptionTrackInfo[] subtitleTracks,
            EncodedDirectory encodedDirectory)
        {
            ArgumentNullException.ThrowIfNull(subtitleTracks);

            if (subtitleTracks.Length == 0)
                return [];

            ioService.WriteLine($"Encoding subtitles [{string.Join(", ", subtitleTracks.Select(t => t.Language.Name))}]...");

            //the subtitles a run before encoded are encoded again
            var encodedSubFiles = await ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                sourceVariant,
                subtitleTracks,
                encodedDirectory.SubtitlesDir.CreateEmptyDirectory().FullName);
            
            ioService.WriteLine($"Encoded subtitles");

            return encodedSubFiles;
        }

        public Task<ThumbnailFile[]> EncodeThumbnailsAsync(
            BasicUUri sourceThumbnailUri,
            EncodedDirectory encodedDirectory)
        {
            ArgumentNullException.ThrowIfNull(sourceThumbnailUri);

            //the thumbnails a run before encoded are encoded again
            return ffMpegService.EncodeThumbnailsAsync(
                sourceThumbnailUri,
                ThumbnailHeightResolutions,
                encodedDirectory.ThumbnailDir.CreateEmptyDirectory().FullName);
        }

        public Task<VideoEncodingBase> EncodeVideoAsync(
            VideoEncodingBase sourceEncoding,
            EncodedDirectory encodedDirectory,
            VideoType outputEncoding = DefaultVideoType) =>
            EncodeVideoAsync(sourceEncoding.BestVariant, encodedDirectory, outputEncoding);

        public async Task<VideoEncodingBase> EncodeVideoAsync(
            VideoVariantBase sourceVariant,
            EncodedDirectory encodedDirectory,
            VideoType outputEncoding = DefaultVideoType)
        {
            ArgumentNullException.ThrowIfNull(sourceVariant);

            var encodedVideo = await ffMpegService.EncodeVideoAsync(
                sourceVariant,
                VideoHeightResolutions.OrderDescending()
                                      .ToArray(),
                outputEncoding,
                encodedDirectory.VideoDir.CreateDirectory().FullName);

            foreach (var variant in encodedVideo.Variants)
                ioService.WriteLine($"Encoded video variant {variant.Width}x{variant.Height}, size: {variant.TotalByteSize} byte");

            return encodedVideo;
        }
    }
}
