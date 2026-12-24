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

using Blurhash;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.SwarmSdk;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    public sealed class FFmpegServiceTest : IClassFixture<FFmpegSamplesFixture>, IDisposable
    {
        // Consts.
        /// <summary>The start of the output of -version of FFmpeg 8.0.1, as Ubuntu 26.04 installs it</summary>
        private const string FFmpeg8VersionOutput =
            """
            ffmpeg version 8.0.1-3ubuntu2 Copyright (c) 2000-2025 the FFmpeg developers
            libavutil      60.  8.100 / 60.  8.100
            libavcodec     62. 11.100 / 62. 11.100
            libavformat    62.  3.100 / 62.  3.100
            """;

        /// <summary>The start of the output of -version of FFmpeg 9.1</summary>
        private const string FFmpeg9VersionOutput =
            """
            ffmpeg version n9.1 Copyright (c) 2000-2026 the FFmpeg developers
            libavutil      61.  4.100 / 61.  4.100
            libavcodec     63. 12.100 / 63. 12.100
            libavformat    63. 16.100 / 63. 16.100
            """;

        /// <summary>The start of the output of -version of a build of FFmpeg 9 from git, with no release number</summary>
        private const string FFmpegGitBuildVersionOutput =
            """
            ffmpeg version N-122891-g5f0c1f3a7b Copyright (c) 2000-2026 the FFmpeg developers
            libavutil      61.  5.100 / 61.  5.100
            libavcodec     63. 14.100 / 63. 14.100
            libavformat    63. 18.100 / 63. 18.100
            """;

        // Fields.
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly FFmpegSamplesFixture samples;
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = FakeWebServer.BuildUFileProvider();

        // Constructor and dispose.
        public FFmpegServiceTest(FFmpegSamplesFixture samples)
        {
            this.samples = samples;
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Theory]
        [InlineData(nameof(FFmpegService.EncodeSubtitlesFromSourceVariantAsync))]
        [InlineData(nameof(FFmpegService.EncodeVideoAsync))]
        [InlineData(nameof(FFmpegService.ExtractThumbnailAsync))]
        [UnsupportedOSPlatform("windows")]
        public async Task Commands_AreKilledWhenTheRunIsCanceled(string commandName)
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that tells its process, and goes on for a while
            var processIdPath = tempDirectory.GetPath("process-id");
            var ffMpegService = BuildFFmpegServiceOverScript("", $"echo $$ > '{processIdPath}'\nexec sleep 10");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);
            using var cancellation = new CancellationTokenSource();

            // Action.
            Task command = commandName switch
            {
                nameof(FFmpegService.EncodeSubtitlesFromSourceVariantAsync) =>
                    ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                        inputVariant,
                        [new ClosedCaptionTrackInfo("https://example.com/en", new Language("en", "English"), false)],
                        new EncodedSubtitlesDirectory(tempDirectory.DirPath),
                        cancellation.Token),
                nameof(FFmpegService.EncodeVideoAsync) =>
                    ffMpegService.EncodeVideoAsync(
                        inputVariant,
                        [360],
                        VideoType.Mp4,
                        new EncodedVideoDirectory(tempDirectory.DirPath),
                        cancellation.Token),
                _ => ffMpegService.ExtractThumbnailAsync(
                    inputVariant,
                    new SourceDirectory(tempDirectory.DirPath),
                    cancellation.Token)
            };
            var processId = 0;
            while (processId == 0 && !command.IsCompleted)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
                if (File.Exists(processIdPath))
                    _ = int.TryParse(
                        await File.ReadAllTextAsync(processIdPath, TestContext.Current.CancellationToken),
                        out processId);
            }
            await cancellation.CancelAsync();

            // Assert.
            //the command ends as canceled, long before FFmpeg would
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => command.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            //and the process of FFmpeg has ended with it
            Assert.NotEqual(0, processId);
            Assert.False(Process.TryGetProcessById(processId, out _));
        }

        [Theory]
        [InlineData(nameof(FFmpegService.EncodeSubtitlesFromSourceVariantAsync))]
        [InlineData(nameof(FFmpegService.EncodeVideoAsync))]
        [InlineData(nameof(FFmpegService.ExtractThumbnailAsync))]
        [UnsupportedOSPlatform("windows")]
        public async Task Commands_EndWithoutWaitingForTheirInput(string commandName)
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that asks on its input, as the real one does on an output that exists, and fails without an
            //answer
            var ffMpegService = BuildFFmpegServiceOverScript("", "read answer || exit 1\nexit 0");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            cancellation.CancelAfter(TimeSpan.FromSeconds(5));

            // Action.
            Task command = commandName switch
            {
                nameof(FFmpegService.EncodeSubtitlesFromSourceVariantAsync) =>
                    ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                        inputVariant,
                        [new ClosedCaptionTrackInfo("https://example.com/en", new Language("en", "English"), false)],
                        new EncodedSubtitlesDirectory(tempDirectory.DirPath),
                        cancellation.Token),
                nameof(FFmpegService.EncodeVideoAsync) =>
                    ffMpegService.EncodeVideoAsync(
                        inputVariant,
                        [360],
                        VideoType.Mp4,
                        new EncodedVideoDirectory(tempDirectory.DirPath),
                        cancellation.Token),
                _ => ffMpegService.ExtractThumbnailAsync(
                    inputVariant,
                    new SourceDirectory(tempDirectory.DirPath),
                    cancellation.Token)
            };

            // Assert.
            //the command fails at once, long before the cancellation would kill it
            await Assert.ThrowsAsync<InvalidOperationException>(() => command);
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAVideoLongerThanADay()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await DecodeAsync(ffMpegService, samples.LongVideoPath);

            // Assert.
            Assert.Equal(TimeSpan.FromHours(100), result.Duration);
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAnHlsMasterPlaylist()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var encodedVideo = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 360]);
            var masterPlaylistPath = ((HlsVideoEncoding)encodedVideo).MasterFile.UUri.OriginalUri;

            // Action.
            var result = await DecodeAsync(ffMpegService, masterPlaylistPath);

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.NotNull(encoding.MasterFile);
            Assert.Equal("master.m3u8", encoding.MasterFile.FileName);
            Assert.Equal([(720, 1280), (360, 640), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.All(
                encoding.Variants,
                v => Assert.NotEmpty(Assert.IsType<HlsVideoVariant>(v).MediaFiles));
            var audioRendition = Assert.Single(encoding.Renditions);
            //relative, as in a manifest: the path of a stream has the separator of the master playlist, also on Windows
            Assert.Equal(
                Path.Combine("audio", "playlist.m3u8"),
                Path.GetRelativePath(
                    Path.GetDirectoryName(masterPlaylistPath)!,
                    audioRendition.PlaylistFile.UUri.OriginalUri));
            Assert.NotEmpty(audioRendition.MediaFiles);
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAnHlsStreamPlaylist()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var encodedVideo = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [360]);
            var streamPlaylistPath = encodedVideo.Variants.First().EntryFile.UUri.OriginalUri;

            // Action.
            var result = await DecodeAsync(ffMpegService, streamPlaylistPath);

            // Assert.
            //without a master playlist it is a file that FFmpeg reads, as any other
            var encoding = Assert.IsType<UndefinedVideoEncoding>(result);
            Assert.Equal(Path.GetDirectoryName(streamPlaylistPath), encoding.EncodingDirectoryPath?.TrimEnd('/'));
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            var variant = Assert.IsType<SingleFileVideoVariant>(Assert.Single(encoding.Variants));
            Assert.Equal((360, 640), (variant.Height, variant.Width));
            Assert.Equal("playlist.m3u8", variant.EntryFile.FileName);
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAnMp4File()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await DecodeAsync(ffMpegService, samples.VideoPath);

            // Assert.
            var encoding = Assert.IsType<Mp4VideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal(Path.GetDirectoryName(samples.VideoPath), encoding.EncodingDirectoryPath?.TrimEnd('/'));

            var variant = Assert.IsType<SingleFileVideoVariant>(Assert.Single(encoding.Variants));
            Assert.Equal(new FileInfo(samples.VideoPath).Length, variant.EntryFile.ByteSize);
            Assert.Equal("video.mp4", variant.EntryFile.FileName);
            Assert.Null(variant.EntryFile.SwarmReference);
            Assert.Equal((720, 1280), (variant.Height, variant.Width));
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAnOnlineHlsMasterPlaylist()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            using var mainServer = new FakeWebServer();
            using var otherServer = new FakeWebServer();
            var masterPlaylistUrl = await PublishOnlineHlsVideoAsync(ffMpegService, mainServer, otherServer);

            // Action.
            var result = await ffMpegService.DecodeVideoEncodingFromUUriAsync(
                new BasicUUri(masterPlaylistUrl, UUriKind.OnlineAbsolute),
                TestContext.Current.CancellationToken);

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal([(720, 1280), (360, 640), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));

            //the uris of a playlist are resolved against its url: a relative one from the directory of the
            //playlist, keeping its query, and an absolute one as it is
            Assert.Equal(
                [
                    $"{mainServer.BaseUrl}video/720p/playlist.m3u8",
                    $"{otherServer.BaseUrl}360p/playlist.m3u8",
                    $"{mainServer.BaseUrl}video/avc1-360p/playlist.m3u8"
                ],
                encoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri));
            var mainInitName = Path.GetFileName(
                Directory.GetFiles(Path.Combine(mainServer.DirPath, "video", "720p"), "init*.mp4").Single());
            var otherInitName = Path.GetFileName(
                Directory.GetFiles(Path.Combine(otherServer.DirPath, "360p"), "init*.mp4").Single());
            Assert.Equal(
                [
                    $"{mainServer.BaseUrl}video/720p/{mainInitName}",
                    $"{mainServer.BaseUrl}video/720p/0.m4s?token=abc",
                    $"{otherServer.BaseUrl}360p/{otherInitName}",
                    $"{otherServer.BaseUrl}360p/0.m4s"
                ],
                encoding.Variants
                    .Take(2)
                    .Cast<HlsVideoVariant>()
                    .SelectMany(v => v.MediaFiles)
                    .Select(s => s.UUri.OriginalUri));
            Assert.Equal(
                $"{mainServer.BaseUrl}video/audio/playlist.m3u8",
                Assert.Single(encoding.Renditions).PlaylistFile.UUri.OriginalUri);
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAnotherContainerAsAnUndefinedEncoding()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await DecodeAsync(ffMpegService, samples.VideoWithSubtitlesPath);

            // Assert.
            var encoding = Assert.IsType<UndefinedVideoEncoding>(result);
            var variant = Assert.IsType<SingleFileVideoVariant>(Assert.Single(encoding.Variants));
            Assert.Equal((360, 640), (variant.Height, variant.Width));
        }

        [Fact]
        public async Task DecodeVideoEncodingFromUUriAsync_ThrowsWithANullUri()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => ffMpegService.DecodeVideoEncodingFromUUriAsync(null!, TestContext.Current.CancellationToken));
        }

        [FFmpegFact]
        public async Task EncodeSubtitlesFromSourceVariantAsync_ExtractsEveryTrackAsWebVtt()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputVariant = (await DecodeAsync(ffMpegService, samples.VideoWithSubtitlesPath)).BestVariant;
            var outputDirectory = new EncodedSubtitlesDirectory(tempDirectory.DirPath);

            // Action.
            var result = await ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                inputVariant,
                [
                    new ClosedCaptionTrackInfo("https://example.com/en", new Language("en", "English"), false),
                    new ClosedCaptionTrackInfo("https://example.com/it", new Language("it", "Italian"), false)
                ],
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(["0.vtt", "1.vtt"], result.Select(s => s.FileName));
            Assert.Equal(["English", "Italian"], result.Select(s => s.Label));
            Assert.Equal(["en", "it"], result.Select(s => s.LanguageCode));
            Assert.Contains("Hello world", await File.ReadAllTextAsync(Path.Combine(outputDirectory.DirPath, "0.vtt")));
            Assert.Contains("Ciao mondo", await File.ReadAllTextAsync(Path.Combine(outputDirectory.DirPath, "1.vtt")));
            Assert.StartsWith(
                "WEBVTT",
                await File.ReadAllTextAsync(Path.Combine(outputDirectory.DirPath, "0.vtt")),
                StringComparison.Ordinal);
        }

        [FFmpegFact]
        public async Task EncodeSubtitlesFromSourceVariantAsync_ThrowsWhenATrackIsMissingFromTheSource()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputVariant = (await DecodeAsync(ffMpegService, samples.VideoPath)).BestVariant;

            // Assert.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                    inputVariant,
                    [new ClosedCaptionTrackInfo("https://example.com/en", new Language("en", "English"), false)],
                    new EncodedSubtitlesDirectory(tempDirectory.DirPath),
                    TestContext.Current.CancellationToken));
        }

        [FFmpegTheory]
        [InlineData("landscape.png", 1920, 1080, new[] { 270, 540, 720 })]
        [InlineData("panorama.jpg", 2000, 500, new[] { 120, 240, 320 })]
        [InlineData("portrait.png", 300, 400, new[] { 640, 1280, 1706 })]
        public async Task EncodeThumbnailsAsync_EncodesAJpegForEveryWidth(
            string sourceFileName,
            int sourceWidth,
            int sourceHeight,
            int[] expectedHeights)
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var sourcePath = FFmpegSamplesFixture.CreateImage(
                tempDirectory.GetPath(sourceFileName),
                sourceWidth,
                sourceHeight);
            var outputDirectory = new EncodedThumbnailDirectory(tempDirectory.DirPath);

            // Action.
            var result = await ffMpegService.EncodeThumbnailsAsync(
                new BasicUUri(sourcePath, UUriKind.LocalAbsolute),
                [480, 960, 1280],
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal([480, 960, 1280], result.Select(t => t.Width));
            Assert.Equal(expectedHeights, result.Select(t => t.Height));
            Assert.All(result, t => Assert.Equal(ImageType.Jpeg, t.ImageType));
            Assert.Equal(
                expectedHeights.Select(h => Path.Combine(outputDirectory.DirPath, $"{h}.jpg")),
                result.Select(t => t.UUri.OriginalUri));

            //each file is a jpeg of the sizes of its thumbnail
            foreach (var thumbnail in result)
            {
                var image = (await ffMpegService.GetVideoInfoAsync(
                    thumbnail.UUri.OriginalUri,
                    TestContext.Current.CancellationToken)).Streams.Single();
                Assert.Equal((thumbnail.Width, thumbnail.Height), (image.Width, image.Height));
                Assert.Equal(
                    [0xFF, 0xD8, 0xFF],
                    (await File.ReadAllBytesAsync(thumbnail.UUri.OriginalUri, TestContext.Current.CancellationToken))[..3]);
            }
        }

        [FFmpegFact]
        public async Task EncodeThumbnailsAsync_GivesEveryThumbnailTheBlurhashOfTheImage()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var sourcePath = FFmpegSamplesFixture.CreateImage(
                tempDirectory.GetPath("orange.png"),
                320,
                180,
                "orange",
                "orange");

            // Action.
            var result = await ffMpegService.EncodeThumbnailsAsync(
                new BasicUUri(sourcePath, UUriKind.LocalAbsolute),
                [480, 960, 1280],
                new EncodedThumbnailDirectory(tempDirectory.DirPath),
                TestContext.Current.CancellationToken);

            // Assert.
            //the image has the single color FFmpeg draws as orange, (254, 164, 0): its blurhash decodes to it on average
            var blurhash = Assert.Single(result.Select(t => t.Blurhash).Distinct());
            var decodedPixels = new Pixel[32, 18];
            Core.Decode(blurhash, decodedPixels);
            var decoded = decodedPixels.Cast<Pixel>().ToArray();
            Assert.InRange(MathUtils.LinearTosRgb(decoded.Average(p => p.Red)), 251, 255);
            Assert.InRange(MathUtils.LinearTosRgb(decoded.Average(p => p.Green)), 161, 167);
            Assert.InRange(MathUtils.LinearTosRgb(decoded.Average(p => p.Blue)), 0, 3);
        }

        [FFmpegFact]
        public async Task EncodeThumbnailsAsync_ThrowsWhenAThumbnailAlreadyExists()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var sourceUri = new BasicUUri(
                FFmpegSamplesFixture.CreateImage(tempDirectory.GetPath("source.png"), 64, 36),
                UUriKind.LocalAbsolute);
            var outputDirectory = new EncodedThumbnailDirectory(tempDirectory.DirPath);
            await ffMpegService.EncodeThumbnailsAsync(
                sourceUri,
                [480],
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            await Assert.ThrowsAsync<IOException>(
                () => ffMpegService.EncodeThumbnailsAsync(
                    sourceUri,
                    [480],
                    outputDirectory,
                    TestContext.Current.CancellationToken));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAVideoWithoutAudioToHls()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VideoWithoutAudioPath, VideoType.Hls, [360, 240]);

            // Assert.
            //the H.264 fallback has the highest resolution up to 480p, and there is no audio rendition
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal([(360, 640), (240, 428), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Empty(encoding.Renditions);
            var masterPlaylist = await File.ReadAllTextAsync(
                encoding.MasterFile!.UUri.OriginalUri,
                TestContext.Current.CancellationToken);
            Assert.DoesNotContain("#EXT-X-MEDIA", masterPlaylist, StringComparison.Ordinal);
            Assert.DoesNotContain("mp4a", masterPlaylist, StringComparison.Ordinal);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAVideoAtMoreFramesPerSecondThanSvtAv1Takes()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.HighFrameRateVideoPath, VideoType.Hls, [360]);

            // Assert.
            //SVT-AV1 takes up to 240 frames per second, which the variants are limited to
            Assert.Equal([(240, 320), (240, 320)], result.Variants.Select(v => (v.Height, v.Width)));
            Assert.All(
                await Task.WhenAll(result.Variants.Select(v => RunFFprobeAsync(
                    "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=avg_frame_rate", "-of", "csv=p=0",
                    v.EntryFile.UUri.OriginalUri))),
                frameRate => Assert.Equal("240/1", frameRate.Trim()));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAVideoLongerThanADay()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.LongVideoPath, VideoType.Hls, [360]);

            // Assert.
            //FFmpeg writes the hours of the duration without a limit, with three digits from 100 hours on
            Assert.Equal(TimeSpan.FromHours(100), result.Duration);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAVideoLowerThanEveryOutputHeight()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(
                ffMpegService,
                samples.LowResolutionVideoPath,
                VideoType.Hls,
                [1080, 720, 480, 360]);

            // Assert.
            //the source is not upscaled: its own resolution is the only one left, of the AV1 variant and of the
            //H.264 fallback
            Assert.Equal([(240, 320), (240, 320)], result.Variants.Select(v => (v.Height, v.Width)));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAVideoLowerThanEveryOutputHeightAtAnEvenHeight()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(
                ffMpegService,
                samples.OddHeightVideoPath,
                VideoType.Hls,
                [1080, 720, 480, 360]);

            // Assert.
            //H.264 takes no odd height with the chroma subsampling of the source: its own one is made even
            Assert.Equal([(238, 320), (238, 320)], result.Variants.Select(v => (v.Height, v.Width)));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAnAudioFileWithACoverPicture()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.AudioWithCoverPath, VideoType.Hls, [360]);

            // Assert.
            //the cover, a video stream of one frame, is encoded at its own height as a still video as long as the
            //audio, which is in its rendition
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal([(240, 320), (240, 320)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Single(encoding.Renditions);
            foreach (var variant in encoding.Variants)
            {
                var playlist = await File.ReadAllTextAsync(
                    variant.EntryFile.UUri.OriginalUri,
                    TestContext.Current.CancellationToken);
                Assert.InRange(
                    Regex.Matches(playlist, @"#EXTINF:(?<duration>[\d.]+),")
                        .Sum(m => double.Parse(m.Groups["duration"].Value, CultureInfo.InvariantCulture)),
                    1.9,
                    2.2);
            }
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAgainAnHlsVariantWithAnOnlineAudioRendition()
        {
            // Setup.
            //a local stream, which plays with an audio rendition read from its url: it can change with no sign of it
            var ffMpegService = BuildFFmpegService();
            using var server = new FakeWebServer();
            var localVariant = Assert.IsType<HlsVideoVariant>((await EncodeAsync(
                ffMpegService,
                samples.VideoPath,
                VideoType.Hls,
                [360],
                new EncodedVideoDirectory(server.DirPath))).BestVariant);
            var onlineVariant = Assert.IsType<HlsVideoVariant>((await ffMpegService.DecodeVideoEncodingFromUUriAsync(
                new BasicUUri($"{server.BaseUrl}video/master.m3u8", UUriKind.OnlineAbsolute),
                TestContext.Current.CancellationToken)).BestVariant);
            var inputVariant = new HlsVideoVariant(
                localVariant.EntryFile,
                localVariant.MediaFiles.ToArray(),
                localVariant.Height,
                localVariant.Width,
                localVariant.Codecs,
                onlineVariant.AudioRendition);
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("reused"));
            await ffMpegService.EncodeVideoAsync(
                inputVariant,
                [360],
                VideoType.Hls,
                outputDirectory,
                TestContext.Current.CancellationToken);
            var previousFilePath = Path.Combine(outputDirectory.DirPath, "previous");
            await File.WriteAllTextAsync(previousFilePath, "content", TestContext.Current.CancellationToken);

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(
                inputVariant,
                [360],
                VideoType.Hls,
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //what the output directory held is deleted, and the stream is encoded with its audio
            Assert.False(File.Exists(previousFilePath));
            Assert.Single(Assert.IsType<HlsVideoEncoding>(result).Renditions);
        }

        [FFmpegTheory]
        [InlineData("output heights")]
        [InlineData("input written")]
        [InlineData("input size")]
        [InlineData("encoding not completed")]
        [InlineData("online input")]
        [InlineData("audio rendition written")]
        public async Task EncodeVideoAsync_EncodesAgainWithoutTheSameEncodingCompletedInTheOutputDirectory(
            string difference)
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            using var mainServer = new FakeWebServer();
            using var otherServer = new FakeWebServer();
            var sourceFilePath = tempDirectory.GetPath("source.mp4");
            File.Copy(samples.VideoPath, sourceFilePath);
            var inputVariant = (difference switch
            {
                "online input" => await ffMpegService.DecodeVideoEncodingFromUUriAsync(
                    new BasicUUri(
                        await PublishOnlineHlsVideoAsync(ffMpegService, mainServer, otherServer),
                        UUriKind.OnlineAbsolute),
                    TestContext.Current.CancellationToken),

                //a local HLS video, whose stream plays with an audio rendition: another file
                "audio rendition written" => await DecodeAsync(
                    ffMpegService,
                    Assert.IsType<HlsVideoEncoding>(await EncodeAsync(
                        ffMpegService,
                        sourceFilePath,
                        VideoType.Hls,
                        [360],
                        new EncodedVideoDirectory(tempDirectory.GetPath("hls-source")))).MasterFile.UUri.OriginalUri),
                _ => await DecodeAsync(ffMpegService, sourceFilePath)
            }).BestVariant;
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("reused"));
            await ffMpegService.EncodeVideoAsync(
                inputVariant,
                [360],
                VideoType.Hls,
                outputDirectory,
                TestContext.Current.CancellationToken);
            var previousFilePath = Path.Combine(outputDirectory.DirPath, "previous");
            await File.WriteAllTextAsync(previousFilePath, "content", TestContext.Current.CancellationToken);

            int[] outputHeights = [360];
            var sourceLastWriteTime = File.GetLastWriteTimeUtc(sourceFilePath);
            switch (difference)
            {
                case "output heights":
                    outputHeights = [240];
                    break;
                case "input written":
                    File.SetLastWriteTimeUtc(sourceFilePath, sourceLastWriteTime.AddSeconds(1));
                    break;
                case "input size":
                    await File.AppendAllTextAsync(sourceFilePath, "more", TestContext.Current.CancellationToken);
                    File.SetLastWriteTimeUtc(sourceFilePath, sourceLastWriteTime);
                    break;
                case "encoding not completed":
                    File.Delete(Path.Combine(outputDirectory.DirPath, FFmpegService.EncodingCompletionFileName));
                    break;
                case "audio rendition written":
                    var audioPlaylistPath = Assert.IsType<HlsVideoVariant>(inputVariant)
                        .AudioRendition!.PlaylistFile.UUri.OriginalUri;
                    File.SetLastWriteTimeUtc(audioPlaylistPath, File.GetLastWriteTimeUtc(audioPlaylistPath).AddSeconds(1));
                    break;
            }

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(
                inputVariant,
                outputHeights,
                VideoType.Hls,
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //what the output directory held is deleted, and the encoding is the one asked, with the H.264 fallback at
            //the same height
            Assert.False(File.Exists(previousFilePath));
            Assert.Equal(outputHeights, result.Variants.Select(v => v.Height).Distinct());
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string>(s => s.EndsWith("already encoded by a run before", StringComparison.Ordinal))),
                Times.Never);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAnHlsVariantWithItsAudioInside()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.HlsVideoWithAudioInsidePath, VideoType.Hls, [360]);

            // Assert.
            //the best stream, with the audio it carries as its rendition
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal([(360, 640), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.InRange(
                await ReadFormatTimeAsync("duration", Assert.Single(encoding.Renditions).PlaylistFile.UUri.OriginalUri),
                1.9,
                2.2);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAnHlsVariantWithTheAudioRenditionOfItsGroup()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.HlsVideoWithTwoAudioGroupsPath, VideoType.Hls, [360]);

            // Assert.
            //the best stream is not the first of the master playlist, and plays with the audio of the second group,
            //the stereo one: a file of its own, which lasts as the video
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal([(360, 640), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            var audioPlaylistPath = Assert.Single(encoding.Renditions).PlaylistFile.UUri.OriginalUri;
            Assert.Equal(
                "2",
                await RunFFprobeAsync(
                    "-v", "error", "-show_entries", "stream=channels", "-of", "csv=p=0",
                    audioPlaylistPath));
            Assert.InRange(await ReadFormatTimeAsync("duration", audioPlaylistPath), 1.9, 2.2);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAnOnlineHlsVariant()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            using var mainServer = new FakeWebServer();
            using var otherServer = new FakeWebServer();
            var onlineEncoding = await ffMpegService.DecodeVideoEncodingFromUUriAsync(
                new BasicUUri(
                    await PublishOnlineHlsVideoAsync(ffMpegService, mainServer, otherServer),
                    UUriKind.OnlineAbsolute),
                    TestContext.Current.CancellationToken);
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded-from-online"));

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(
                onlineEncoding.BestVariant,
                [720, 360],
                VideoType.Hls,
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //the variant is read from its url, and encoded into local files. Their paths are relative, as in a manifest:
            //the path of a stream has the separator of the master playlist, also on Windows
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal([(720, 1280), (360, 640), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Equal(
                [
                    Path.Combine("720p", "playlist.m3u8"),
                    Path.Combine("360p", "playlist.m3u8"),
                    Path.Combine("avc1-360p", "playlist.m3u8")
                ],
                encoding.Variants.Select(v => Path.GetRelativePath(outputDirectory.DirPath, v.EntryFile.UUri.OriginalUri)));

            //with the audio rendition it plays with, read from its url too, which lasts as the video
            Assert.InRange(
                await ReadFormatTimeAsync("duration", Assert.Single(encoding.Renditions).PlaylistFile.UUri.OriginalUri),
                1.9,
                2.2);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesEachHlsStreamAtTheBitrateAndThePresetOfItsEncoder()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded"));

            // Action.
            await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 360], outputDirectory);

            // Assert.
            //from the command that FFmpeg ran: the streams don't tell the preset, and a short one misses its bitrate
            var completion = JsonSerializer.Deserialize(
                await File.ReadAllTextAsync(
                    Path.Combine(outputDirectory.DirPath, FFmpegService.EncodingCompletionFileName),
                    TestContext.Current.CancellationToken),
                EncodingCompletionJsonSerializerContext.Default.EncodingCompletionDto)!;
            var av1Preset = FFmpegService.Av1Preset.ToString(CultureInfo.InvariantCulture);
            Assert.Equal(
                [
                    ("libsvtav1", av1Preset, ffMpegService.GetAv1BitrateArg(720, 1280)),
                    ("libsvtav1", av1Preset, ffMpegService.GetAv1BitrateArg(360, 640)),
                    ("libx264", "ultrafast", ffMpegService.GetH264BitrateArg(360, 640))
                ],
                Enumerable.Range(0, 3).Select(i => (
                    completion.Args[Array.IndexOf(completion.Args, $"-c:v:{i}") + 1],
                    completion.Args[Array.IndexOf(completion.Args, $"-preset:v:{i}") + 1],
                    completion.Args[Array.IndexOf(completion.Args, $"-b:v:{i}") + 1])));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesTheAudioOnceAsAnHlsRenditionOfEveryStream()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded"));

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 360], outputDirectory);

            // Assert.
            //one AAC rendition, in the directory the Dapp recognizes as audio only, with its initialization section. Its
            //path is relative, as in a manifest: it has the separator of the master playlist, also on Windows
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            var audioRendition = Assert.Single(encoding.Renditions);
            Assert.Equal(
                Path.Combine("audio", "playlist.m3u8"),
                Path.GetRelativePath(outputDirectory.DirPath, audioRendition.PlaylistFile.UUri.OriginalUri));
            Assert.Matches(@"^init_\d+\.mp4$", audioRendition.MediaFiles.First().FileName);
            Assert.NotEmpty(audioRendition.MediaFiles.Skip(1));
            Assert.Equal(
                "aac",
                await RunFFprobeAsync(
                    "-v", "error", "-show_entries", "stream=codec_name", "-of", "csv=p=0",
                    audioRendition.PlaylistFile.UUri.OriginalUri));

            //every stream refers to it, the H.264 fallback included, and carries no audio of its own
            var masterPlaylistLines = await File.ReadAllLinesAsync(
                encoding.MasterFile!.UUri.OriginalUri,
                TestContext.Current.CancellationToken);
            var renditionLine = Assert.Single(masterPlaylistLines, l => l.StartsWith("#EXT-X-MEDIA", StringComparison.Ordinal));
            Assert.Contains("TYPE=AUDIO", renditionLine, StringComparison.Ordinal);
            Assert.Contains("URI=\"audio/playlist.m3u8\"", renditionLine, StringComparison.Ordinal);
            var groupId = Regex.Match(renditionLine, "GROUP-ID=\"(?<id>[^\"]+)\"").Groups["id"].Value;
            var streamLines = masterPlaylistLines.Where(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal)).ToArray();
            Assert.Equal(3, streamLines.Length);
            Assert.All(streamLines, l => Assert.Contains($"AUDIO=\"{groupId}\"", l, StringComparison.Ordinal));
            foreach (var variant in encoding.Variants)
                Assert.Equal(
                    "",
                    await RunFFprobeAsync(
                        "-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "csv=p=0",
                        variant.EntryFile.UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToHlsAv1VariantsWithAnH264Fallback()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 360]);

            // Assert.
            //the players choose the streams by the codecs that the master playlist lists, with the one of the audio
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal(
                ["av1", "av1", "h264"],
                await Task.WhenAll(encoding.Variants.Select(v => RunFFprobeAsync(
                    "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name", "-of", "csv=p=0",
                    v.EntryFile.UUri.OriginalUri))));
            var masterPlaylistLines = await File.ReadAllLinesAsync(
                encoding.MasterFile!.UUri.OriginalUri,
                TestContext.Current.CancellationToken);
            Assert.Equal(
                [("720p", "av01", true), ("360p", "av01", true), ("avc1-360p", "avc1", true)],
                masterPlaylistLines
                    .Select((line, i) => (line, i))
                    .Where(l => l.line.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal))
                    .Select(l =>
                    {
                        var codecs = Regex.Match(l.line, "CODECS=\"(?<codecs>[^\"]+)\"").Groups["codecs"].Value.Split(',');
                        return (
                            Path.GetDirectoryName(masterPlaylistLines[l.i + 1])!,
                            codecs.Single(c => !c.StartsWith("mp4a", StringComparison.Ordinal)).Split('.')[0],
                            codecs.Any(c => c.StartsWith("mp4a", StringComparison.Ordinal)));
                    }));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToHlsTheH264FallbackAtTheLowestHeightWhenAllAreOver480p()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 540]);

            // Assert.
            Assert.Equal(
                ["720p", "540p", "avc1-540p"],
                result.Variants.Select(v => Path.GetFileName(Path.GetDirectoryName(v.EntryFile.UUri.OriginalUri))));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToHlsTheHeightsUpToTheSourceOne()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded"));

            // Action.
            var result = await EncodeAsync(
                ffMpegService,
                samples.VideoPath,
                VideoType.Hls,
                [1080, 720, 480, 360],
                outputDirectory);

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal(outputDirectory.DirPath, encoding.EncodingDirectoryPath);
            Assert.NotNull(encoding.MasterFile);
            Assert.Equal(Path.Combine(outputDirectory.DirPath, "master.m3u8"), encoding.MasterFile.UUri.OriginalUri);

            //the widths keep the aspect ratio of the source, rounded to a multiple of 4, and the H.264 fallback has
            //the highest resolution up to 480p: the Dapp reads the height of a stream at the end of the name of its
            //directory
            Assert.Equal(
                [(720, 1280), (480, 852), (360, 640), (480, 852)],
                encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Equal(
                ["720p", "480p", "360p", "avc1-480p"],
                encoding.Variants.Select(v => Path.GetFileName(Path.GetDirectoryName(v.EntryFile.UUri.OriginalUri))));
            foreach (var variant in encoding.Variants.Cast<HlsVideoVariant>())
            {
                Assert.Equal("playlist.m3u8", variant.EntryFile.FileName);

                //fragmented MP4: the initialization section, then the segments, beside the playlist
                Assert.Matches(@"^init_\d+\.mp4$", variant.MediaFiles.First().FileName);
                Assert.NotEmpty(variant.MediaFiles.Skip(1));
                Assert.All(variant.MediaFiles.Skip(1), f => Assert.EndsWith(".m4s", f.FileName, StringComparison.Ordinal));
                Assert.All(
                    variant.MediaFiles,
                    f => Assert.Equal(
                        Path.GetDirectoryName(variant.EntryFile.UUri.OriginalUri),
                        Path.GetDirectoryName(f.UUri.OriginalUri)));

                var videoInfo = await ffMpegService.GetVideoInfoAsync(
                    variant.EntryFile.UUri.OriginalUri,
                    TestContext.Current.CancellationToken);
                Assert.Equal((variant.Height, variant.Width), (videoInfo.Streams.Single().Height, videoInfo.Streams.Single().Width));
            }
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToMp4AnHlsVariantWithItsAudioRendition()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.HlsVideoWithTwoAudioGroupsPath, VideoType.Mp4, [360]);

            // Assert.
            //the file has the stereo audio that its stream plays with
            Assert.Equal(
                "2",
                await RunFFprobeAsync(
                    "-v", "error", "-select_streams", "a", "-show_entries", "stream=channels", "-of", "csv=p=0",
                    Assert.Single(result.Variants).EntryFile.UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToMp4TheHeightsUpToTheSourceOne()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded"));

            // Action.
            var result = await EncodeAsync(
                ffMpegService,
                samples.VideoPath,
                VideoType.Mp4,
                [1080, 720, 360],
                outputDirectory);

            // Assert.
            var encoding = Assert.IsType<Mp4VideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal(outputDirectory.DirPath, encoding.EncodingDirectoryPath);
            Assert.Equal([(720, 1280), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Equal(
                [Path.Combine(outputDirectory.DirPath, "720.mp4"), Path.Combine(outputDirectory.DirPath, "360.mp4")],
                encoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_KeepsTheAudioRenditionOfAnHlsVariantAtItsTime()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.HlsVideoWithLateAudioPath, VideoType.Hls, [360]);

            // Assert.
            //the audio starts 1 second after the video, as in the source, and the video is whole: FFmpeg starts each
            //of its inputs at zero, and a master playlist where the last of its streams starts
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            var audioStartTime = await ReadFormatTimeAsync(
                "start_time",
                Assert.Single(encoding.Renditions).PlaylistFile.UUri.OriginalUri);
            Assert.Equal(2, encoding.Variants.Count);
            foreach (var videoPlaylistPath in encoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri))
            {
                Assert.InRange(audioStartTime - await ReadFormatTimeAsync("start_time", videoPlaylistPath), 0.9, 1.1);
                Assert.InRange(await ReadFormatTimeAsync("duration", videoPlaylistPath), 1.9, 2.2);
            }
        }

        [Fact]
        [UnsupportedOSPlatform("windows")]
        public async Task EncodeVideoAsync_ReadsTheDurationWhenFFmpegEndsBeforeItsOutputIsRead()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that ends at once, leaving more lines than the service reads in the meantime
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded"));
            var ffMpegService = BuildFFmpegServiceOverScript(
                string.Concat(Enumerable.Repeat("line\n", 100_000)) + "Duration: 00:00:02.00\n",
                $": > '{Path.Combine(outputDirectory.DirPath, "360.mp4")}'");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(
                inputVariant,
                [360],
                VideoType.Mp4,
                outputDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //the duration is in the last line
            Assert.Equal(TimeSpan.FromSeconds(2), result.Duration);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_ReportsTheErrorOutputOfFFmpegWhenItFails()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var notAVideoFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("not-a-video.mp4"), "text");
            var inputVariant = new SingleFileVideoVariant(notAVideoFile, 720, 1280);

            // Assert.
            //repeated: an output read from two parts at once loses lines that change from run to run
            for (var i = 0; i < 10; i++)
            {
                var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath($"encoded-{i}"));
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => ffMpegService.EncodeVideoAsync(
                        inputVariant,
                        [360],
                        VideoType.Mp4,
                        outputDirectory,
                        TestContext.Current.CancellationToken));

                //FFmpeg names the input it can't read
                Assert.StartsWith("Command failed with exit code", exception.Message, StringComparison.Ordinal);
                Assert.Contains("not-a-video.mp4", exception.Message, StringComparison.Ordinal);
            }
        }

        [Fact]
        [UnsupportedOSPlatform("windows")]
        public async Task EncodeVideoAsync_ReportsTheLastLinesOfALongOutputOfFFmpegWhenItFails()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that fails after two lines more than the ones the service keeps
            var lines = Enumerable.Range(0, FFmpegService.MaxReportedOutputLines + 2)
                .Select(i => $"line {i}")
                .ToArray();
            var ffMpegService = BuildFFmpegServiceOverScript(string.Concat(lines.Select(l => l + "\n")), "exit 3");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);

            // Assert.
            //the message says how many lines it leaves out
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => ffMpegService.EncodeVideoAsync(
                    inputVariant,
                    [360],
                    VideoType.Mp4,
                    new EncodedVideoDirectory(tempDirectory.DirPath),
                    TestContext.Current.CancellationToken));
            Assert.Equal(
                "Command failed with exit code 3: " + string.Join(
                    Environment.NewLine,
                    ["[first lines omitted: 2]", .. lines.Skip(2)]),
                exception.Message);
        }

        [Fact]
        [UnsupportedOSPlatform("windows")]
        public async Task EncodeVideoAsync_ReportsTheOutputOfFFmpegWithoutItsProgressWhenItFails()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that fails after some progress, which it writes as lines ending with a carriage return
            var ffMpegService = BuildFFmpegServiceOverScript(
                "Input #0, from 'input.mp4':\n" +
                "  Duration: 00:00:02.00\n" +
                "frame=    1 fps=0.0\r" +
                "frame=    2 fps=0.0\n" +
                "Conversion failed!\n",
                "exit 3");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => ffMpegService.EncodeVideoAsync(
                    inputVariant,
                    [360],
                    VideoType.Mp4,
                    new EncodedVideoDirectory(tempDirectory.DirPath),
                    TestContext.Current.CancellationToken));
            Assert.Equal(
                "Command failed with exit code 3: " + string.Join(
                    Environment.NewLine,
                    "Input #0, from 'input.mp4':",
                    "  Duration: 00:00:02.00",
                    "Conversion failed!"),
                exception.Message);
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_ReusesTheSameEncodingCompletedInTheOutputDirectory()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var sourceFilePath = tempDirectory.GetPath("source.mp4");
            File.Copy(samples.VideoPath, sourceFilePath);
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("reused"));
            var encoding = await EncodeAsync(ffMpegService, sourceFilePath, VideoType.Hls, [720, 360], outputDirectory);
            var previousFilePath = Path.Combine(outputDirectory.DirPath, "previous");
            await File.WriteAllTextAsync(previousFilePath, "content", TestContext.Current.CancellationToken);

            // Action.
            var result = await EncodeAsync(ffMpegService, sourceFilePath, VideoType.Hls, [720, 360], outputDirectory);

            // Assert.
            //FFmpeg doesn't run: the output directory is as it was, and the encoding is the one it holds
            Assert.True(File.Exists(previousFilePath));
            ioServiceMock.Verify(io => io.WriteLine("Variants [720, 360] already encoded by a run before"), Times.Once);
            var hlsEncoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal(encoding.Duration, hlsEncoding.Duration);
            Assert.Equal(Path.Combine(outputDirectory.DirPath, "master.m3u8"), hlsEncoding.MasterFile?.UUri.OriginalUri);
            Assert.Equal(
                encoding.Variants.Select(v => (v.Height, v.Width, v.EntryFile.UUri.OriginalUri, v.TotalByteSize)),
                hlsEncoding.Variants.Select(v => (v.Height, v.Width, v.EntryFile.UUri.OriginalUri, v.TotalByteSize)));

            //with the audio rendition its variants share: without it the video would be published muted
            var audioRendition = Assert.Single(Assert.IsType<HlsVideoEncoding>(encoding).Renditions);
            var reusedAudioRendition = Assert.Single(hlsEncoding.Renditions);
            Assert.Equal(audioRendition.PlaylistFile.UUri.OriginalUri, reusedAudioRendition.PlaylistFile.UUri.OriginalUri);
            Assert.Equal(
                audioRendition.MediaFiles.Select(f => f.UUri.OriginalUri),
                reusedAudioRendition.MediaFiles.Select(f => f.UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_StartsEveryHlsSegmentWithAKeyFrameAtTheSameTimeInEveryStream()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.ThreeSegmentsVideoPath, VideoType.Hls, [360]);

            // Assert.
            //the key frames at the same times in the AV1 variant and in the H.264 fallback, and no other one: the
            //segments start at the same times, so that a player switches between the streams at their boundary
            var expectedKeyFrameTimes = Enumerable.Range(0, 14)
                .Where(t => t % FFmpegService.HlsKeyframeIntervalSeconds == 0)
                .Select(t => (double)t);
            var expectedSegmentDurations = Enumerable.Range(0, 3)
                .Select(i => Math.Min(FFmpegService.HlsSegmentDurationSeconds, 14 - i * FFmpegService.HlsSegmentDurationSeconds))
                .Select(d => d.ToString("F6", CultureInfo.InvariantCulture));
            Assert.Equal(2, result.Variants.Count);
            foreach (var variant in result.Variants)
            {
                var playlistPath = variant.EntryFile.UUri.OriginalUri;
                var playlist = await File.ReadAllTextAsync(playlistPath, TestContext.Current.CancellationToken);
                Assert.Equal(
                    expectedSegmentDurations,
                    Regex.Matches(playlist, @"#EXTINF:(?<duration>[\d.]+),").Select(m => m.Groups["duration"].Value));

                var packets = (await RunFFprobeAsync(
                        "-v", "error", "-select_streams", "v:0", "-show_entries", "packet=pts_time,flags", "-of", "csv=p=0",
                        playlistPath))
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(line => line.Split(','))
                    .Select(fields => (Time: double.Parse(fields[0], CultureInfo.InvariantCulture), Flags: fields[1]))
                    .ToArray();
                var startTime = packets.Min(p => p.Time);
                Assert.Equal(
                    expectedKeyFrameTimes,
                    packets.Where(p => p.Flags.Contains('K', StringComparison.Ordinal))
                        .Select(p => Math.Round(p.Time - startTime, 3)));
            }
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_StartsTheHlsSegmentsAtTheSameTimesOnAVariableFrameRate()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VariableFrameRateVideoPath, VideoType.Hls, [360]);

            // Assert.
            //the key frames are forced at their times: the GOP length, counted in frames on the average frame rate,
            //would put them elsewhere, as at 8 seconds
            var expectedSegmentDurations = Enumerable.Range(0, 3)
                .Select(i => Math.Min(FFmpegService.HlsSegmentDurationSeconds, 14 - i * FFmpegService.HlsSegmentDurationSeconds))
                .Select(d => d.ToString("F6", CultureInfo.InvariantCulture));
            Assert.Equal(2, result.Variants.Count);
            foreach (var variant in result.Variants)
            {
                var playlist = await File.ReadAllTextAsync(
                    variant.EntryFile.UUri.OriginalUri,
                    TestContext.Current.CancellationToken);
                Assert.Equal(
                    expectedSegmentDurations,
                    Regex.Matches(playlist, @"#EXTINF:(?<duration>[\d.]+),").Select(m => m.Groups["duration"].Value));
            }
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_ThrowsWhenFFmpegFails()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var notAVideoFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("not-a-video.mp4"), "text");
            var inputVariant = new SingleFileVideoVariant(notAVideoFile, 720, 1280);

            // Assert.
            //the message is checked by another test
            await Assert.ThrowsAnyAsync<InvalidOperationException>(
                () => ffMpegService.EncodeVideoAsync(
                    inputVariant,
                    [360],
                    VideoType.Mp4,
                    new EncodedVideoDirectory(tempDirectory.DirPath),
                    TestContext.Current.CancellationToken));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_ThrowsWhenTheStreamsOfAnHlsSourceCanNotBeProbed()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var notAVideoFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("not-a-video.mp4"), "text");
            var inputVariant = new SingleFileVideoVariant(notAVideoFile, 720, 1280);

            // Assert.
            //a source that FFprobe can't read is not taken for a video without audio
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => ffMpegService.EncodeVideoAsync(
                    inputVariant,
                    [360],
                    VideoType.Hls,
                    new EncodedVideoDirectory(tempDirectory.DirPath),
                    TestContext.Current.CancellationToken));
            Assert.StartsWith("ffprobe command failed with exit code", exception.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(VideoType.Dash, typeof(NotImplementedException))]
        [InlineData((VideoType)999, typeof(InvalidOperationException))]
        public async Task EncodeVideoAsync_ThrowsWithAnOutputTypeItCanNotEncode(VideoType outputType, Type expectedException)
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);

            // Assert.
            await Assert.ThrowsAsync(
                expectedException,
                () => ffMpegService.EncodeVideoAsync(
                    inputVariant,
                    [360],
                    outputType,
                    new EncodedVideoDirectory(tempDirectory.DirPath),
                    TestContext.Current.CancellationToken));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_WritesHlsStreamsThatAPlayerSeeksInWithoutDownloadingThemWhole()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("encoded"));

            // Action.
            await EncodeAsync(ffMpegService, samples.ThreeSegmentsVideoPath, VideoType.Hls, [360], outputDirectory);

            // Assert.
            //the initialization section of a stream holds its index alone, and each segment the index of its frames
            //before them: a player seeking a time reads the initialization section and the segment of that time
            string[] videoStreamNames = ["360p", $"{FFmpegService.HlsFallbackStreamNamePrefix}360p"];
            foreach (var streamName in videoStreamNames.Append(FFmpegService.HlsAudioRenditionName))
            {
                var streamDirectory = Path.Combine(outputDirectory.DirPath, streamName);
                Assert.Equal(
                    ["ftyp", "moov"],
                    ReadBoxTypes(Assert.Single(Directory.GetFiles(streamDirectory, "init_*.mp4"))));
                var segmentPaths = Directory.GetFiles(streamDirectory, "*.m4s");
                Assert.NotEmpty(segmentPaths);
                Assert.All(
                    segmentPaths,
                    path => Assert.Equal(["moof", "mdat"], ReadBoxTypes(path).Where(t => t is "moof" or "mdat" or "moov")));
            }

            //the playlists of the video streams declare that each segment decodes alone, from the key frame it
            //starts with
            foreach (var streamName in videoStreamNames)
                Assert.Contains(
                    "#EXT-X-INDEPENDENT-SEGMENTS",
                    await File.ReadAllLinesAsync(
                        Path.Combine(outputDirectory.DirPath, streamName, "playlist.m3u8"),
                        TestContext.Current.CancellationToken));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_WritesMp4FilesWithTheirIndexBeforeTheirFrames()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Mp4, [720, 360]);

            // Assert.
            //the index of the frames (moov) before them (mdat): a player seeks in a file it hasn't downloaded whole
            Assert.Equal(2, result.Variants.Count);
            Assert.All(
                result.Variants,
                v => Assert.Equal(
                    ["moov", "mdat"],
                    ReadBoxTypes(v.EntryFile.UUri.OriginalUri).Where(t => t is "moov" or "mdat")));
        }

        [FFmpegFact]
        public async Task ExtractThumbnailAsync_ExtractsAJpegOfTheSourceResolutionIntoTheSourceDirectory()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputVariant = (await DecodeAsync(ffMpegService, samples.VideoPath)).BestVariant;

            // Action.
            var result = await ffMpegService.ExtractThumbnailAsync(
                inputVariant,
                new SourceDirectory(tempDirectory.DirPath),
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(tempDirectory.GetPath("source", "input_1280x720.jpg"), result);

            var image = (await ffMpegService.GetVideoInfoAsync(
                result,
                TestContext.Current.CancellationToken)).Streams.Single();
            Assert.Equal((720, 1280), (image.Height, image.Width));
            Assert.Equal(
                [0xFF, 0xD8, 0xFF],
                (await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken))[..3]);
        }

        [Fact]
        public void GetHlsEncodingSettings_ChangeWithTheOptionsAndTheHeights()
        {
            // Setup.
            var settings = new[]
            {
                BuildFFmpegService(bitrateReduction: FFmpegBitrateReduction.Normal).GetHlsEncodingSettings([360, 720]),
                BuildFFmpegService(bitrateReduction: FFmpegBitrateReduction.High).GetHlsEncodingSettings([360, 720]),
                BuildFFmpegService(bitrateReduction: FFmpegBitrateReduction.Normal).GetHlsEncodingSettings([360, 1080]),
                BuildFFmpegService(
                    bitrateReduction: FFmpegBitrateReduction.Normal,
                    preset: FFmpegH264Preset.Slow).GetHlsEncodingSettings([360, 720])
            };

            // Assert.
            Assert.Equal(settings.Length, settings.Select(s => string.Join(' ', s)).Distinct().Count());

            //the same options give the same settings, whatever the video
            Assert.Equal(
                settings[0],
                BuildFFmpegService(bitrateReduction: FFmpegBitrateReduction.Normal).GetHlsEncodingSettings([360, 720]));
        }

        [Theory]
        [InlineData(720, 1280, nameof(FFmpegBitrateReduction.Normal), "450k")]
        [InlineData(1080, 1920, nameof(FFmpegBitrateReduction.None), "3600k")]
        [InlineData(2160, 3840, nameof(FFmpegBitrateReduction.None), "14400k")]
        public void GetAv1BitrateArg_TakesAFractionOfTheH264Bitrate(
            int height,
            int width,
            string bitrateReduction,
            string expectedBitrateArg)
        {
            // Setup.
            var ffMpegService = BuildFFmpegService(bitrateReduction: Enum.Parse<FFmpegBitrateReduction>(bitrateReduction));

            // Action.
            var result = ffMpegService.GetAv1BitrateArg(height, width);

            // Assert.
            //60% of the H.264 one of the resolution, reduced
            Assert.Equal(expectedBitrateArg, result);
        }

        [Theory]
        [InlineData(true, FFmpeg9VersionOutput)]
        [InlineData(false, FFmpeg9VersionOutput)]
        [InlineData(true, FFmpegGitBuildVersionOutput)]
        [UnsupportedOSPlatform("windows")]
        public async Task GetBinaryPathAsync_ReturnsTheBinaryOfTheCustomFolder(bool isFFmpeg, string versionOutput)
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            var binaryName = isFFmpeg ? CommonConsts.FFmpegBinaryName : CommonConsts.FFprobeBinaryName;
            var binaryPath = WriteBinaryScript(binaryName, versionOutput, "");
            var ffMpegService = BuildFFmpegService(tempDirectory.DirPath);

            // Action.
            var result = isFFmpeg ?
                await ffMpegService.GetFFmpegBinaryPathAsync() :
                await ffMpegService.GetFFprobeBinaryPathAsync();

            // Assert.
            Assert.Equal(binaryPath, result);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [UnsupportedOSPlatform("windows")]
        public async Task GetBinaryPathAsync_ThrowsWhenTheBinaryIsOlderThanFFmpeg9(bool isFFmpeg)
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            var binaryName = isFFmpeg ? CommonConsts.FFmpegBinaryName : CommonConsts.FFprobeBinaryName;
            var binaryPath = WriteBinaryScript(binaryName, FFmpeg8VersionOutput, "");
            var ffMpegService = BuildFFmpegService(tempDirectory.DirPath);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => isFFmpeg ?
                    ffMpegService.GetFFmpegBinaryPathAsync() :
                    ffMpegService.GetFFprobeBinaryPathAsync());
            Assert.Equal($"FFmpeg 9 or newer is required, {binaryPath} is version 8.0.1-3ubuntu2", exception.Message);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task GetBinaryPathAsync_ThrowsWhenTheCustomFolderHasNoBinary(bool isFFmpeg)
        {
            // Setup.
            //the custom folder excludes the other ones, even when the binary is installed globally
            var ffMpegService = BuildFFmpegService(tempDirectory.DirPath);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => isFFmpeg ?
                    ffMpegService.GetFFmpegBinaryPathAsync() :
                    ffMpegService.GetFFprobeBinaryPathAsync());
            Assert.Equal(
                $"{(isFFmpeg ? CommonConsts.FFmpegBinaryName : CommonConsts.FFprobeBinaryName)} not found",
                exception.Message);
        }

        [FFmpegFact]
        public async Task GetBinaryPathAsync_FindsTheInstalledBinariesWithoutACustomFolder()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var ffMpegPath = await ffMpegService.GetFFmpegBinaryPathAsync();
            var ffProbePath = await ffMpegService.GetFFprobeBinaryPathAsync();

            // Assert.
            Assert.Contains(CommonConsts.FFmpegBinaryName, ffMpegPath, StringComparison.Ordinal);
            Assert.Contains(CommonConsts.FFprobeBinaryName, ffProbePath, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(480, 640, "781k")]
        [InlineData(480, 852, "1363k")]
        [InlineData(1080, 1920, "6000k")]
        [InlineData(1080, 2560, "8000k")]
        [InlineData(1440, 2560, "10666k")]
        [InlineData(2160, 3840, "24000k")]
        [InlineData(4320, 7680, "96000k")]
        public void GetH264BitrateArg_InterpolatesTheHlsTableByAreaAndExtendsItOver1080p(
            int height,
            int width,
            string expectedBitrateArg)
        {
            // Setup.
            var ffMpegService = BuildFFmpegService(bitrateReduction: FFmpegBitrateReduction.None);

            // Action.
            var result = ffMpegService.GetH264BitrateArg(height, width);

            // Assert.
            Assert.Equal(expectedBitrateArg, result);
        }

        [FFmpegFact]
        public async Task GetVideoInfoAsync_ReadsDurationAndResolution()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await ffMpegService.GetVideoInfoAsync(
                samples.VideoPath,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.InRange(result.Format.Duration, 1.9m, 2.2m);
            var stream = Assert.Single(result.Streams);
            Assert.Equal((720, 1280), (stream.Height, stream.Width));
        }

        [FFmpegFact]
        public async Task GetVideoInfoAsync_ThrowsWhenTheFileIsNotReadable()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => ffMpegService.GetVideoInfoAsync(
                    tempDirectory.GetPath("missing.mp4"),
                    TestContext.Current.CancellationToken));
            Assert.StartsWith("ffprobe command failed with exit code", exception.Message, StringComparison.Ordinal);
        }

        // Helpers.
        private FFmpegService BuildFFmpegService(
            string? customFFmpegFolderPath = null,
            FFmpegBitrateReduction bitrateReduction = FFmpegBitrateReduction.Insane,
            FFmpegH264Preset preset = FFmpegH264Preset.Ultrafast) =>
            new(
                Mock.Of<ISwarmClient>(),
                new HlsService(uFileProvider),
                ioServiceMock.Object,
                new FFmpegServiceOptions
                {
                    BitrateReduction = bitrateReduction,
                    CustomFFmpegFolderPath = customFFmpegFolderPath,
                    Preset = preset
                },
                uFileProvider);

        /// <summary>
        /// Build a service whose FFmpeg is a shell script, which writes a text on its error output and then
        /// runs a last command
        /// </summary>
        [UnsupportedOSPlatform("windows")]
        private FFmpegService BuildFFmpegServiceOverScript(string errorOutput, string lastCommand)
        {
            var errorOutputPath = tempDirectory.GetPath("ffmpeg-output.txt");
            File.WriteAllText(errorOutputPath, errorOutput);

            WriteBinaryScript(CommonConsts.FFmpegBinaryName, FFmpeg9VersionOutput, $"cat '{errorOutputPath}' >&2\n{lastCommand}");

            return BuildFFmpegService(tempDirectory.DirPath);
        }

        private static Task<VideoEncodingBase> DecodeAsync(FFmpegService ffMpegService, string filePath) =>
            ffMpegService.DecodeVideoEncodingFromUUriAsync(
                new BasicUUri(filePath, UUriKind.LocalAbsolute),
                TestContext.Current.CancellationToken);

        private async Task<VideoEncodingBase> EncodeAsync(
            FFmpegService ffMpegService,
            string sourceFilePath,
            VideoType outputType,
            int[] outputHeights,
            EncodedVideoDirectory? outputDirectory = null) =>
            await ffMpegService.EncodeVideoAsync(
                (await DecodeAsync(ffMpegService, sourceFilePath)).BestVariant,
                outputHeights,
                outputType,
                outputDirectory ?? new EncodedVideoDirectory(tempDirectory.DirPath),
                TestContext.Current.CancellationToken);

        /// <summary>
        /// Publish an HLS video on two servers, and get the url of its master playlist. The playlist lists the
        /// 720p stream with a relative uri, whose segments have a query, and the 360p AV1 one, which is only on the
        /// other server, with its url
        /// </summary>
        private async Task<string> PublishOnlineHlsVideoAsync(
            FFmpegService ffMpegService,
            FakeWebServer mainServer,
            FakeWebServer otherServer)
        {
            var videoDirectory = new EncodedVideoDirectory(mainServer.DirPath);
            await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 360], videoDirectory);
            Directory.Move(Path.Combine(videoDirectory.DirPath, "360p"), Path.Combine(otherServer.DirPath, "360p"));

            //the line of the stream alone: the one of the H.264 fallback ends with the same text
            var masterPlaylistPath = Path.Combine(videoDirectory.DirPath, "master.m3u8");
            File.WriteAllLines(
                masterPlaylistPath,
                File.ReadAllLines(masterPlaylistPath).Select(line =>
                    line == "360p/playlist.m3u8" ? $"{otherServer.BaseUrl}360p/playlist.m3u8" : line));

            var streamPlaylistPath = Path.Combine(videoDirectory.DirPath, "720p", "playlist.m3u8");
            File.WriteAllText(
                streamPlaylistPath,
                File.ReadAllText(streamPlaylistPath).Replace(".m4s", ".m4s?token=abc", StringComparison.Ordinal));

            return $"{mainServer.BaseUrl}video/master.m3u8";
        }

        /// <summary>
        /// Run FFprobe, and get its output, trimmed
        /// </summary>
        /// <summary>
        /// Read the types of the top level boxes of an MP4 file, in their order
        /// </summary>
        private static List<string> ReadBoxTypes(string filePath)
        {
            var data = File.ReadAllBytes(filePath);
            List<string> boxTypes = [];
            for (long position = 0; position + 8 <= data.Length;)
            {
                boxTypes.Add(Encoding.ASCII.GetString(data, (int)position + 4, 4));
                long size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan((int)position, 4));
                position += size switch
                {
                    0 => data.Length - position, //the box goes on to the end of the file
                    1 => (long)BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan((int)position + 8, 8)),
                    _ => size
                };
            }
            return boxTypes;
        }

        /// <summary>
        /// Read a time that FFprobe gives of a media file, or of a playlist, in seconds: its duration, or its start time
        /// </summary>
        private static async Task<double> ReadFormatTimeAsync(string entryName, string filePath) =>
            double.Parse(
                await RunFFprobeAsync("-v", "error", "-show_entries", $"format={entryName}", "-of", "csv=p=0", filePath),
                CultureInfo.InvariantCulture);

        private static async Task<string> RunFFprobeAsync(params string[] args)
        {
            var result = await Process.RunAndCaptureTextAsync(
                FFmpegLocator.FFprobePath ?? throw new InvalidOperationException(FFmpegLocator.UnavailableMessage),
                args,
                TestContext.Current.CancellationToken);

            if (result.ExitStatus.ExitCode != 0)
                throw new InvalidOperationException(
                    $"FFprobe failed with exit code {result.ExitStatus.ExitCode}: {result.StandardError}");
            return result.StandardOutput.Trim();
        }

        /// <summary>
        /// Write a shell script in place of a binary of FFmpeg: it answers -version with the given output, and runs
        /// its body for any other command
        /// </summary>
        [UnsupportedOSPlatform("windows")]
        private string WriteBinaryScript(string binaryName, string versionOutput, string body)
        {
            var binaryPath = tempDirectory.GetPath(binaryName);
            File.WriteAllText(
                binaryPath,
                $"#!/bin/sh\nif [ \"$1\" = \"-version\" ]; then\ncat <<'EOF'\n{versionOutput}\nEOF\nexit 0\nfi\n{body}\n");
            File.SetUnixFileMode(binaryPath, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            return binaryPath;
        }
    }
}
