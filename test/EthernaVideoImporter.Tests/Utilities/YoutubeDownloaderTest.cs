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
using Etherna.SwarmSdk;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Microsoft.Extensions.Time.Testing;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Utilities
{
    public sealed class YoutubeDownloaderTest : IClassFixture<FFmpegSamplesFixture>, IDisposable
    {
        // Consts.
        private const string VideoId = "dQw4w9WgXcQ";

        // Fields.
        private readonly FakeYouTube fakeYouTube = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly ProjectDirectory projectDirectory;
        private readonly FFmpegSamplesFixture samples;
        private readonly TempDirectory tempDirectory = new();
        private readonly FakeTimeProvider timeProvider = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();
        private readonly YoutubeDownloader youtubeDownloader;

        // Constructor and dispose.
        public YoutubeDownloaderTest(FFmpegSamplesFixture samples)
        {
            this.samples = samples;
            projectDirectory = new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video");

            //the video is downloaded, muxed and encoded by the real services
            var ffMpegService = new FFmpegService(
                Mock.Of<ISwarmClient>(),
                new HlsService(uFileProvider),
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(new FFmpegServiceOptions
                {
                    BitrateReduction = FFmpegBitrateReduction.Insane,
                    Preset = FFmpegH264Preset.Ultrafast
                }),
                uFileProvider);
            youtubeDownloader = new YoutubeDownloader(
                new EncodingService(
                    ffMpegService,
                    ioServiceMock.Object),
                ffMpegService,
                fakeYouTube.BuildHttpClientFactory(),
                ioServiceMock.Object,
                timeProvider,
                fakeYouTube.Client);
        }

        public void Dispose()
        {
            fakeYouTube.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_DownloadsAVideoWithoutAnAudioStream()
        {
            // Setup.
            AddVideoWithStreams(withAudio: false);
            var metadata = BuildMetadata();

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            //the video stream is downloaded alone, and encoded as the video it is, without an audio rendition
            Assert.True(File.Exists(Path.Combine(projectDirectory.DirPath, $"input_{VideoId}_640x360.mp4")));
            var videoEncoding = Assert.IsType<HlsVideoEncoding>(video.VideoEncoding);
            Assert.InRange(videoEncoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal([(360, 640), (360, 640)], videoEncoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Empty(videoEncoding.AudioRenditions);
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_DownloadsAgainInTheDirectoryOfAnotherVideo()
        {
            // Setup.
            //a video of a json list keeps its id, and its directory, when the list changes its source
            const string otherVideoId = "jNQXAC9IVRw";
            AddVideoWithStreams();
            AddVideoWithStreams(otherVideoId);
            await youtubeDownloader.BuildVideoFromMetadataAsync(false, BuildMetadata(), projectDirectory);
            ioServiceMock.Invocations.Clear();

            // Action.
            await youtubeDownloader.BuildVideoFromMetadataAsync(false, BuildMetadata(otherVideoId), projectDirectory);

            // Assert.
            //the video of the run before is neither taken as the new one, nor its encoding
            ioServiceMock.Verify(
                io => io.WriteProgress(It.Is<string>(s => s.StartsWith("Downloading and mux", StringComparison.Ordinal))),
                Times.AtLeastOnce);
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string>(s => s.EndsWith("by a run before", StringComparison.Ordinal))),
                Times.Never);
            Assert.True(File.Exists(Path.Combine(projectDirectory.DirPath, $"input_{otherVideoId}_640x360.mp4")));
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_DownloadsAndEncodesTheVideoWithItsThumbnail()
        {
            // Setup.
            AddVideoWithStreams();
            fakeYouTube.AddResource(
                FakeYouTube.GetThumbnailUrl(VideoId),
                await File.ReadAllBytesAsync(FFmpegSamplesFixture.CreateImage(
                    tempDirectory.GetPath("youtube-thumbnail.jpg"),
                    1280,
                    720)));
            var metadata = BuildMetadata();
            await metadata.TryFetchMetadataAsync(ioServiceMock.Object);

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            Assert.Same(metadata, video.Metadata);
            Assert.Empty(video.SubtitleFiles);

            //the source is 640x360: it is encoded only at its own height, in AV1 and in the H.264 fallback, with its
            //audio
            var videoEncoding = Assert.IsType<HlsVideoEncoding>(video.VideoEncoding);
            Assert.Equal(projectDirectory.EncodedDirectory.VideoDir.DirPath, videoEncoding.EncodingDirectoryPath);
            Assert.InRange(videoEncoding.Duration.TotalSeconds, 1.9, 2.2);
            Assert.Equal([(360, 640), (360, 640)], videoEncoding.Variants.Select(v => (v.Height, v.Width)));
            Assert.Single(videoEncoding.AudioRenditions);

            //the thumbnail of YouTube is encoded at every responsive width
            Assert.Equal([(480, 270), (960, 540), (1280, 720)], video.ThumbnailFiles.Select(t => (t.Width, t.Height)));
            Assert.All(
                video.ThumbnailFiles,
                t => Assert.StartsWith(
                    projectDirectory.EncodedDirectory.ThumbnailDir.DirPath,
                    t.UUri.OriginalUri,
                    StringComparison.Ordinal));
            Assert.Contains(fakeYouTube.RequestedUris, u => u.AbsoluteUri == FakeYouTube.GetThumbnailUrl(VideoId));

            //the downloaded source stays in the project directory
            Assert.True(File.Exists(Path.Combine(projectDirectory.DirPath, $"input_{VideoId}_640x360.mp4")));
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_EncodesTheCustomThumbnailInPlaceOfTheYouTubeOne()
        {
            // Setup.
            AddVideoWithStreams();
            var metadata = BuildMetadata();
            await metadata.TryFetchMetadataAsync(ioServiceMock.Object);
            var customThumbnailUri = new BasicUUri(
                FFmpegSamplesFixture.CreateImage(tempDirectory.GetPath("own-thumbnail.jpg"), 640, 480),
                UUriKind.LocalAbsolute);

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(
                false,
                metadata,
                projectDirectory,
                customThumbnailUri);

            // Assert.
            //the thumbnail of YouTube is 16:9 and is not even downloaded, the given one is 4:3
            Assert.NotNull(metadata.Thumbnail);
            Assert.Equal([(480, 360), (960, 720), (1280, 960)], video.ThumbnailFiles.Select(t => (t.Width, t.Height)));
            Assert.DoesNotContain(fakeYouTube.RequestedUris, u => u.Host == "i.ytimg.com");
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_ExtractsTheThumbnailFromTheVideoWhenYouTubeGivesNone()
        {
            // Setup.
            AddVideoWithStreams();
            var metadata = BuildMetadata(); //its data are not fetched: it has no thumbnail

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            Assert.Null(metadata.Thumbnail);
            Assert.Equal([(480, 270), (960, 540), (1280, 720)], video.ThumbnailFiles.Select(t => (t.Width, t.Height)));
            Assert.True(File.Exists(Path.Combine(projectDirectory.DirPath, "input_640x360.jpg")));
            Assert.DoesNotContain(fakeYouTube.RequestedUris, u => u.Host == "i.ytimg.com");
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_ImportsAlsoTheAutogeneratedSubtitlesWhenRequired()
        {
            // Setup.
            AddVideoWithStreams(withCaptions: true);
            var metadata = BuildMetadata();

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(true, metadata, projectDirectory);

            // Assert.
            Assert.Equal(["English", "Italian"], video.SubtitleFiles.Select(s => s.Label));
            Assert.Equal(["en", "it"], video.SubtitleFiles.Select(s => s.LanguageCode));
            Assert.Contains("Ciao mondo", await File.ReadAllTextAsync(video.SubtitleFiles.Last().UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_ImportsOnlyTheManualSubtitlesByDefault()
        {
            // Setup.
            AddVideoWithStreams(withCaptions: true);
            var metadata = BuildMetadata();

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            var subtitleFile = Assert.Single(video.SubtitleFiles);
            Assert.Equal("0.vtt", subtitleFile.FileName);
            Assert.Equal("English", subtitleFile.Label);
            Assert.Equal("en", subtitleFile.LanguageCode);
            Assert.Equal(
                Path.Combine(projectDirectory.EncodedDirectory.SubtitlesDir.DirPath, "0.vtt"),
                subtitleFile.UUri.OriginalUri);
            Assert.Contains("Hello world", await File.ReadAllTextAsync(subtitleFile.UUri.OriginalUri));
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_KeepsEveryCaptionOfASubtitleTrack()
        {
            // Setup.
            AddVideoWithStreams(withCaptions: true);
            var metadata = BuildMetadata();

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            var subtitles = await File.ReadAllTextAsync(Assert.Single(video.SubtitleFiles).UUri.OriginalUri);
            Assert.Contains("Hello world\n", subtitles);
            Assert.Contains("Hello world again", subtitles);
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_KeepsTheLanguageOfEveryTrackWhenOneHasNoCaptions()
        {
            // Setup.
            //the tracks are extracted from the downloaded video by their position
            fakeYouTube.AddVideo(
                VideoId,
                "My title",
                "My description",
                "My channel",
                2,
                videoStreamFilePath: samples.VideoWithoutAudioPath,
                audioStreamFilePath: samples.AudioPath,
                captionTracks: [("en", "English", false, "Hello world"), ("es", "Spanish", false, null), ("it", "Italian", false, "Ciao mondo")]);
            var metadata = BuildMetadata();

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            var subtitles = await Task.WhenAll(video.SubtitleFiles.Select(s => File.ReadAllTextAsync(s.UUri.OriginalUri)));
            Assert.Equal(["en", "es", "it"], video.SubtitleFiles.Select(s => s.LanguageCode));
            Assert.Contains("Hello world", subtitles[0]);
            Assert.DoesNotContain("-->", subtitles[1]);
            Assert.Contains("Ciao mondo", subtitles[2]);
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_ReusesTheVideoDownloadedAndEncodedByARunBefore()
        {
            // Setup.
            //the thumbnail is extracted from the video, and the subtitles too
            AddVideoWithStreams(withCaptions: true);
            var firstVideo = await youtubeDownloader.BuildVideoFromMetadataAsync(true, BuildMetadata(), projectDirectory);
            ioServiceMock.Verify(
                io => io.WriteProgress(It.Is<string>(s => s.StartsWith("Downloading and mux", StringComparison.Ordinal))),
                Times.AtLeastOnce);
            ioServiceMock.Invocations.Clear();

            // Action.
            var video = await youtubeDownloader.BuildVideoFromMetadataAsync(true, BuildMetadata(), projectDirectory);

            // Assert.
            //the video is downloaded and encoded once, the thumbnail and the subtitles are made again
            ioServiceMock.Verify(
                io => io.WriteProgress(It.Is<string>(s => s.StartsWith("Downloading and mux", StringComparison.Ordinal))),
                Times.Never);
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string>(s => s.EndsWith("already downloaded by a run before", StringComparison.Ordinal))),
                Times.Once);
            ioServiceMock.Verify(io => io.WriteLine("Variants [360] already encoded by a run before"), Times.Once);
            Assert.Equal(
                firstVideo.VideoEncoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri),
                video.VideoEncoding.Variants.Select(v => v.EntryFile.UUri.OriginalUri));
            Assert.Equal(["en", "it"], video.SubtitleFiles.Select(s => s.LanguageCode));
            Assert.NotEmpty(video.ThumbnailFiles);
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_ThrowsWhenTheThumbnailCanNotBeDownloaded()
        {
            // Setup.
            AddVideoWithStreams();
            var metadata = BuildMetadata();
            await metadata.TryFetchMetadataAsync(ioServiceMock.Object); //the thumbnail url answers not found

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory));
            Assert.Equal("Some errors during download of thumbnail", exception.Message);
        }

        [Fact]
        public async Task BuildVideoFromMetadataAsync_ThrowsWhenTheVideoHasNoStreams()
        {
            // Setup.
            //YouTube knows the video, without any stream to download
            fakeYouTube.AddVideo(VideoId, "My title", "My description", "My channel", 2);
            var metadata = BuildMetadata();

            // Assert.
            await Assert.ThrowsAnyAsync<Exception>(
                () => youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory));
            Assert.False(projectDirectory.Exists());
        }

        [Fact]
        public async Task BuildVideoFromMetadataAsync_ThrowsWithNullArguments()
        {
            // Setup.
            var metadata = BuildMetadata();

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => youtubeDownloader.BuildVideoFromMetadataAsync(false, null!, projectDirectory));
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, null!));
        }

        [FFmpegFact]
        public async Task BuildVideoFromMetadataAsync_WritesTheDaysOfTheTimeLeftWhenItIsADayOrMore()
        {
            // Setup.
            AddVideoWithStreams();
            var metadata = BuildMetadata();

            //each read of the clock is a year after the one before
            timeProvider.AutoAdvanceAmount = TimeSpan.FromDays(365);

            // Action.
            await youtubeDownloader.BuildVideoFromMetadataAsync(false, metadata, projectDirectory);

            // Assert.
            ioServiceMock.Verify(
                io => io.WriteProgress(It.IsRegex(@"^Downloading and mux .+\. ETA: \d+d \d{2}:\d{2}:\d{2}$")),
                Times.AtLeastOnce);
        }

        [Fact]
        public void YoutubeClient_IsTheGivenClient()
        {
            // Assert.
            Assert.Same(fakeYouTube.Client, youtubeDownloader.YoutubeClient);
        }

        // Helpers.
        private void AddVideoWithStreams(string videoId = VideoId, bool withCaptions = false, bool withAudio = true) =>
            fakeYouTube.AddVideo(
                videoId,
                "My title",
                "My description",
                "My channel",
                2,
                videoStreamFilePath: samples.VideoWithoutAudioPath,
                audioStreamFilePath: withAudio ? samples.AudioPath : null,
                captionTracks: withCaptions ?
                    [("en", "English", false, "Hello world"), ("it", "Italian", true, "Ciao mondo")] :
                    null);

        //the texts are given with the video, as a video is built with them: the other data stay to fetch
        private TestYouTubeVideoMetadata BuildMetadata(string videoId = VideoId) =>
            new(
                youtubeDownloader,
                "https://www.youtube.com/watch?v=" + videoId,
                null,
                Mock.Of<IVideoProvider>(),
                "Description",
                "Title");
    }
}
