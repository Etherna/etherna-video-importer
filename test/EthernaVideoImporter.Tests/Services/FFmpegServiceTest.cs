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
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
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
        public async Task Commands_AreKilledWhenTheRunIsInterrupted(string commandName)
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that goes on for a while, and the handler its command subscribes to the interruption
            var ffMpegService = BuildFFmpegServiceOverScript("", "exec sleep 10");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);
            var cancelHandler = new TaskCompletionSource<ConsoleCancelEventHandler>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            ioServiceMock
                .SetupAdd(s => s.CancelKeyPress += It.IsAny<ConsoleCancelEventHandler>())
                .Callback<ConsoleCancelEventHandler>(handler => cancelHandler.TrySetResult(handler));

            // Action.
            Task command = commandName switch
            {
                nameof(FFmpegService.EncodeSubtitlesFromSourceVariantAsync) =>
                    ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                        inputVariant,
                        [new ClosedCaptionTrackInfo("https://example.com/en", new Language("en", "English"), false)],
                        tempDirectory.GetPath("subs")),
                nameof(FFmpegService.EncodeVideoAsync) =>
                    ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Mp4, tempDirectory.GetPath("encoded")),
                _ => ffMpegService.ExtractThumbnailAsync(
                    inputVariant,
                    new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video"))
            };
            var interrupt = await cancelHandler.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);
            interrupt(null, null!);

            // Assert.
            //the command ends as failed, and leaves no handler subscribed
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => command);
            Assert.StartsWith("Command failed with exit code", exception.Message, StringComparison.Ordinal);
            Assert.Equal(
                ioServiceMock.Invocations.Count(i => i.Method.Name == "add_CancelKeyPress"),
                ioServiceMock.Invocations.Count(i => i.Method.Name == "remove_CancelKeyPress"));
        }

        [FFmpegFact]
        public async Task Commands_DoNotLeaveTheirCancelHandlerSubscribed()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputVariant = (await DecodeAsync(ffMpegService, samples.VideoPath)).BestVariant;
            var projectDirectory = new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video");
            projectDirectory.CreateDirectory();

            // Action.
            await ffMpegService.ExtractThumbnailAsync(inputVariant, projectDirectory);
            File.Delete(Path.Combine(projectDirectory.DirPath, "input_1280x720.jpg"));
            await ffMpegService.ExtractThumbnailAsync(inputVariant, projectDirectory);

            // Assert.
            var subscriptions = ioServiceMock.Invocations.Count(i => i.Method.Name == "add_CancelKeyPress");
            var unsubscriptions = ioServiceMock.Invocations.Count(i => i.Method.Name == "remove_CancelKeyPress");
            Assert.InRange(subscriptions - unsubscriptions, 0, 1);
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
            var masterPlaylistPath = encodedVideo.MasterFile!.UUri.OriginalUri;

            // Action.
            var result = await DecodeAsync(ffMpegService, masterPlaylistPath);

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.NotNull(encoding.MasterFile);
            Assert.Equal("master.m3u8", encoding.MasterFile.FileName);
            Assert.Equal([(720, 1280), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.All(
                encoding.Variants,
                v => Assert.NotEmpty(Assert.IsType<HlsVideoVariant>(v).MediaFiles));
        }

        [FFmpegFact]
        public async Task DecodeVideoEncodingFromUUriAsync_DecodesAnHlsStreamPlaylist()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var encodedVideo = await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [360]);
            var streamPlaylistPath = encodedVideo.Variants.Single().EntryFile.UUri.OriginalUri;

            // Action.
            var result = await DecodeAsync(ffMpegService, streamPlaylistPath);

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal(Path.GetDirectoryName(streamPlaylistPath), encoding.EncodingDirectoryPath?.TrimEnd('/'));
            Assert.Null(encoding.MasterFile);
            var variant = Assert.IsType<HlsVideoVariant>(Assert.Single(encoding.Variants));
            Assert.Equal((360, 640), (variant.Height, variant.Width));
            Assert.Equal("playlist.m3u8", variant.EntryFile.FileName);
            Assert.NotEmpty(variant.MediaFiles);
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
            Assert.Null(encoding.MasterFile);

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
                new BasicUUri(masterPlaylistUrl, UUriKind.OnlineAbsolute));

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal([(720, 1280), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));

            //the uris of a playlist are resolved against its url: a relative one from the directory of the
            //playlist, keeping its query, and an absolute one as it is
            Assert.Equal(
                [$"{mainServer.BaseUrl}videos/720p/playlist.m3u8", $"{otherServer.BaseUrl}360p/playlist.m3u8"],
                encoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri));
            Assert.Equal(
                [$"{mainServer.BaseUrl}videos/720p/0.ts?token=abc", $"{otherServer.BaseUrl}360p/0.ts"],
                encoding.Variants
                    .Cast<HlsVideoVariant>()
                    .SelectMany(v => v.MediaFiles)
                    .Select(s => s.UUri.OriginalUri));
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
                () => ffMpegService.DecodeVideoEncodingFromUUriAsync(null!));
        }

        [FFmpegFact]
        public async Task EncodeSubtitlesFromSourceVariantAsync_ExtractsEveryTrackAsWebVtt()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputVariant = (await DecodeAsync(ffMpegService, samples.VideoWithSubtitlesPath)).BestVariant;
            var outputDirectory = tempDirectory.GetPath("subs");

            // Action.
            var result = await ffMpegService.EncodeSubtitlesFromSourceVariantAsync(
                inputVariant,
                [
                    new ClosedCaptionTrackInfo("https://example.com/en", new Language("en", "English"), false),
                    new ClosedCaptionTrackInfo("https://example.com/it", new Language("it", "Italian"), false)
                ],
                outputDirectory);

            // Assert.
            Assert.Equal(["0.vtt", "1.vtt"], result.Select(s => s.FileName));
            Assert.Equal(["English", "Italian"], result.Select(s => s.Label));
            Assert.Equal(["en", "it"], result.Select(s => s.LanguageCode));
            Assert.Contains("Hello world", await File.ReadAllTextAsync(Path.Combine(outputDirectory, "0.vtt")));
            Assert.Contains("Ciao mondo", await File.ReadAllTextAsync(Path.Combine(outputDirectory, "1.vtt")));
            Assert.StartsWith(
                "WEBVTT",
                await File.ReadAllTextAsync(Path.Combine(outputDirectory, "0.vtt")),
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
                    tempDirectory.GetPath("subs")));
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
            var outputDirectory = tempDirectory.GetPath("thumbnails");

            // Action.
            var result = await ffMpegService.EncodeThumbnailsAsync(
                new BasicUUri(sourcePath, UUriKind.LocalAbsolute),
                [480, 960, 1280],
                outputDirectory);

            // Assert.
            Assert.Equal([480, 960, 1280], result.Select(t => t.Width));
            Assert.Equal(expectedHeights, result.Select(t => t.Height));
            Assert.All(result, t => Assert.Equal(ImageType.Jpeg, t.ImageType));
            Assert.Equal(
                expectedHeights.Select(h => Path.Combine(outputDirectory, $"{h}.jpg")),
                result.Select(t => t.UUri.OriginalUri));

            //each file is a jpeg of the sizes of its thumbnail
            foreach (var thumbnail in result)
            {
                var image = (await ffMpegService.GetVideoInfoAsync(thumbnail.UUri.OriginalUri)).Streams.Single();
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
                tempDirectory.GetPath("thumbnails"));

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
            var outputDirectory = tempDirectory.GetPath("thumbnails");
            await ffMpegService.EncodeThumbnailsAsync(sourceUri, [480], outputDirectory);

            // Assert.
            await Assert.ThrowsAsync<IOException>(
                () => ffMpegService.EncodeThumbnailsAsync(sourceUri, [480], outputDirectory));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesAVideoWithoutAudioToHls()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();

            // Action.
            var result = await EncodeAsync(ffMpegService, samples.VideoWithoutAudioPath, VideoType.Hls, [360, 240]);

            // Assert.
            Assert.Equal([(360, 640), (240, 428)], result.Variants.Select(v => (v.Height, v.Width)));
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
            //the source is not upscaled: its own resolution is the only one left
            Assert.Equal([(240, 320)], result.Variants.Select(v => (v.Height, v.Width)));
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
            Assert.Equal([(238, 320)], result.Variants.Select(v => (v.Height, v.Width)));
        }

        [FFmpegTheory]
        [InlineData("output heights")]
        [InlineData("input written")]
        [InlineData("input size")]
        [InlineData("encoding not completed")]
        [InlineData("online input")]
        public async Task EncodeVideoAsync_EncodesAgainWithoutTheSameEncodingCompletedInTheOutputDirectory(
            string difference)
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            using var mainServer = new FakeWebServer();
            using var otherServer = new FakeWebServer();
            var sourceFilePath = tempDirectory.GetPath("source.mp4");
            File.Copy(samples.VideoPath, sourceFilePath);
            var inputVariant = (difference == "online input" ?
                await ffMpegService.DecodeVideoEncodingFromUUriAsync(
                    new BasicUUri(
                        await PublishOnlineHlsVideoAsync(ffMpegService, mainServer, otherServer),
                        UUriKind.OnlineAbsolute)) :
                await DecodeAsync(ffMpegService, sourceFilePath)).BestVariant;
            var outputDirectory = tempDirectory.GetPath("reused");
            await ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Hls, outputDirectory);
            var previousFilePath = Path.Combine(outputDirectory, "previous");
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
                    File.Delete(Path.Combine(outputDirectory, FFmpegService.EncodingCompletionFileName));
                    break;
            }

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(inputVariant, outputHeights, VideoType.Hls, outputDirectory);

            // Assert.
            //what the output directory held is deleted
            Assert.False(File.Exists(previousFilePath));
            Assert.Equal(outputHeights, result.Variants.Select(v => v.Height));
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string>(s => s.EndsWith("already encoded by a run before", StringComparison.Ordinal))),
                Times.Never);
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
                    UUriKind.OnlineAbsolute));
            var outputDirectory = tempDirectory.GetPath("encoded-from-online");

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(
                onlineEncoding.BestVariant,
                [720, 360],
                VideoType.Hls,
                outputDirectory);

            // Assert.
            //the variant is read from its url, and encoded into local files
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.InRange(encoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal([(720, 1280), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Equal(
                [
                    Path.Combine(outputDirectory, "720p", "playlist.m3u8"),
                    Path.Combine(outputDirectory, "360p", "playlist.m3u8")
                ],
                encoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToHlsTheHeightsUpToTheSourceOne()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = tempDirectory.GetPath("encoded");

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
            Assert.Equal(outputDirectory, encoding.EncodingDirectoryPath);
            Assert.NotNull(encoding.MasterFile);
            Assert.Equal(Path.Combine(outputDirectory, "master.m3u8"), encoding.MasterFile.UUri.OriginalUri);

            //the widths keep the aspect ratio of the source, rounded to a multiple of 4
            Assert.Equal([(720, 1280), (480, 852), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            foreach (var variant in encoding.Variants.Cast<HlsVideoVariant>())
            {
                Assert.Equal(
                    Path.Combine(outputDirectory, $"{variant.Height}p", "playlist.m3u8"),
                    variant.EntryFile.UUri.OriginalUri);
                Assert.NotEmpty(variant.MediaFiles);
                Assert.All(
                    variant.MediaFiles,
                    s => Assert.Equal(
                        Path.Combine(outputDirectory, $"{variant.Height}p"),
                        Path.GetDirectoryName(s.UUri.OriginalUri)));
            }

            foreach (var variant in encoding.Variants)
            {
                var videoInfo = await ffMpegService.GetVideoInfoAsync(variant.EntryFile.UUri.OriginalUri);
                Assert.Equal((variant.Height, variant.Width), (videoInfo.Streams.Single().Height, videoInfo.Streams.Single().Width));
            }

            //each variant keeps the audio of the source: the master playlist lists its codec with the video one
            var masterPlaylistLines = await File.ReadAllLinesAsync(
                encoding.MasterFile.UUri.OriginalUri,
                TestContext.Current.CancellationToken);
            Assert.Equal(
                3,
                masterPlaylistLines.Count(l =>
                    l.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal) &&
                    l.Contains("mp4a", StringComparison.Ordinal)));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_EncodesToMp4TheHeightsUpToTheSourceOne()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var outputDirectory = tempDirectory.GetPath("encoded");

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
            Assert.Equal(outputDirectory, encoding.EncodingDirectoryPath);
            Assert.Null(encoding.MasterFile);
            Assert.Equal([(720, 1280), (360, 640)], encoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Equal(
                [Path.Combine(outputDirectory, "720.mp4"), Path.Combine(outputDirectory, "360.mp4")],
                encoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri));
        }

        [Fact]
        [UnsupportedOSPlatform("windows")]
        public async Task EncodeVideoAsync_ReadsTheDurationWhenFFmpegEndsBeforeItsOutputIsRead()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "The FFmpeg of this test is a shell script");

            // Setup.
            //an FFmpeg that ends at once, leaving more lines than the service reads in the meantime
            var outputDirectory = tempDirectory.GetPath("encoded");
            var ffMpegService = BuildFFmpegServiceOverScript(
                string.Concat(Enumerable.Repeat("line\n", 100_000)) + "Duration: 00:00:02.00\n",
                $": > '{Path.Combine(outputDirectory, "360.mp4")}'");
            var inputFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("input.mp4"), "content");
            var inputVariant = new SingleFileVideoVariant(inputFile, 720, 1280);

            // Action.
            var result = await ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Mp4, outputDirectory);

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
                var outputDirectory = tempDirectory.GetPath($"encoded-{i}");
                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Mp4, outputDirectory));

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
                () => ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Mp4, tempDirectory.GetPath("encoded")));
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
                () => ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Mp4, tempDirectory.GetPath("encoded")));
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
            var outputDirectory = tempDirectory.GetPath("reused");
            var encoding = await EncodeAsync(ffMpegService, sourceFilePath, VideoType.Hls, [720, 360], outputDirectory);
            var previousFilePath = Path.Combine(outputDirectory, "previous");
            await File.WriteAllTextAsync(previousFilePath, "content", TestContext.Current.CancellationToken);

            // Action.
            var result = await EncodeAsync(ffMpegService, sourceFilePath, VideoType.Hls, [720, 360], outputDirectory);

            // Assert.
            //FFmpeg doesn't run: the output directory is as it was, and the encoding is the one it holds
            Assert.True(File.Exists(previousFilePath));
            ioServiceMock.Verify(io => io.WriteLine("Variants [720, 360] already encoded by a run before"), Times.Once);
            var hlsEncoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal(encoding.Duration, hlsEncoding.Duration);
            Assert.Equal(Path.Combine(outputDirectory, "master.m3u8"), hlsEncoding.MasterFile?.UUri.OriginalUri);
            Assert.Equal(
                encoding.Variants.Select(v => (v.Height, v.Width, v.EntryFile.UUri.OriginalUri, v.TotalByteSize)),
                hlsEncoding.Variants.Select(v => (v.Height, v.Width, v.EntryFile.UUri.OriginalUri, v.TotalByteSize)));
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
                () => ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Mp4, tempDirectory.GetPath("encoded")));
        }

        [FFmpegFact]
        public async Task EncodeVideoAsync_ThrowsWhenTheAudioOfAnHlsSourceCanNotBeProbed()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var notAVideoFile = TestData.CreateFile(uFileProvider, tempDirectory.GetPath("not-a-video.mp4"), "text");
            var inputVariant = new SingleFileVideoVariant(notAVideoFile, 720, 1280);

            // Assert.
            //a source that FFprobe can't read is not taken for a video without audio
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => ffMpegService.EncodeVideoAsync(inputVariant, [360], VideoType.Hls, tempDirectory.GetPath("encoded")));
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
                () => ffMpegService.EncodeVideoAsync(inputVariant, [360], outputType, tempDirectory.GetPath("encoded")));
        }

        [FFmpegFact]
        public async Task ExtractThumbnailAsync_ExtractsAJpegOfTheSourceResolutionIntoTheProjectDirectory()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            var inputVariant = (await DecodeAsync(ffMpegService, samples.VideoPath)).BestVariant;
            var projectDirectory = new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video");
            projectDirectory.CreateDirectory();

            // Action.
            var result = await ffMpegService.ExtractThumbnailAsync(inputVariant, projectDirectory);

            // Assert.
            Assert.Equal(Path.Combine(projectDirectory.DirPath, "input_1280x720.jpg"), result);

            var image = (await ffMpegService.GetVideoInfoAsync(result)).Streams.Single();
            Assert.Equal((720, 1280), (image.Height, image.Width));
            Assert.Equal(
                [0xFF, 0xD8, 0xFF],
                (await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken))[..3]);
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
            var result = await ffMpegService.GetVideoInfoAsync(samples.VideoPath);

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
                () => ffMpegService.GetVideoInfoAsync(tempDirectory.GetPath("missing.mp4")));
            Assert.StartsWith("ffprobe command failed with exit code", exception.Message, StringComparison.Ordinal);
        }

        // Helpers.
        private FFmpegService BuildFFmpegService(
            string? customFFmpegFolderPath = null,
            FFmpegBitrateReduction bitrateReduction = FFmpegBitrateReduction.Insane) =>
            new(
                Mock.Of<ISwarmClient>(),
                new HlsService(uFileProvider),
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(new FFmpegServiceOptions
                {
                    BitrateReduction = bitrateReduction,
                    CustomFFmpegFolderPath = customFFmpegFolderPath,
                    Preset = FFmpegH264Preset.Ultrafast
                }),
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
            ffMpegService.DecodeVideoEncodingFromUUriAsync(new BasicUUri(filePath, UUriKind.LocalAbsolute));

        private async Task<VideoEncodingBase> EncodeAsync(
            FFmpegService ffMpegService,
            string sourceFilePath,
            VideoType outputType,
            int[] outputHeights,
            string? outputDirectory = null) =>
            await ffMpegService.EncodeVideoAsync(
                (await DecodeAsync(ffMpegService, sourceFilePath)).BestVariant,
                outputHeights,
                outputType,
                outputDirectory ?? tempDirectory.GetPath("encoded"));

        /// <summary>
        /// Publish an HLS video on two servers, and get the url of its master playlist. The playlist lists the
        /// 720p stream with a relative uri, whose segments have a query, and the 360p one, which is only on the
        /// other server, with its url
        /// </summary>
        private async Task<string> PublishOnlineHlsVideoAsync(
            FFmpegService ffMpegService,
            FakeWebServer mainServer,
            FakeWebServer otherServer)
        {
            var videoDirectory = Path.Combine(mainServer.DirPath, "videos");
            await EncodeAsync(ffMpegService, samples.VideoPath, VideoType.Hls, [720, 360], videoDirectory);
            Directory.Move(Path.Combine(videoDirectory, "360p"), Path.Combine(otherServer.DirPath, "360p"));

            var masterPlaylistPath = Path.Combine(videoDirectory, "master.m3u8");
            File.WriteAllText(
                masterPlaylistPath,
                File.ReadAllText(masterPlaylistPath).Replace(
                    "360p/playlist.m3u8",
                    $"{otherServer.BaseUrl}360p/playlist.m3u8",
                    StringComparison.Ordinal));

            var streamPlaylistPath = Path.Combine(videoDirectory, "720p", "playlist.m3u8");
            File.WriteAllText(
                streamPlaylistPath,
                File.ReadAllText(streamPlaylistPath).Replace(".ts", ".ts?token=abc", StringComparison.Ordinal));

            return $"{mainServer.BaseUrl}videos/master.m3u8";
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
