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

using Etherna.CliHelper.Commands;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class FileVideoProviderTest : IDisposable
    {
        // Fields.
        private readonly Mock<IEncodingService> encodingServiceMock = new();
        private readonly FakeSwarm fakeSwarm = new();
        private readonly Mock<IFFmpegService> ffMpegServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly TempDirectory tempDirectory = new();
        private readonly string thumbnailPath;
        private readonly IUFileProvider uFileProvider;
        private readonly string videoPath;
        private readonly FileVideoProvider videoProvider;
        private readonly WorkingDirectory workingDirectory;

        // Constructor and dispose.
        public FileVideoProviderTest()
        {
            thumbnailPath = tempDirectory.GetPath("thumbnail.png");
            uFileProvider = fakeSwarm.BuildUFileProvider();
            videoPath = tempDirectory.GetPath("video.mp4");
            videoProvider = new FileVideoProvider(
                encodingServiceMock.Object,
                ffMpegServiceMock.Object,
                ioServiceMock.Object,
                TestData.BuildSwarmFileDownloader(uFileProvider),
                TestData.BuildSwarmHlsService(fakeSwarm));
            workingDirectory = new WorkingDirectory(tempDirectory.GetPath("working"));
            workingDirectory.CreateDirectory();
            File.WriteAllText(thumbnailPath, "thumbnail");
            File.WriteAllText(videoPath, "video");

            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.IsAny<BasicUUri>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(() => TestData.BuildMp4VideoEncoding(
                    uFileProvider,
                    tempDirectory.GetPath("encodings", Guid.NewGuid().ToString()),
                    [(720, 1280)],
                    TimeSpan.FromSeconds(42)));
        }

        public void Dispose()
        {
            fakeSwarm.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Fact]
        public async Task EncodeVideoAsync_EncodesTheVideoAndTheThumbnailOfTheArgs()
        {
            // Setup.
            var projectDirectory = workingDirectory.GetProjectDirectory("video");
            var metadata = await ListFetchedVideoAsync(videoPath, thumbnailPath);

            var encodedVideo = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("encoded"),
                [(720, 1280)],
                TimeSpan.FromSeconds(42));
            var encodedThumbnail = await TestData.CreateThumbnailFileAsync(
                uFileProvider,
                tempDirectory.GetPath("encoded-thumbnail.png"),
                320,
                180);
            encodingServiceMock
                .Setup(e => e.EncodeVideoAsync(
                    metadata.VideoEncoding,
                    projectDirectory.EncodedDirectory,
                    It.IsAny<CancellationToken>(),
                    VideoType.Hls))
                .ReturnsAsync(encodedVideo);
            encodingServiceMock
                .Setup(e => e.EncodeThumbnailsAsync(
                    It.Is<BasicUUri>(u => u.OriginalUri == thumbnailPath),
                    projectDirectory.EncodedDirectory,
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync([encodedThumbnail]);

            // Action.
            var result = await videoProvider.EncodeVideoAsync(
                metadata,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Same(metadata, result.Metadata);
            Assert.Empty(result.SubtitleFiles);
            Assert.Equal([encodedThumbnail], result.ThumbnailFiles);
            Assert.Same(encodedVideo, result.VideoEncoding);
        }

        [Fact]
        public async Task DownloadVideoAsync_DownloadsTheFilesOnSwarmToEncodeThem()
        {
            // Setup.
            var projectDirectory = workingDirectory.GetProjectDirectory("video");
            var videoReference = await fakeSwarm.AddFileAsync([1, 2, 3], "video.mp4");
            var thumbnailReference = await fakeSwarm.AddFileAsync([4, 5], "thumbnail.png");
            var metadata = await ListFetchedVideoAsync($"bzz://{videoReference}", $"bzz://{thumbnailReference}");
            Assert.Empty(ffMpegServiceMock.Invocations);

            // Action.
            await videoProvider.DownloadVideoAsync(metadata, projectDirectory, TestContext.Current.CancellationToken);
            encodingServiceMock
                .Setup(e => e.EncodeThumbnailsAsync(
                    It.IsAny<BasicUUri>(), projectDirectory.EncodedDirectory, It.IsAny<CancellationToken>()))
                .ReturnsAsync([await TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath("encoded-thumbnail.png"))]);
            encodingServiceMock
                .Setup(e => e.EncodeVideoAsync(
                    It.IsAny<VideoEncodingBase>(), projectDirectory.EncodedDirectory, It.IsAny<CancellationToken>(), VideoType.Hls))
                .ReturnsAsync(metadata.VideoEncoding);
            await videoProvider.EncodeVideoAsync(metadata, projectDirectory, TestContext.Current.CancellationToken);

            // Assert.
            //FFmpeg reads the copies, the encoding of the video as the one of its thumbnail
            Assert.Equal(TimeSpan.FromSeconds(42), metadata.Duration);
            var readVideoUri = Assert.IsType<BasicUUri>(ffMpegServiceMock.Invocations
                .Single(i => i.Method.Name == nameof(IFFmpegService.DecodeVideoEncodingFromUUriAsync)).Arguments[0]);
            Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(readVideoUri.OriginalUri, TestContext.Current.CancellationToken));
            var readThumbnailUri = Assert.IsType<BasicUUri>(encodingServiceMock.Invocations
                .Single(i => i.Method.Name == nameof(IEncodingService.EncodeThumbnailsAsync)).Arguments[0]);
            Assert.Equal([4, 5], await File.ReadAllBytesAsync(readThumbnailUri.OriginalUri, TestContext.Current.CancellationToken));
            Assert.Equal(projectDirectory.SourceDirectory.DirPath, Path.GetDirectoryName(readVideoUri.OriginalUri));
        }

        [Fact]
        public async Task GetVideosMetadataAsync_AsksTheTextsTheArgsDoNotGive()
        {
            // Setup.
            //a blank answer is asked again
            ioServiceMock
                .SetupSequence(io => io.ReadLine(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns("")
                .Returns("  ")
                .Returns("My title")
                .Returns("My description");

            // Action.
            var result = await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoPath),
                TestContext.Current.CancellationToken);

            // Assert.
            var metadata = Assert.Single(result.VideosMetadata);
            Assert.Equal("My description", metadata.Description);
            Assert.Equal("My title", metadata.Title);
            ioServiceMock.Verify(
                io => io.ReadLine("Write the title of the video:", TestContext.Current.CancellationToken),
                Times.Exactly(3));
            ioServiceMock.Verify(
                io => io.ReadLine("Write the description of the video:", TestContext.Current.CancellationToken),
                Times.Once);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ListsTheFileWithTheTextsAndTheThumbnailOfTheArgsWithoutReadingIt()
        {
            // Setup.
            var source = new FileVideoSource(videoPath, "My title", "My description", thumbnailPath);

            // Action.
            var result = await videoProvider.GetVideosMetadataAsync(
                source,
                TestContext.Current.CancellationToken);

            // Assert.
            //the file is read when the import needs it
            var metadata = Assert.IsType<FileVideoMetadata>(Assert.Single(result.VideosMetadata));
            Assert.Equal([videoPath], metadata.AllSourceIds);
            Assert.Equal("My description", metadata.Description);
            Assert.False(metadata.IsDataFetched);
            Assert.Equal(thumbnailPath, metadata.ThumbnailUri?.OriginalUri);
            Assert.Equal("My title", metadata.Title);
            Assert.Empty(ffMpegServiceMock.Invocations);
            Assert.Empty(ioServiceMock.Invocations);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_OwnsNoPublishedVideo()
        {
            // Setup.
            //a file alone is not a collection: --remove-missing removes nothing
            var hasher = new Hasher();

            // Action.
            var result = await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoPath, "My title", "My description"),
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result.Owns(new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                videoProvider.PublishedSourceName,
                hasher.ComputeHash(tempDirectory.GetPath("another-video.mp4")).ToHex(),
                null,
                null)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("json")]
        [InlineData("devcon")]
        [InlineData("youtube")]
        public async Task GetVideosMetadataAsync_RecognizesNoPublishedVideoOfAnotherSource(string? sourceProviderName)
        {
            // Setup.
            //a json list with the path of the file as id publishes its video without a source name
            var hasher = new Hasher();
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                sourceProviderName,
                hasher.ComputeHash(videoPath).ToHex(),
                null,
                null);

            // Action.
            var result = await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoPath, "My title", "My description"),
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(Assert.Single(result.VideosMetadata).IsSourceOf(personalData, hasher));
        }

        [Fact]
        public async Task GetVideosMetadataAsync_RecognizesTheVideoItPublished()
        {
            // Setup.
            var hasher = new Hasher();
            var publishedMetadata = Assert.Single((await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoPath, "My title", "My description"),
                TestContext.Current.CancellationToken)).VideosMetadata);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                publishedMetadata.PublishedSourceName,
                publishedMetadata.BuildPublishedSourceIds(hasher, null).VideoId,
                null,
                null);

            // Action.
            var result = await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoPath, "My title", "My description"),
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal("file", personalData.SourceProviderName);
            Assert.True(Assert.Single(result.VideosMetadata).IsSourceOf(personalData, hasher));
        }

        [Theory]
        [InlineData("https://example.com/video.mp4", "https://example.com/video.mp4")]
        [InlineData("bzz://0000000000000000000000000000000000000000000000000000000000000001", "bzz://0000000000000000000000000000000000000000000000000000000000000001/")]
        public async Task GetVideosMetadataAsync_TakesAFileThatIsNotLocal(string videoUri, string expectedSourceId)
        {
            // Action.
            var result = await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoUri, "My title", "My description"),
                TestContext.Current.CancellationToken);

            // Assert.
            var metadata = Assert.Single(result.VideosMetadata);
            Assert.Equal(expectedSourceId, metadata.SourceId);
            Assert.Null(metadata.BuildPublishedSourceIds(new Hasher(), null).ChannelId);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_TakesAPathFromTheCurrentDirectory()
        {
            // Setup.
            //a file in the current directory: the temporary one can be on another disk, with no relative path to it
            var relativePath = Path.GetRandomFileName() + ".mp4";
            var absolutePath = Path.GetFullPath(relativePath);
            await File.WriteAllBytesAsync(absolutePath, [], TestContext.Current.CancellationToken);

            try
            {
                // Action.
                var result = await videoProvider.GetVideosMetadataAsync(
                    new FileVideoSource(relativePath, "My title", "My description"),
                    TestContext.Current.CancellationToken);

                // Assert.
                //the same video as with its absolute path
                Assert.Equal(absolutePath, Assert.Single(result.VideosMetadata).SourceId);
            }
            finally
            {
                File.Delete(absolutePath);
            }
        }

        [Fact]
        public async Task GetVideosMetadataAsync_StopsAskingWhenTheRunIsCanceled()
        {
            // Setup.
            //the question waits with the cancellation of the run, which stops the wait for its answer
            using var cancellationTokenSource = new CancellationTokenSource();
            ioServiceMock
                .Setup(io => io.ReadLine(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string _, CancellationToken cancellationToken) =>
                {
                    cancellationTokenSource.Cancel();
                    cancellationToken.ThrowIfCancellationRequested();
                    return "My title";
                });

            // Assert.
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => videoProvider.GetVideosMetadataAsync(new FileVideoSource(videoPath), cancellationTokenSource.Token));
            ioServiceMock.Verify(
                io => io.ReadLine("Write the description of the video:", It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Theory]
        [InlineData("bzz://video.mp4", null, "'bzz://video.mp4' is not a path, a url, or the address of a file on Swarm (bzz://REFERENCE[/PATH]).")]
        [InlineData("https://example.com/video.mp4", "bzz://1", "'bzz://1' is not a path, a url, or the address of a file on Swarm (bzz://REFERENCE[/PATH]).")]
        [InlineData("", null, "'' is not a path, a url, or the address of a file on Swarm (bzz://REFERENCE[/PATH]).")]
        [InlineData("/missing/video.mp4", null, "There is no file at '/missing/video.mp4'.")]
        [InlineData("https://example.com/video.mp4", "/missing/thumbnail.png", "There is no file at '/missing/thumbnail.png'.")]
        public async Task GetVideosMetadataAsync_ThrowsBeforeAskingTheTextsWithAWrongFile(
            string videoUri,
            string? thumbnailUri,
            string expectedMessage)
        {
            // Setup.
            var source = new FileVideoSource(videoUri, ThumbnailUri: thumbnailUri);

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(
                () => videoProvider.GetVideosMetadataAsync(source, TestContext.Current.CancellationToken));
            Assert.Equal(
                expectedMessage.Replace("/missing", Path.GetFullPath("/missing"), StringComparison.Ordinal).Replace('/', Path.DirectorySeparatorChar),
                exception.Message.Replace('/', Path.DirectorySeparatorChar));
            Assert.Empty(ioServiceMock.Invocations);
        }

        [Theory]
        [InlineData(null, "The input ended before the title of the video: give it with --title.")]
        [InlineData("My title", "The input ended before the description of the video: give it with --description.")]
        public async Task GetVideosMetadataAsync_ThrowsWhenTheInputEndsBeforeAText(string? title, string expectedMessage)
        {
            // Setup.
            //a mistake of the args: its message is meant for the user
            ioServiceMock.Setup(io => io.ReadLine(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns((string?)null);
            var source = new FileVideoSource(videoPath, title);

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(
                () => videoProvider.GetVideosMetadataAsync(source, TestContext.Current.CancellationToken));
            Assert.Equal(expectedMessage, exception.Message);
        }

        [Fact]
        public async Task TryGetSourceState_ChangesWithTheAudioRenditionOfAnHlsVideo()
        {
            // Setup.
            //the best stream of a local HLS video plays with an audio rendition: another file that FFmpeg reads
            var encoding = TestData.BuildHlsVideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("hls"),
                [(720, 1280)],
                withAudioRendition: true);
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.IsAny<BasicUUri>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(encoding);
            var metadata = await ListFetchedVideoAsync(videoPath);
            var state = videoProvider.TryGetSourceState(metadata);

            // Action.
            await File.AppendAllTextAsync(
                Assert.Single(encoding.Renditions).PlaylistFile.UUri.OriginalUri,
                "more",
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.NotNull(state);
            Assert.NotEqual(state, videoProvider.TryGetSourceState(metadata));
        }

        [Fact]
        public async Task TryGetSourceState_ChangesWithTheFileAndItsThumbnail()
        {
            // Setup.
            await File.WriteAllTextAsync(thumbnailPath, "thumbnail", TestContext.Current.CancellationToken);
            var metadata = await ListFetchedVideoAsync(videoPath, thumbnailPath);
            var sourceVideoPath = metadata.VideoEncoding.BestVariant.EntryFile.UUri.OriginalUri;
            List<string[]?> states =
            [
                videoProvider.TryGetSourceState(await ListFetchedVideoAsync(videoPath)),
                videoProvider.TryGetSourceState(metadata)
            ];
            Assert.Equal(states[1], videoProvider.TryGetSourceState(metadata));

            // Action.
            await File.AppendAllTextAsync(sourceVideoPath, "more", TestContext.Current.CancellationToken);
            states.Add(videoProvider.TryGetSourceState(metadata));
            await File.AppendAllTextAsync(thumbnailPath, "more", TestContext.Current.CancellationToken);
            states.Add(videoProvider.TryGetSourceState(metadata));

            // Assert.
            Assert.All(states, Assert.NotNull);
            Assert.Equal(states.Count, states.Select(state => string.Join('\n', state!)).Distinct().Count());
        }

        [Fact]
        public async Task TryGetSourceState_IsNullWhenTheAudioRenditionOfAnHlsVideoIsOnline()
        {
            // Setup.
            //the stream is a local file, the audio it plays with is not: it can change with no sign of it
            var localEncoding = TestData.BuildHlsVideoEncoding(uFileProvider, tempDirectory.GetPath("hls"), [(720, 1280)]);
            var localVariant = Assert.IsType<HlsVideoVariant>(localEncoding.BestVariant);
            FileBase[] audioFiles = new[] { "playlist.m3u8", "0.ts" }
                .Select(name => new FileBase(
                    10,
                    name,
                    uFileProvider.BuildNewUFile(
                        new BasicUUri($"https://example.com/audio/{name}", UUriKind.OnlineAbsolute)),
                    null))
                .ToArray();
            var audioRendition = new HlsRendition(audioFiles[0], [audioFiles[1]], HlsRenditionType.Audio, "audio", null);
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.IsAny<BasicUUri>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(new HlsVideoEncoding(
                    localEncoding.Duration,
                    localEncoding.EncodingDirectoryPath,
                    localEncoding.MasterFile,
                    [
                        new HlsVideoVariant(
                            localVariant.EntryFile,
                            localVariant.MediaFiles.ToArray(),
                            localVariant.Height,
                            localVariant.Width,
                            localVariant.Codecs,
                            audioRendition)
                    ],
                    [],
                    [audioRendition],
                    []));
            var metadata = await ListFetchedVideoAsync(videoPath);

            // Assert.
            Assert.Null(videoProvider.TryGetSourceState(metadata));
        }

        [Fact]
        public async Task TryGetSourceState_IsTheAddressOfAFileOnSwarm()
        {
            // Setup.
            //known before the file is downloaded: a run goes on from the work on it without downloading it again
            var videoUri = $"bzz://{TestData.BuildReference(1)}/video.mp4";

            // Action.
            var state = videoProvider.TryGetSourceState(await ListFetchedVideoAsync(videoUri));

            // Assert.
            Assert.Equal([$"video: {videoUri}", "thumbnail: from the video"], state!);
        }

        // Helpers.
        /// <summary>
        /// List the video of the file with its texts, and fetch its data as the import does
        /// </summary>
        private async Task<FileVideoMetadata> ListFetchedVideoAsync(string videoUri, string? thumbnailUri = null)
        {
            ioServiceMock.Setup(io => io.ReadLine(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns("My text");
            var metadata = Assert.IsType<FileVideoMetadata>(Assert.Single((await videoProvider.GetVideosMetadataAsync(
                new FileVideoSource(videoUri, ThumbnailUri: thumbnailUri),
                TestContext.Current.CancellationToken)).VideosMetadata));
            await metadata.TryFetchMetadataAsync(ioServiceMock.Object, TestContext.Current.CancellationToken);
            return metadata;
        }
    }
}
