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
using Moq;
using System;
using System.Linq;
using System.Threading;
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
                ioServiceMock.Object);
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
                    encodedDirectory.SubtitlesDir,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(encodedSubtitles);

            // Action.
            var result = await encodingService.EncodeSubtitlesFromSourceVariantAsync(
                sourceVariant,
                subtitleTracks,
                encodedDirectory,
                TestContext.Current.CancellationToken);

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
                encodedDirectory,
                TestContext.Current.CancellationToken);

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
                () => encodingService.EncodeSubtitlesFromSourceVariantAsync(
                    sourceVariant,
                    null!,
                    encodedDirectory,
                    TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task EncodeThumbnailsAsync_ThrowsWithANullSource()
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => encodingService.EncodeThumbnailsAsync(
                    null!,
                    encodedDirectory,
                    TestContext.Current.CancellationToken));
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
                    encodedDirectory.VideoDir,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(encodedVideo);

            // Action.
            var result = await encodingService.EncodeVideoAsync(
                sourceEncoding,
                encodedDirectory,
                TestContext.Current.CancellationToken);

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
                    encodedDirectory.VideoDir,
                    It.IsAny<CancellationToken>()))
                .Callback((VideoVariantBase _, int[] heights, VideoType _, EncodedVideoDirectory _, CancellationToken _) =>
                    requiredHeights = heights)
                .ReturnsAsync(encodedVideo);

            // Action.
            var result = await encodingService.EncodeVideoAsync(
                sourceVariant,
                encodedDirectory,
                TestContext.Current.CancellationToken,
                outputEncoding);

            // Assert.
            Assert.Same(encodedVideo, result);
            Assert.Equal([4320, 2160, 1440, 1080, 720, 480, 360], requiredHeights!);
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
                () => encodingService.EncodeVideoAsync(
                    (VideoVariantBase)null!,
                    encodedDirectory,
                    TestContext.Current.CancellationToken));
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
