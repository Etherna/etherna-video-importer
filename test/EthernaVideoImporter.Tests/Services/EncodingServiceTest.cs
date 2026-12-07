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
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    public sealed class EncodingServiceTest : IDisposable
    {
        // Fields.
        private readonly EncodedDirectory encodedDirectory;
        private readonly EncodingService encodingService;
        private readonly Mock<IFFmpegService> ffMpegServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();

        // Constructor and dispose.
        public EncodingServiceTest()
        {
            encodedDirectory = new EncodedDirectory(tempDirectory.DirPath);
            encodingService = new EncodingService(
                ffMpegServiceMock.Object,
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(new EncoderServiceOptions()),
                uFileProvider);
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task EncodeSubtitlesFromSourceVariantAsync_EncodesTheTracksIntoTheSubtitlesDirectory()
        {
            // Setup.
            var sourceVariant = BuildSourceEncoding((720, 1280)).BestVariant;
            ClosedCaptionTrackInfo[] subtitleTracks =
            [
                new("https://example.com/en", new Language("en", "English"), false),
                new("https://example.com/it", new Language("it", "Italian"), true)
            ];
            SubtitleFile[] encodedSubtitles = [];
            ffMpegServiceMock
                .Setup(f => f.EncodeSubtitlesFromSourceVariantAsync(
                    sourceVariant,
                    subtitleTracks,
                    encodedDirectory.SubtitlesDir.DirPath))
                .ReturnsAsync(encodedSubtitles);

            // Action.
            var result = await encodingService.EncodeSubtitlesFromSourceVariantAsync(
                sourceVariant,
                subtitleTracks,
                encodedDirectory);

            // Assert.
            Assert.Same(encodedSubtitles, result);
            Assert.True(encodedDirectory.SubtitlesDir.Exists());
            ioServiceMock.Verify(io => io.WriteLine("Encoding subtitles [English, Italian]..."), Times.Once);
        }

        [Fact]
        public async Task EncodeSubtitlesFromSourceVariantAsync_ReturnsNothingWithoutTracks()
        {
            // Setup.
            var sourceVariant = BuildSourceEncoding((720, 1280)).BestVariant;

            // Action.
            var result = await encodingService.EncodeSubtitlesFromSourceVariantAsync(
                sourceVariant,
                [],
                encodedDirectory);

            // Assert.
            Assert.Empty(result);
            Assert.False(encodedDirectory.SubtitlesDir.Exists());
            ffMpegServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task EncodeSubtitlesFromSourceVariantAsync_ThrowsWithNullTracks()
        {
            // Setup.
            var sourceVariant = BuildSourceEncoding((720, 1280)).BestVariant;

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => encodingService.EncodeSubtitlesFromSourceVariantAsync(sourceVariant, null!, encodedDirectory));
        }

        [Theory]
        [InlineData(1920, 1080, new[] { 270, 540, 720 })]
        [InlineData(2000, 500, new[] { 120, 240, 320 })]
        [InlineData(300, 400, new[] { 640, 1280, 1706 })]
        public async Task EncodeThumbnailsAsync_EncodesAJpegForEveryResponsiveWidth(
            int sourceWidth,
            int sourceHeight,
            int[] expectedHeights)
        {
            // Setup.
            var sourceThumbnail = await TestData.CreateThumbnailFileAsync(
                uFileProvider,
                tempDirectory.GetPath("source.png"),
                sourceWidth,
                sourceHeight,
                SkiaSharp.SKEncodedImageFormat.Png);

            // Action.
            var result = await encodingService.EncodeThumbnailsAsync(sourceThumbnail, encodedDirectory);

            // Assert.
            Assert.Equal([480, 960, 1280], result.Select(t => t.Width));
            Assert.Equal(expectedHeights, result.Select(t => t.Height));
            Assert.All(result, t => Assert.Equal(ImageType.Jpeg, t.ImageType));
            Assert.Equal(
                expectedHeights.Select(h => Path.Combine(encodedDirectory.ThumbnailDir.DirPath, $"{h}.jpg")),
                result.Select(t => t.UUri.OriginalUri));
            Assert.All(result, t => Assert.True(File.Exists(t.UUri.OriginalUri)));
        }

        [Fact]
        public async Task EncodeThumbnailsAsync_ThrowsWhenTheOutputAlreadyExists()
        {
            // Setup.
            var sourceThumbnail = await TestData.CreateThumbnailFileAsync(
                uFileProvider,
                tempDirectory.GetPath("source.jpg"));
            await encodingService.EncodeThumbnailsAsync(sourceThumbnail, encodedDirectory);

            // Assert.
            await Assert.ThrowsAsync<IOException>(
                () => encodingService.EncodeThumbnailsAsync(sourceThumbnail, encodedDirectory));
        }

        [Fact]
        public async Task EncodeThumbnailsAsync_ThrowsWithANullSource()
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => encodingService.EncodeThumbnailsAsync(null!, encodedDirectory));
        }

        [Fact]
        public async Task EncodeVideoAsync_EncodesTheBestVariantOfTheSourceEncoding()
        {
            // Setup.
            var sourceEncoding = BuildSourceEncoding((360, 640), (1080, 1920), (720, 1280));
            var encodedVideo = BuildEncodedVideo();
            ffMpegServiceMock
                .Setup(f => f.EncodeVideoAsync(
                    It.Is<VideoVariantBase>(v => v.Height == 1080),
                    It.IsAny<int[]>(),
                    VideoType.Hls,
                    encodedDirectory.VideoDir.DirPath))
                .ReturnsAsync(encodedVideo);

            // Action.
            var result = await encodingService.EncodeVideoAsync(sourceEncoding, encodedDirectory);

            // Assert.
            Assert.Same(encodedVideo, result);
        }

        [Theory]
        [InlineData(VideoType.Hls)]
        [InlineData(VideoType.Mp4)]
        public async Task EncodeVideoAsync_EncodesToTheRequiredTypeIntoTheVideoDirectory(VideoType outputEncoding)
        {
            // Setup.
            var sourceVariant = BuildSourceEncoding((1080, 1920)).BestVariant;
            var encodedVideo = BuildEncodedVideo();
            int[]? requiredHeights = null;
            ffMpegServiceMock
                .Setup(f => f.EncodeVideoAsync(
                    sourceVariant,
                    It.IsAny<int[]>(),
                    outputEncoding,
                    encodedDirectory.VideoDir.DirPath))
                .Callback((VideoVariantBase _, int[] heights, VideoType _, string _) => requiredHeights = heights)
                .ReturnsAsync(encodedVideo);

            // Action.
            var result = await encodingService.EncodeVideoAsync(sourceVariant, encodedDirectory, outputEncoding);

            // Assert.
            Assert.Same(encodedVideo, result);
            Assert.Equal([4320, 2160, 1440, 1080, 720, 480, 360], requiredHeights!);
            Assert.True(encodedDirectory.VideoDir.Exists());
            foreach (var variant in encodedVideo.Variants)
                ioServiceMock.Verify(
                    io => io.WriteLine(
                        $"Encoded video variant {variant.Width}x{variant.Height}, size: {variant.TotalByteSize} byte"),
                    Times.Once);
        }

        [Fact]
        public async Task EncodeVideoAsync_ThrowsWithANullSourceVariant()
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => encodingService.EncodeVideoAsync((VideoVariantBase)null!, encodedDirectory));
        }

        // Helpers.
        private Mp4VideoEncoding BuildEncodedVideo() =>
            TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("encoded-result"),
                [(360, 640), (720, 1280)]);

        private Mp4VideoEncoding BuildSourceEncoding(params (int Height, int Width)[] resolutions) =>
            TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("source"),
                resolutions);
    }
}
