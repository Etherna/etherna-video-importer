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
using Etherna.Sdk.Tools.Video.Services;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Manifest;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class SwarmHlsServiceTest : IClassFixture<FFmpegSamplesFixture>, IDisposable
    {
        // Consts.
        private const string EndedSegment = "#EXTINF:6.0,\n0.ts\n#EXT-X-ENDLIST\n";

        // Fields.
        private readonly FakeSwarm fakeSwarm = new();
        private readonly Mock<IFFmpegService> ffMpegServiceMock = new();
        private readonly string hlsPath;
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly ProjectDirectory projectDirectory;
        private readonly FFmpegSamplesFixture samples;
        private readonly Dictionary<string, FFProbeResultDto.StreamResult[]> streamsBySample = [];
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public SwarmHlsServiceTest(FFmpegSamplesFixture samples)
        {
            this.samples = samples;
            hlsPath = tempDirectory.GetPath("hls");
            projectDirectory = new WorkingDirectory(tempDirectory.GetPath("working")).GetProjectDirectory("video");

            //every stream is in H.264 and AAC, unless the test says it of the sample of a stream
            ffMpegServiceMock
                .Setup(f => f.GetStreamsInfoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string path, CancellationToken _) => new FFProbeResultDto
                {
                    Streams = streamsBySample.GetValueOrDefault(
                        Path.GetFileNameWithoutExtension(path),
                        [BuildVideoStream(), BuildAudioStream()])
                });
            ffMpegServiceMock
                .Setup(f => f.GetVideoInfoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new FFProbeResultDto { Streams = [new() { Height = 720, Width = 1280 }] });
        }

        public void Dispose()
        {
            fakeSwarm.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Fact]
        public async Task DownloadAsync_CopiesTheBestStreamWithItsAudioToEncodeIt()
        {
            // Setup.
            //a video with no light stream
            TestData.BuildHlsVideoEncoding(
                TestData.BuildUFileProvider(), hlsPath, [(720, 1280), (1080, 1920)], withAudioRendition: true);

            // Action.
            var (readableEncoding, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            Assert.False(isReferenced);
            ioServiceMock.Verify(
                io => io.WriteLine("The video has to be encoded: it has no H.264 stream up to 480p, that every player can play"),
                Times.Once);
            Assert.Equal(TimeSpan.FromSeconds(12), readableEncoding.Duration);

            //a master playlist of the best stream alone, which FFmpeg reads with its audio from the copies
            var inputPath = readableEncoding.BestVariant.EntryFile.UUri.OriginalUri;
            Assert.Equal("input.m3u8", Path.GetFileName(inputPath));
            Assert.Equal(
                ["audio.m3u8", "video.m3u8"],
                (await File.ReadAllLinesAsync(inputPath, TestContext.Current.CancellationToken))
                    .Select(l => l.Split("URI=")[^1].Trim('"')).Where(l => l.EndsWith(".m3u8", StringComparison.Ordinal)));
            Assert.Equal(["segment 0 of 1080p", "segment 1 of 1080p"], await ReadListedFilesAsync("video.m3u8"));
            Assert.Equal(
                ["init of audio", "segment 0 of audio", "segment 1 of audio"],
                await ReadListedFilesAsync("audio.m3u8"));
        }

        [Fact]
        public async Task DownloadAsync_CopiesOnlyASampleOfAVideoToReference()
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(
                TestData.BuildUFileProvider(), hlsPath, [(360, 640), (720, 1280)], segmentsByVariant: 5);

            // Action.
            var (readableEncoding, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            //the thumbnail is taken from the middle of the best stream
            Assert.True(isReferenced);
            Assert.Equal(TimeSpan.FromSeconds(30), readableEncoding.Duration);
            Assert.Equal(
                ["segment 2 of 720p"],
                await ReadListedFilesAsync(Path.GetFileName(readableEncoding.BestVariant.EntryFile.UUri.OriginalUri)));
            Assert.Equal(2, Directory.GetFiles(projectDirectory.SourceDirectory.DirPath, "*.ts").Length);
        }

        [Theory]
        [InlineData("")]
        [InlineData("#EXT-X-ENDLIST")]
        public async Task DownloadAsync_EndsThePlaylistThatFFmpegReads(string lastLine)
        {
            // Setup.
            //FFmpeg goes on waiting for the segments of a playlist without an end, as the one of a live
            await CreateHlsFilesAsync(new()
            {
                ["0.ts"] = "segment",
                ["playlist.m3u8"] = $"#EXTM3U\n#EXTINF:6.0,\n0.ts\n{lastLine}"
            });

            // Action.
            var (readableEncoding, _) = await DownloadAsync("playlist.m3u8");

            // Assert.
            var lines = await File.ReadAllLinesAsync(
                readableEncoding.BestVariant.EntryFile.UUri.OriginalUri,
                TestContext.Current.CancellationToken);
            Assert.Equal("#EXT-X-ENDLIST", Assert.Single(lines, l => l.StartsWith("#EXT-X-END", StringComparison.Ordinal)));
            Assert.Equal(["segment"], await ReadListedFilesAsync("video.m3u8"));
        }

        [Theory]
        [InlineData("hevc", "yuv420p", "progressive", "aac", "its 360p stream is encoded in hevc")]
        [InlineData("h264", "yuv420p10le", "progressive", "aac", "its 360p stream has pixels in yuv420p10le")]
        [InlineData("h264", "yuv420p", "tt", "aac", "its 360p stream is interlaced")]
        [InlineData("h264", "yuv420p", "progressive", "opus", "its 360p stream has its audio in opus")]
        [InlineData("av1", "yuv420p", "progressive", "aac", "it has no H.264 stream up to 480p, that every player can play")]
        [InlineData("h264", "yuvj420p", "unknown", "aac", null)]
        public async Task DownloadAsync_EncodesAVideoWithAStreamThatCanNotBePublished(
            string videoCodecName,
            string pixelFormat,
            string fieldOrder,
            string audioCodecName,
            string? expectedRequirement)
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(720, 1280), (360, 640)]);
            streamsBySample["sample_1"] =
                [BuildVideoStream(videoCodecName, pixelFormat, fieldOrder), BuildAudioStream(audioCodecName)];

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            VerifyRequirement(expectedRequirement, isReferenced);
        }

        [Theory]
        [InlineData("360p/playlist.m3u8", "#EXTM3U\n" + EndedSegment, "it is a stream alone, without a master playlist")]
        [InlineData("master.m3u8", "#EXTM3U\n#EXTINF:6.0,\n0.ts\n", "it has a playlist without an end, as the one of a live")]
        [InlineData("master.m3u8", "#EXTM3U\n#EXT-X-BYTERANGE:5@0\n" + EndedSegment, "its segments are parts of a file")]
        [InlineData("master.m3u8", "#EXTM3U\n" + EndedSegment, null)]
        public async Task DownloadAsync_EncodesAVideoWithAPlaylistThatCanNotBePublished(
            string playlistUri,
            string lightStreamPlaylist,
            string? expectedRequirement)
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(720, 1280), (360, 640)]);
            await File.WriteAllTextAsync(
                Path.Combine(hlsPath, "360p", "playlist.m3u8"),
                lightStreamPlaylist,
                TestContext.Current.CancellationToken);

            // Action.
            var (_, isReferenced) = await DownloadAsync(playlistUri);

            // Assert.
            VerifyRequirement(expectedRequirement, isReferenced);
        }

        [Theory]
        [InlineData("opus", "its audio is in opus")]
        [InlineData("aac", null)]
        public async Task DownloadAsync_EncodesAVideoWithAnAudioRenditionThatCanNotBePublished(
            string audioCodecName,
            string? expectedRequirement)
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(
                TestData.BuildUFileProvider(), hlsPath, [(360, 640)], withAudioRendition: true);
            streamsBySample["sample_0"] = [BuildVideoStream()];
            streamsBySample["sample_1"] = [BuildAudioStream(audioCodecName)];

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            VerifyRequirement(expectedRequirement, isReferenced);
        }

        [Theory]
        [InlineData( //a video rendition is not something that the importer publishes
            "#EXT-X-MEDIA:TYPE=VIDEO,GROUP-ID=\"angles\",NAME=\"Wide\",URI=\"other/playlist.m3u8\"\n",
            "",
            "it has a video rendition beside its streams")]
        [InlineData( //a stream with the audio alone has to be in the audio that every player plays
            "",
            "#EXT-X-STREAM-INF:BANDWIDTH=64000,CODECS=\"mp4a.40.2\"\nother/playlist.m3u8\n",
            "its audio is in opus")]
        [InlineData( //the subtitles are published as they are
            "#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"English\",URI=\"other/playlist.m3u8\"\n",
            "",
            null)]
        public async Task DownloadAsync_EncodesAVideoWithAnotherPlaylistThatCanNotBePublished(
            string renditionTag,
            string streamTag,
            string? expectedRequirement)
        {
            // Setup.
            await CreateHlsFilesAsync(new()
            {
                ["master.m3u8"] =
                    $"#EXTM3U\n{renditionTag}#EXT-X-STREAM-INF:BANDWIDTH=1,RESOLUTION=640x360\n360p/playlist.m3u8\n{streamTag}",
                ["360p/playlist.m3u8"] = "#EXTM3U\n" + EndedSegment,
                ["360p/0.ts"] = "segment",
                ["other/playlist.m3u8"] = "#EXTM3U\n" + EndedSegment,
                ["other/0.ts"] = "segment of the other playlist"
            });
            streamsBySample["sample_1"] = [BuildAudioStream("opus")];

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            VerifyRequirement(expectedRequirement, isReferenced);
        }

        [Fact]
        public async Task DownloadAsync_ReferencesAVideoWithTheStreamsThatTheImporterDoesNotEncode()
        {
            // Setup.
            //the subtitles, the audio rendition as a variant stream too, and an i-frame playlist, which lists the
            //segments of its variant by their parts
            TestData.BuildHlsVideoEncoding(
                TestData.BuildUFileProvider(),
                hlsPath,
                [(360, 640)],
                withAudioRendition: true,
                withOtherStreams: true);
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);
            var swarmHlsService = BuildSwarmHlsService();

            // Action.
            var hlsVideo = await swarmHlsService.TryReadAsync(
                new SwarmUUri($"{reference}/master.m3u8"),
                TestContext.Current.CancellationToken);
            var (_, referencedEncoding) = await swarmHlsService.DownloadAsync(
                hlsVideo!,
                projectDirectory.SourceDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //each playlist is a stream of the video once: the one of the audio is of its rendition and of a variant
            Assert.Equal(4, hlsVideo!.Streams.Count);

            //the video is published as it is, with every playlist of its master playlist and the files they list
            VerifyRequirement(null, referencedEncoding is not null);
            Assert.Equal(
                ["360p/playlist.m3u8", "audio/playlist.m3u8", "subtitles/playlist.m3u8", "360p/iframes.m3u8"],
                referencedEncoding!.PlaylistFiles.Select(f => f.UUri.OriginalUri[(reference.ToString().Length + 1)..]));
            Assert.Contains(referencedEncoding.MediaFiles, f => f.FileName == "0.vtt");
            Assert.All(
                referencedEncoding.PlaylistFiles.Concat(referencedEncoding.MediaFiles),
                f => Assert.NotNull(f.SwarmReference));
        }

        [Theory]
        [InlineData("", false)]
        [InlineData("#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aac\",NAME=\"Italiano\",LANGUAGE=\"it\",URI=\"it/playlist.m3u8\"\n", true)]
        [InlineData("#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"English\",URI=\"it/playlist.m3u8\"\n", true)]
        public async Task DownloadAsync_WarnsOfTheRenditionsThatAnEncodingLeavesOut(
            string otherRenditionTag,
            bool isWarningExpected)
        {
            // Setup.
            //a video to encode, since its stream is in a codec that the importer doesn't publish
            await CreateHlsFilesAsync(new()
            {
                ["master.m3u8"] =
                    "#EXTM3U\n" +
                    "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aac\",NAME=\"English\",LANGUAGE=\"en\",DEFAULT=YES,URI=\"en/playlist.m3u8\"\n" +
                    otherRenditionTag +
                    "#EXT-X-STREAM-INF:BANDWIDTH=1,RESOLUTION=640x360,AUDIO=\"aac\"\n360p/playlist.m3u8\n",
                ["360p/playlist.m3u8"] = "#EXTM3U\n" + EndedSegment,
                ["360p/0.ts"] = "segment",
                ["en/playlist.m3u8"] = "#EXTM3U\n" + EndedSegment,
                ["en/0.ts"] = "segment of the audio",
                ["it/playlist.m3u8"] = "#EXTM3U\n" + EndedSegment,
                ["it/0.ts"] = "segment of the other rendition"
            });
            streamsBySample["sample_0"] = [BuildVideoStream("hevc")];

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            //only the best stream is copied, with the audio it plays with: what is left out is told
            Assert.False(isReferenced);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(It.Is<string>(line =>
                    line.StartsWith("Warning: only the best stream of the video is encoded", StringComparison.Ordinal))),
                isWarningExpected ? Times.Once() : Times.Never());
        }

        [Theory]
        [InlineData("360p/playlist", "360p/0")]
        [InlineData("360p/list.txt", "360p/0.aac")]
        public async Task DownloadAsync_ReferencesAVideoWhateverTheNamesOfItsFiles(string playlistUri, string segmentUri)
        {
            // Setup.
            await CreateHlsFilesAsync(new()
            {
                ["master.m3u8"] = $"#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1,RESOLUTION=640x360\n{playlistUri}\n",
                [playlistUri] = $"#EXTM3U\n#EXTINF:6.0,\n{segmentUri.Split('/')[^1]}\n#EXT-X-ENDLIST\n",
                [segmentUri] = "segment"
            });

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            VerifyRequirement(null, isReferenced);
        }

        [Fact]
        public async Task DownloadAsync_EncodesAVideoWithTheFilesOutOfTheDirectoryOfItsMasterPlaylist()
        {
            // Setup.
            //paths that a manifest can hold as they are, and that no directory can: their copies stay in the one of the
            //video
            var reference = await fakeSwarm.AddFilesAsync(new Dictionary<string, string>
            {
                ["hls/../../0.ts"] = "segment",
                ["hls/playlist.m3u8"] = "#EXTM3U\n#EXTINF:6.0,\n../../0.ts\n#EXT-X-ENDLIST\n",
                ["master.m3u8"] = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1,RESOLUTION=640x360\nhls/playlist.m3u8\n"
            });

            // Action.
            var (_, isReferenced) = await DownloadAsync(reference, "master.m3u8");

            // Assert.
            VerifyRequirement("its files are not in the directory of its master playlist", isReferenced);
            Assert.Equal(["segment"], await ReadListedFilesAsync("video.m3u8"));
        }

        [Fact]
        public async Task DownloadAsync_TakesTheShortSideOfAVerticalVideoAsItsResolution()
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(1280, 720), (640, 360)]);

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            VerifyRequirement(null, isReferenced);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DownloadAsync_WarnsThatTheStreamsOfAVideoToReferenceCanBeLostWithoutAPin(bool fundPinning)
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(360, 640)], segmentsByVariant: 1);

            // Action.
            var (_, isReferenced) = await DownloadAsync(
                await fakeSwarm.AddDirectoryAsync(hlsPath), "master.m3u8", fundPinning);

            // Assert.
            Assert.True(isReferenced);
            VerifyExpirationWarning(!fundPinning);
        }

        [Theory]
        [InlineData(true, null)]
        [InlineData(false, "its master playlist doesn't declare the codecs of its streams")]
        public async Task DownloadAsync_WantsTheCodecsOfAVideoWithAStreamThatNotEveryPlayerPlays(
            bool areCodecsDeclared,
            string? expectedRequirement)
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(720, 1280), (360, 640)]);
            streamsBySample["sample_0"] = [BuildVideoStream("av1")];
            var masterPath = Path.Combine(hlsPath, "master.m3u8");
            if (!areCodecsDeclared)
                await File.WriteAllTextAsync(
                    masterPath,
                    (await File.ReadAllTextAsync(masterPath, TestContext.Current.CancellationToken))
                        .Replace(",CODECS=\"avc1.360,mp4a.40.2\"", "", StringComparison.Ordinal),
                    TestContext.Current.CancellationToken);

            // Action.
            var (_, isReferenced) = await DownloadAsync("master.m3u8");

            // Assert.
            VerifyRequirement(expectedRequirement, isReferenced);
        }

        [FFmpegTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FileVideoProvider_EncodesAVideoBelowTheRequirementsWithItsSeparatedAudio(bool hasUnusualFileNames)
        {
            // Setup.
            //the HLS of the importer without its H.264 stream: its audio is in a rendition of its own
            var ffMpegService = BuildFFmpegService();
            await EncodeSampleAsync(ffMpegService, hasUnusualFileNames);
            var masterPath = Path.Combine(hlsPath, "master.m3u8");
            var masterLines = await File.ReadAllLinesAsync(masterPath, TestContext.Current.CancellationToken);
            var fallbackIndex = Array.FindIndex(masterLines, l => l.StartsWith("avc1-", StringComparison.Ordinal));
            await File.WriteAllLinesAsync(
                masterPath,
                masterLines.Where((_, i) => i != fallbackIndex && i != fallbackIndex - 1),
                TestContext.Current.CancellationToken);
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);

            // Action.
            var video = await ImportAsync(ffMpegService, $"bzz://{reference}/master.m3u8");

            // Assert.
            ioServiceMock.Verify(
                io => io.WriteLine("The video has to be encoded: it has no H.264 stream up to 480p, that every player can play"),
                Times.Once);
            var encoding = Assert.IsType<HlsVideoEncoding>(video.VideoEncoding);
            Assert.InRange(encoding.Duration.TotalSeconds, 13.5, 14.5);
            Assert.Single(encoding.Renditions);
            Assert.All(encoding.Variants, v => Assert.Null(v.EntryFile.SwarmReference));
        }

        [FFmpegTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FileVideoProvider_PublishesByReferenceAVideoThatMeetsTheRequirements(bool hasUnusualFileNames)
        {
            // Setup.
            //an HLS of the importer, AV1 with its H.264 fallback and the audio they share, put on Swarm by someone
            var ffMpegService = BuildFFmpegService();
            await EncodeSampleAsync(ffMpegService, hasUnusualFileNames);
            var sourceReference = await fakeSwarm.AddDirectoryAsync(hlsPath);

            // Action.
            var video = await ImportAsync(ffMpegService, $"bzz://{sourceReference}/master.m3u8");
            await UploadAsync(video);

            // Assert.
            //the published video plays the same files: only the manifest and the thumbnails are new
            var swarmUFileProvider = fakeSwarm.BuildUFileProvider();
            var publishedManifest = await new VideoManifestService(new ChunkService()).GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                fakeSwarm.ChunkStore,
                TestContext.Current.CancellationToken);
            Assert.Empty(publishedManifest.ValidationErrors);
            Assert.InRange(publishedManifest.Manifest!.Duration.TotalSeconds, 13.5, 14.5);
            var publishedVideo = await new VideoMappingService(new HlsService(swarmUFileProvider), swarmUFileProvider)
                .BuildVideoAsync(publishedManifest, fakeSwarm.ChunkStore, TestContext.Current.CancellationToken);
            var publishedEncoding = Assert.IsType<HlsVideoEncoding>(publishedVideo.VideoEncoding);
            Assert.Equal(2, publishedEncoding.Variants.Count);
            Assert.Single(publishedEncoding.Renditions);
            Assert.Equal(EncodingService.ThumbnailHeightResolutions.Length, publishedVideo.ThumbnailFiles.Count);

            var sourceFileReferences = await Task.WhenAll(
                Directory.EnumerateFiles(hlsPath, "*", SearchOption.AllDirectories)
                    .Select(p => Path.GetRelativePath(hlsPath, p).Replace(Path.DirectorySeparatorChar, '/'))
                    .Where(p => p != FFmpegService.EncodingCompletionFileName)
                    .Select(p => ResolveAsync(sourceReference, p)));
            Assert.Equal(
                sourceFileReferences.Order(),
                publishedEncoding.Variants.Cast<HlsVideoVariant>().SelectMany(v => v.MediaFiles.Prepend(v.EntryFile))
                    .Concat(publishedEncoding.Renditions.SelectMany(r => r.MediaFiles.Prepend(r.PlaylistFile)))
                    .Append(publishedEncoding.MasterFile)
                    .Select(f => f.SwarmReference!.Value.ToString())
                    .Order());
            Assert.Empty(sourceFileReferences.Intersect(
                fakeSwarm.UploadedChunkHashes.Select(h => h.ToString())));
        }

        [FFmpegFact]
        public async Task FileVideoProvider_GoesOnFromTheChunksOfAVideoPublishedByReference()
        {
            // Setup.
            var ffMpegService = BuildFFmpegService();
            await EncodeSampleAsync(ffMpegService);
            var videoUri = $"bzz://{await fakeSwarm.AddDirectoryAsync(hlsPath)}/master.m3u8";
            var receiptService = BuildReceiptService(ffMpegService);
            var video = await ImportAsync(ffMpegService, videoUri);
            string[] sourceState = [$"video: {videoUri}"];
            await receiptService.CompleteEncodingAsync(video, sourceState, projectDirectory);
            await BuildVideoUploaderService(receiptService).CreateContentChunksAsync(
                video, projectDirectory, TestContext.Current.CancellationToken);
            await receiptService.CompleteContentChunksAsync(video, sourceState, projectDirectory);

            // Action.
            var resumedVideo = await receiptService.TryGetVideoInChunksAsync(video.Metadata, sourceState, projectDirectory);

            // Assert.
            //nothing is read from Swarm again
            Assert.NotNull(resumedVideo);
            Assert.Equal(await BuildManifestAsync(video), await BuildManifestAsync(resumedVideo));
        }

        [Theory]
        [InlineData("index.m3u8")]
        [InlineData("")] //the default file of its manifest
        public async Task TryReadAsync_KeepsTheFilesAsTheirPublisherNamedThem(string playlistUri)
        {
            // Setup.
            Dictionary<string, string> contentsByUri = new()
            {
                ["index.m3u8"] =
                    """
                    #EXTM3U
                    #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="a",NAME="it",URI="snd/it.m3u8"
                    #EXT-X-STREAM-INF:BANDWIDTH=3,RESOLUTION=1280x720,AUDIO="a"
                    v0.m3u8
                    #EXT-X-STREAM-INF:BANDWIDTH=2,RESOLUTION=640x360,AUDIO="a"
                    streams/v1/index.m3u8
                    """,
                ["snd/it.m3u8"] = "#EXTM3U\n#EXTINF:6,\nit.aac\n#EXT-X-ENDLIST",
                ["snd/it.aac"] = "italian",
                ["streams/v1/index.m3u8"] = "#EXTM3U\n#EXTINF:6,\nparts/0.ts\n#EXT-X-ENDLIST",
                ["streams/v1/parts/0.ts"] = "stream 1",
                ["v0.m3u8"] = "#EXTM3U\n#EXTINF:6,\nv0_0.ts\n#EXT-X-ENDLIST",
                ["v0_0.ts"] = "stream 0"
            };
            await CreateHlsFilesAsync(contentsByUri);
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath, "index.m3u8");

            // Action.
            var hlsVideo = await BuildSwarmHlsService().TryReadAsync(
                new SwarmUUri(new SwarmAddress(reference, playlistUri)),
                TestContext.Current.CancellationToken);
            var video = new SourceVideo(
                new TestVideoMetadata(Mock.Of<IVideoProvider>(), "id", "My title", "My description", TimeSpan.FromSeconds(6)),
                [],
                [await TestData.CreateThumbnailFileAsync(
                    TestData.BuildUFileProvider(),
                    Path.Combine(projectDirectory.EncodedDirectory.ThumbnailDir.CreateDirectory().FullName, "thumbnail.jpg"),
                    64,
                    36)],
                hlsVideo!.Encoding!);
            var manifest = await BuildManifestAsync(video);

            // Assert.
            var source = Assert.Single(manifest.VideoSources);
            Assert.Equal("sources/hls/index.m3u8", source.Uri.ToString());
            Assert.Equal(
                ["sources/hls/v0.m3u8", "sources/hls/streams/v1/index.m3u8"],
                source.Metadata.Variants.Select(v => v.Uri.ToString()));
            var files = source.Metadata.AdditionalFiles.ToDictionary(
                f => f.Uri.ToString()["sources/hls/".Length..],
                f => f.File.SwarmReference.ToString());
            files.Add("index.m3u8", source.Metadata.ContentSwarmReference!.Value.ToString());
            Assert.Equal(contentsByUri.Keys.Order(StringComparer.Ordinal), files.Keys.Order(StringComparer.Ordinal));
            foreach (var (uri, fileReference) in files)
                Assert.Equal(await ResolveAsync(reference, uri), fileReference);

            //and a run that goes on from its receipt publishes the same manifest
            var receiptService = BuildReceiptService(ffMpegServiceMock.Object);
            await receiptService.CompleteContentChunksAsync(video, ["state"], projectDirectory);
            var resumedVideo = await receiptService.TryGetVideoInChunksAsync(video.Metadata, ["state"], projectDirectory);
            Assert.Equal(manifest, await BuildManifestAsync(resumedVideo!));
        }

        [Fact]
        public async Task TryReadAsync_IsNullWithAFileThatIsNotAPlaylist()
        {
            // Setup.
            var reference = await fakeSwarm.AddFileAsync([1, 2, 3], "video.mp4");

            // Assert.
            Assert.Null(await BuildSwarmHlsService().TryReadAsync(
                new SwarmUUri(new SwarmAddress(reference)),
                TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task TryReadAsync_ReadsEachFileOnceAndMoreFilesAtATime()
        {
            // Setup.
            //the SDK resolves a file from the root of the manifest, through all its nodes, and one file at a time
            TestData.BuildHlsVideoEncoding(
                TestData.BuildUFileProvider(), hlsPath, [(720, 1280), (360, 640)], segmentsByVariant: 100);
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);
            var runningRequests = 0;
            ConcurrentBag<int> parallelRequests = []; //of each request
            fakeSwarm.FileHeadersRequestedAsync = async () =>
            {
                parallelRequests.Add(Interlocked.Increment(ref runningRequests));
                await Task.Delay(1, TestContext.Current.CancellationToken);
                Interlocked.Decrement(ref runningRequests);
            };
            fakeSwarm.ClientMock.Invocations.Clear();

            // Action.
            await BuildSwarmHlsService().TryReadAsync(
                new SwarmUUri($"{reference}/master.m3u8"),
                TestContext.Current.CancellationToken);

            // Assert.
            //203 files, with their playlists
            Assert.Equal(203, parallelRequests.Count);
            Assert.InRange(parallelRequests.Max(), 2, 16);
            Assert.InRange(fakeSwarm.ClientMock.Invocations.Count(i => i.Method.Name == "GetChunkAsync"), 1, 400);
        }

        [Fact]
        public async Task TryReadAsync_StopsWhenTheRunIsCanceled()
        {
            // Setup.
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(720, 1280), (360, 640)]);
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);
            using var cancellation = new CancellationTokenSource();
            ioServiceMock
                .Setup(io => io.WriteLine("Reading the HLS video from Swarm... (it may take a while)"))
                .Callback(cancellation.Cancel);

            // Assert.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => BuildSwarmHlsService().TryReadAsync(new SwarmUUri($"{reference}/master.m3u8"), cancellation.Token));
        }

        [Fact]
        public async Task TryReadAsync_FailsAtOnceWithAPlaylistThatIsNotValid()
        {
            // Setup.
            //a segment without its duration: no other attempt can read it
            await CreateHlsFilesAsync(new()
            {
                ["360p/0.ts"] = "segment",
                ["360p/playlist.m3u8"] = "#EXTM3U\n0.ts\n#EXT-X-ENDLIST\n",
                ["master.m3u8"] = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1,RESOLUTION=640x360\n360p/playlist.m3u8\n"
            });
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);

            // Assert.
            await Assert.ThrowsAsync<FormatException>(() => BuildSwarmHlsService().TryReadAsync(
                new SwarmUUri($"{reference}/master.m3u8"),
                TestContext.Current.CancellationToken));
            ioServiceMock.Verify(io => io.WriteException(It.IsAny<Exception>()), Times.Never);
        }

        [Theory]
        [InlineData("master.m3u8")]
        [InlineData("360p/playlist.m3u8")]
        public async Task TryReadAsync_TriesAgainAfterAFailure(string playlistUri)
        {
            // Setup.
            //after the file of the playlist, the one of a file that it lists
            TestData.BuildHlsVideoEncoding(TestData.BuildUFileProvider(), hlsPath, [(360, 640)]);
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);
            var requestsCount = 0;
            fakeSwarm.FileHeadersRequestedAsync = () => Interlocked.Increment(ref requestsCount) == 2 ?
                throw new HttpRequestException("the gateway is temporarily unreachable") :
                Task.CompletedTask;

            // Action.
            var hlsVideo = await BuildSwarmHlsService().TryReadAsync(
                new SwarmUUri($"{reference}/{playlistUri}"),
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(2, Assert.Single(hlsVideo!.Streams).MediaFiles.Count);
            ioServiceMock.Verify(io => io.WriteException(It.IsAny<HttpRequestException>()), Times.Once);
        }

        [Fact]
        public async Task TryReadAsync_ThrowsWithAnEncryptedVideo()
        {
            // Setup.
            await CreateHlsFilesAsync(new()
            {
                ["0.ts"] = "segment",
                ["playlist.m3u8"] = "#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"key\"\n" + EndedSegment
            });
            var reference = await fakeSwarm.AddDirectoryAsync(hlsPath);

            // Assert.
            await Assert.ThrowsAsync<NotSupportedException>(() => BuildSwarmHlsService().TryReadAsync(
                new SwarmUUri($"{reference}/playlist.m3u8"),
                TestContext.Current.CancellationToken));
        }

        // Helpers.
        private static FFProbeResultDto.StreamResult BuildAudioStream(string codecName = "aac") =>
            new() { CodecName = codecName, CodecType = "audio" };

        private FFmpegService BuildFFmpegService()
        {
            var uFileProvider = TestData.BuildUFileProvider();
            return new FFmpegService(
                fakeSwarm.ClientMock.Object,
                new HlsService(uFileProvider),
                Mock.Of<IIoService>(),
                new FFmpegServiceOptions
                {
                    CustomFFmpegFolderPath = Path.GetDirectoryName(FFmpegLocator.FFmpegPath),
                    Preset = FFmpegH264Preset.Ultrafast
                },
                uFileProvider);
        }

        /// <summary>
        /// Build the manifest of a video, with its thumbnails in chunks
        /// </summary>
        private async Task<VideoManifest> BuildManifestAsync(SourceVideo video)
        {
            if (video.ThumbnailFiles.Any(t => t.SwarmReference is null))
                await BuildVideoUploaderService(BuildReceiptService(ffMpegServiceMock.Object)).CreateContentChunksAsync(
                    video,
                    projectDirectory,
                    TestContext.Current.CancellationToken);

            var uFileProvider = TestData.BuildUFileProvider();
            return new VideoMappingService(new HlsService(uFileProvider), uFileProvider).BuildVideoManifest(
                video,
                TestData.OwnerAddress,
                new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        }

        private ReceiptService BuildReceiptService(IFFmpegService ffMpegService) =>
            new(
                new EncodingService(ffMpegService, ioServiceMock.Object),
                ioServiceMock.Object,
                TestData.BuildUFileProvider(),
                new VideoUploaderServiceOptions());

        private SwarmHlsService BuildSwarmHlsService(IFFmpegService? ffMpegService = null, bool fundPinning = false) =>
            TestData.BuildSwarmHlsService(
                fakeSwarm,
                ffMpegService ?? ffMpegServiceMock.Object,
                ioServiceMock.Object,
                new SwarmHlsServiceOptions { FundPinning = fundPinning });

        private static FFProbeResultDto.StreamResult BuildVideoStream(
            string codecName = "h264",
            string pixelFormat = "yuv420p",
            string fieldOrder = "progressive") =>
            new() { CodecName = codecName, CodecType = "video", FieldOrder = fieldOrder, PixFmt = pixelFormat };

        private VideoUploaderService BuildVideoUploaderService(IReceiptService receiptService)
        {
            var appVersionServiceMock = new Mock<IAppVersionService>();
            appVersionServiceMock.SetupGet(s => s.CurrentVersion).Returns(new Version(0, 4, 0, 0));
            var chunkService = new ChunkService();
            var uFileProvider = fakeSwarm.BuildUFileProvider();
            return new VideoUploaderService(
                appVersionServiceMock.Object,
                chunkService,
                Mock.Of<Etherna.Sdk.Users.Index.Clients.IEthernaUserIndexClient>(),
                fakeSwarm.GatewayServiceMock.Object,
                new Hasher(),
                ioServiceMock.Object,
                new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true },
                receiptService,
                TimeProvider.System,
                new VideoManifestService(chunkService),
                new VideoMappingService(new HlsService(uFileProvider), uFileProvider));
        }

        private async Task CreateHlsFilesAsync(Dictionary<string, string> contentsByUri)
        {
            foreach (var (uri, content) in contentsByUri)
            {
                var filePath = Path.Combine([hlsPath, .. uri.Split('/')]);
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                await File.WriteAllTextAsync(filePath, content, TestContext.Current.CancellationToken);
            }
        }

        /// <summary>
        /// Put the HLS video of the test on Swarm, and download what its import needs from one of its playlists
        /// </summary>
        private async Task<(VideoEncodingBase ReadableEncoding, bool IsReferenced)> DownloadAsync(string playlistUri) =>
            await DownloadAsync(await fakeSwarm.AddDirectoryAsync(hlsPath), playlistUri);

        private async Task<(VideoEncodingBase ReadableEncoding, bool IsReferenced)> DownloadAsync(
            SwarmReference reference,
            string playlistUri,
            bool fundPinning = false)
        {
            var swarmHlsService = BuildSwarmHlsService(fundPinning: fundPinning);
            var hlsVideo = await swarmHlsService.TryReadAsync(
                new SwarmUUri($"{reference}/{playlistUri}"),
                TestContext.Current.CancellationToken);
            var (readableEncoding, referencedEncoding) = await swarmHlsService.DownloadAsync(
                hlsVideo!,
                projectDirectory.SourceDirectory,
                TestContext.Current.CancellationToken);
            return (readableEncoding, referencedEncoding is not null);
        }

        /// <summary>
        /// Encode the sample of 14 seconds as the importer does, at 360p in AV1 and in H.264, with its audio apart
        /// </summary>
        /// <param name="ffMpegService">The service that encodes it</param>
        /// <param name="hasUnusualFileNames">Whether the playlists of the streams, and the files that they list, lose
        /// their extension: FFmpeg refuses by default a segment with a name that tells nothing of it</param>
        private async Task EncodeSampleAsync(FFmpegService ffMpegService, bool hasUnusualFileNames = false)
        {
            var encodedDirectory = new EncodedVideoDirectory(tempDirectory.GetPath("sample"));
            var source = await ffMpegService.DecodeVideoEncodingFromUUriAsync(
                new BasicUUri(samples.ThreeSegmentsVideoPath, UUriKind.LocalAbsolute),
                TestContext.Current.CancellationToken);
            await ffMpegService.EncodeVideoAsync(
                source.BestVariant, [360], VideoType.Hls, encodedDirectory, TestContext.Current.CancellationToken);
            Directory.Move(encodedDirectory.DirPath, hlsPath);
            if (!hasUnusualFileNames)
                return;

            foreach (var playlistPath in Directory.GetFiles(hlsPath, "playlist.m3u8", SearchOption.AllDirectories))
            {
                var directoryPath = Path.GetDirectoryName(playlistPath)!;
                var playlistText = await File.ReadAllTextAsync(playlistPath, TestContext.Current.CancellationToken);
                foreach (var fileName in Directory.GetFiles(directoryPath).Select(Path.GetFileName).OfType<string>())
                {
                    File.Move(
                        Path.Combine(directoryPath, fileName),
                        Path.Combine(directoryPath, Path.GetFileNameWithoutExtension(fileName)));
                    playlistText = playlistText.Replace(
                        fileName, Path.GetFileNameWithoutExtension(fileName), StringComparison.Ordinal);
                }
                await File.WriteAllTextAsync(
                    Path.Combine(directoryPath, "playlist"), playlistText, TestContext.Current.CancellationToken);
            }

            var masterPath = Path.Combine(hlsPath, "master.m3u8");
            await File.WriteAllTextAsync(
                masterPath,
                (await File.ReadAllTextAsync(masterPath, TestContext.Current.CancellationToken))
                    .Replace("/playlist.m3u8", "/playlist", StringComparison.Ordinal),
                TestContext.Current.CancellationToken);
        }

        private async Task<SourceVideo> ImportAsync(FFmpegService ffMpegService, string videoUri)
        {
            var swarmUFileProvider = fakeSwarm.BuildUFileProvider();
            var videoProvider = new FileVideoProvider(
                new EncodingService(ffMpegService, ioServiceMock.Object),
                ffMpegService,
                ioServiceMock.Object,
                TestData.BuildSwarmFileDownloader(swarmUFileProvider, ioServiceMock.Object),
                BuildSwarmHlsService(ffMpegService));
            var metadata = Assert.Single((await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoUri, "My title", "My description"),
                TestContext.Current.CancellationToken)).VideosMetadata);
            await metadata.TryFetchMetadataAsync(ioServiceMock.Object, TestContext.Current.CancellationToken);
            await videoProvider.DownloadVideoAsync(metadata, projectDirectory, TestContext.Current.CancellationToken);
            return await videoProvider.EncodeVideoAsync(metadata, projectDirectory, TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Read the files that a playlist written for FFmpeg lists, in its order
        /// </summary>
        private async Task<IEnumerable<string>> ReadListedFilesAsync(string playlistName)
        {
            var directoryPath = projectDirectory.SourceDirectory.DirPath;
            var lines = await File.ReadAllLinesAsync(
                Path.Combine(directoryPath, playlistName), TestContext.Current.CancellationToken);
            return lines
                .Select(l => l.Split("URI=")[^1].Trim('"'))
                .Where(l => l.StartsWith("swarm_", StringComparison.Ordinal))
                .Select(l => File.ReadAllText(Path.Combine(directoryPath, l)))
                .ToArray();
        }

        private async Task<string> ResolveAsync(SwarmReference reference, string uri) =>
            (await SwarmAddressResolver.ResolveReferenceAsync(
                new SwarmAddress(reference, uri),
                fakeSwarm.ChunkStore,
                RedundancyLevel.None,
                TestContext.Current.CancellationToken)).ToString();

        private async Task UploadAsync(SourceVideo video)
        {
            var videoUploaderService = BuildVideoUploaderService(BuildReceiptService(ffMpegServiceMock.Object));
            await videoUploaderService.CreateContentChunksAsync(
                video, projectDirectory, TestContext.Current.CancellationToken);
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                TestData.OwnerAddress.ToString(),
                projectDirectory,
                TestContext.Current.CancellationToken);
        }

        private void VerifyExpirationWarning(bool isExpected) =>
            ioServiceMock.Verify(
                io => io.WriteErrorLine(It.Is<string>(l => l.StartsWith("Warning: the streams can be lost", StringComparison.Ordinal))),
                isExpected ? Times.Once : Times.Never);

        private void VerifyRequirement(string? expectedRequirement, bool isReferenced)
        {
            Assert.Equal(expectedRequirement is null, isReferenced);
            var expectedLine = expectedRequirement is null ?
                "The video can be published as it is: its streams stay where they are on Swarm" :
                $"The video has to be encoded: {expectedRequirement}";
            ioServiceMock.Verify(
                io => io.WriteLine(expectedLine),
                Times.Once);
            VerifyExpirationWarning(isReferenced);
        }
    }
}
