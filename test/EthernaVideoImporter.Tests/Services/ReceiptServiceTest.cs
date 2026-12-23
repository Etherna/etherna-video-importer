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
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.Receipts;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class ReceiptServiceTest : IDisposable
    {
        // Consts.
        private static readonly string[] SourceState = ["video: my-video", "thumbnail: from the video"];

        // Fields.
        private readonly ChunkService chunkService = new();
        private readonly Mock<IEncodingService> encodingServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly ProjectDirectory projectDirectory;
        private readonly ReceiptService receiptService;
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();
        private readonly VideoUploaderServiceOptions uploaderOptions = new();
        private readonly TestVideoMetadata videoMetadata = new(
            Mock.Of<IVideoProvider>(),
            "my-id",
            "My title",
            "My description",
            TimeSpan.FromSeconds(12));
        private readonly VideoUploaderService videoUploaderService;

        // Constructor and dispose.
        public ReceiptServiceTest()
        {
            projectDirectory = new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video");
            encodingServiceMock.Setup(e => e.GetVideoEncodingSettings()).Returns(["-preset", "medium"]);
            receiptService = new ReceiptService(encodingServiceMock.Object, ioServiceMock.Object, uFileProvider, uploaderOptions);
            videoUploaderService = new VideoUploaderService(
                Mock.Of<IAppVersionService>(),
                chunkService,
                Mock.Of<IEthernaUserIndexClient>(),
                Mock.Of<IGatewayService>(),
                new Hasher(),
                ioServiceMock.Object,
                uploaderOptions,
                receiptService,
                TimeProvider.System,
                new VideoManifestService(chunkService),
                new VideoMappingService(new HlsService(uFileProvider), uFileProvider));
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task CompleteContentChunksAsync_DeletesTheEncodedVideo()
        {
            // Setup.
            var video = await EncodeVideoAsync();
            await receiptService.CompleteEncodingAsync(video, SourceState, projectDirectory);
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Action.
            await receiptService.CompleteContentChunksAsync(video, SourceState, projectDirectory);

            // Assert.
            Assert.False(projectDirectory.EncodedDirectory.VideoDir.Exists());
            Assert.False(File.Exists(projectDirectory.EncodedDirectory.ReceiptPath));
            Assert.NotEmpty(Directory.GetFiles(projectDirectory.ChunksDirectory.ContentDir.DirPath));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CompleteContentChunksAsync_GivesAVideoThatPublishesTheSameManifest(bool withOtherStreams)
        {
            // Setup.
            var video = await EncodeVideoAsync(withOtherStreams);
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            var manifestReference = await CreateManifestAsync(video);

            // Action.
            await receiptService.CompleteContentChunksAsync(video, SourceState, projectDirectory);
            var result = await receiptService.TryGetVideoInChunksAsync(videoMetadata, SourceState, projectDirectory);

            // Assert.
            //with the audio rendition, the thumbnails and the subtitles, though the encoded video is deleted
            Assert.NotNull(result);
            Assert.NotSame(video, result);
            Assert.Same(videoMetadata, result.Metadata);
            var encoding = Assert.IsType<HlsVideoEncoding>(result.VideoEncoding);
            var audioRendition = encoding.Renditions.First();
            Assert.All(
                encoding.Variants.Cast<HlsVideoVariant>(),
                variant => Assert.Same(audioRendition, variant.AudioRendition));
            Assert.Equal(video.VideoEncoding.TotalByteSize, result.VideoEncoding.TotalByteSize);

            //and with the streams that an encoding of the importer doesn't have, as their master playlist tells them
            var videoEncoding = Assert.IsType<HlsVideoEncoding>(video.VideoEncoding);
            Assert.Equal(
                videoEncoding.Renditions.Select(r => (r.Type, r.Name, r.Language, r.PlaylistFile.FileName)),
                encoding.Renditions.Select(r => (r.Type, r.Name, r.Language, r.PlaylistFile.FileName)));
            Assert.Equal(videoEncoding.AudioVariants.Select(v => v.Codecs), encoding.AudioVariants.Select(v => v.Codecs));
            Assert.Equal(videoEncoding.IFramePlaylists.Count, encoding.IFramePlaylists.Count);
            Assert.Equal(withOtherStreams ? 1 : 0, encoding.IFramePlaylists.Count);
            Assert.Equal(manifestReference, await CreateManifestAsync(result));
        }

        [Fact]
        public async Task CompleteEncodingAsync_DeletesWhatTheImporterWroteToEncodeTheVideo()
        {
            // Setup.
            var video = await EncodeVideoAsync();
            await WriteDownloadAsync();

            // Action.
            await receiptService.CompleteEncodingAsync(video, SourceState, projectDirectory);

            // Assert.
            Assert.False(projectDirectory.SourceDirectory.Exists());
            Assert.True(projectDirectory.EncodedDirectory.VideoDir.Exists());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task CompleteEncodingAsync_GivesAVideoWithTheSameFiles(bool withOtherStreams)
        {
            // Setup.
            var video = await EncodeVideoAsync(withOtherStreams);

            // Action.
            await receiptService.CompleteEncodingAsync(video, SourceState, projectDirectory);
            var result = await receiptService.TryGetEncodedVideoAsync(videoMetadata, SourceState, projectDirectory);

            // Assert.
            //its files are not in chunks yet, and their chunks are the ones of the video just encoded
            Assert.NotNull(result);
            await videoUploaderService.CreateContentChunksAsync(
                result,
                projectDirectory,
                TestContext.Current.CancellationToken);
            var resultManifestReference = await CreateManifestAsync(result);
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            Assert.Equal(await CreateManifestAsync(video), resultManifestReference);
        }

        [Fact]
        public async Task TryGetDownloadAsync_GivesTheReceiptAlsoOnceTheFileIsDeleted()
        {
            // Setup.
            var receiptBeforeDownload = await receiptService.TryGetDownloadAsync(projectDirectory);
            await WriteDownloadAsync();

            // Action.
            //the encoding completes
            await receiptService.CompleteEncodingAsync(await EncodeVideoAsync(), SourceState, projectDirectory);
            var result = await receiptService.TryGetDownloadAsync(projectDirectory);

            // Assert.
            Assert.Null(receiptBeforeDownload);
            Assert.False(projectDirectory.SourceDirectory.Exists());
            Assert.NotNull(result);
            Assert.Equal("dQw4w9WgXcQ", result.YoutubeId);
            Assert.Equal((720, 30), (result.VideoMaxHeight, result.VideoFramerate));
            var subtitleTrack = Assert.Single(result.SubtitleTracks);
            Assert.Equal(("en", "English"), (subtitleTrack.LanguageCode, subtitleTrack.LanguageName));
        }

        [Theory]
        [InlineData("subtitles/playlist.m3u8")]
        [InlineData("subtitles/0.vtt")]
        [InlineData("720p/iframes.m3u8")]
        public async Task TryGetEncodedVideoAsync_WantsTheFilesOfEveryStream(string missingFile)
        {
            // Setup.
            //the streams that an encoding of the importer doesn't have are of the video as the others
            var video = await EncodeVideoAsync(withOtherStreams: true);
            await receiptService.CompleteEncodingAsync(video, SourceState, projectDirectory);
            File.Delete(Path.Combine([projectDirectory.EncodedDirectory.VideoDir.DirPath, .. missingFile.Split('/')]));

            // Action.
            var result = await receiptService.TryGetEncodedVideoAsync(videoMetadata, SourceState, projectDirectory);

            // Assert.
            Assert.Null(result);
        }

        [Theory]
        [InlineData("no change", true)]
        [InlineData("another compaction level", true)] //it changes the chunks of the files, not the files
        [InlineData("another source", false)]
        [InlineData("a source without a state", false)]
        [InlineData("other encoding settings", false)]
        [InlineData("a missing file", false)]
        [InlineData("a truncated file", false)]
        [InlineData("a receipt that can't be read", false)]
        public async Task TryGetEncodedVideoAsync_GivesOnlyTheEncodingThatTheRunWouldMake(string change, bool isGiven)
        {
            // Setup.
            var video = await EncodeVideoAsync();
            await receiptService.CompleteEncodingAsync(video, SourceState, projectDirectory);
            var segmentPath = Path.Combine(projectDirectory.EncodedDirectory.VideoDir.DirPath, "audio", "1.m4s");
            var sourceState = SourceState;
            switch (change)
            {
                case "another compaction level": uploaderOptions.CompactLevel = 0; break;
                case "another source": sourceState = ["video: another", SourceState[1]]; break;
                case "a source without a state": sourceState = null; break;
                case "other encoding settings": ChangeEncodingSettings(); break;
                case "a missing file": File.Delete(segmentPath); break;
                case "a truncated file": await File.WriteAllTextAsync(segmentPath, "", TestContext.Current.CancellationToken); break;
                case "a receipt that can't be read":
                    await File.WriteAllTextAsync(
                        projectDirectory.EncodedDirectory.ReceiptPath,
                        "{\"origin\":[]}",
                        TestContext.Current.CancellationToken);
                    break;
            }

            // Action.
            var result = await receiptService.TryGetEncodedVideoAsync(videoMetadata, sourceState, projectDirectory);

            // Assert.
            //without its receipt, the run makes another encoding in its place
            Assert.Equal(isGiven, result is not null);
            Assert.Equal(isGiven, File.Exists(projectDirectory.EncodedDirectory.ReceiptPath));
        }

        [Theory]
        [InlineData("no change", true)]
        [InlineData("another compaction level", false)]
        [InlineData("another source", false)]
        [InlineData("a source without a state", false)]
        [InlineData("other encoding settings", false)]
        [InlineData("a missing chunk", false)]
        [InlineData("a missing thumbnail", false)]
        [InlineData("a receipt that can't be read", false)]
        public async Task TryGetVideoInChunksAsync_GivesOnlyTheChunksThatTheRunWouldMake(string change, bool isGiven)
        {
            // Setup.
            var video = await EncodeVideoAsync();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await receiptService.CompleteContentChunksAsync(video, SourceState, projectDirectory);
            var sourceState = SourceState;
            switch (change)
            {
                case "another compaction level": uploaderOptions.CompactLevel = 0; break;
                case "another source": sourceState = ["video: another", SourceState[1]]; break;
                case "a source without a state": sourceState = null; break;
                case "other encoding settings": ChangeEncodingSettings(); break;
                case "a missing chunk":
                    File.Delete(Directory.GetFiles(projectDirectory.ChunksDirectory.ContentDir.DirPath)[0]);
                    break;
                case "a missing thumbnail":
                    File.Delete(Directory.GetFiles(projectDirectory.EncodedDirectory.ThumbnailDir.DirPath)[0]);
                    break;
                case "a receipt that can't be read":
                    await File.WriteAllTextAsync(
                        projectDirectory.ChunksDirectory.ReceiptPath,
                        "not a json",
                        TestContext.Current.CancellationToken);
                    break;
            }

            // Action.
            var result = await receiptService.TryGetVideoInChunksAsync(videoMetadata, sourceState, projectDirectory);

            // Assert.
            //the chunks that are not taken are deleted: the run makes other ones
            Assert.Equal(isGiven, result is not null);
            Assert.Equal(isGiven, projectDirectory.ChunksDirectory.Exists());
        }

        [Fact]
        public async Task TryGetVideoInChunksAsync_DeletesWhatAnInterruptedRunDidNot()
        {
            // Setup.
            //a run stopped right after the receipt of the chunks
            var video = await EncodeVideoAsync();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await receiptService.CompleteContentChunksAsync(video, SourceState, projectDirectory);
            var chunksReceipt = await File.ReadAllTextAsync(
                projectDirectory.ChunksDirectory.ReceiptPath,
                TestContext.Current.CancellationToken);
            await receiptService.CompleteEncodingAsync(await EncodeVideoAsync(), SourceState, projectDirectory);
            await WriteDownloadAsync();

            // Action.
            var result = await receiptService.TryGetVideoInChunksAsync(videoMetadata, SourceState, projectDirectory);

            // Assert.
            Assert.NotNull(result);
            Assert.Equal(
                chunksReceipt,
                await File.ReadAllTextAsync(
                    projectDirectory.ChunksDirectory.ReceiptPath,
                    TestContext.Current.CancellationToken));
            Assert.False(projectDirectory.EncodedDirectory.VideoDir.Exists());
            Assert.False(File.Exists(projectDirectory.EncodedDirectory.ReceiptPath));
            Assert.False(projectDirectory.SourceDirectory.Exists());
        }

        [Fact]
        public async Task CompleteContentChunksAsync_LeavesNoReceiptOfASourceWithoutAState()
        {
            // Setup.
            var video = await EncodeVideoAsync();
            await receiptService.CompleteEncodingAsync(video, null, projectDirectory);
            var hasEncodingReceipt = File.Exists(projectDirectory.EncodedDirectory.ReceiptPath);
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Action.
            await receiptService.CompleteContentChunksAsync(video, null, projectDirectory);

            // Assert.
            //the files of the steps before are deleted all the same
            Assert.False(hasEncodingReceipt);
            Assert.False(File.Exists(projectDirectory.ChunksDirectory.ReceiptPath));
            Assert.False(projectDirectory.EncodedDirectory.VideoDir.Exists());
        }

        // Helpers.
        private void ChangeEncodingSettings() =>
            encodingServiceMock.Setup(e => e.GetVideoEncodingSettings()).Returns(["-preset", "slow"]);

        /// <summary>
        /// Create the manifest of a video: two manifests with the same reference are the same, byte by byte
        /// </summary>
        private async Task<SwarmReference> CreateManifestAsync(SourceVideo video)
        {
            var manifest = new VideoMappingService(new HlsService(uFileProvider), uFileProvider).BuildVideoManifest(
                video,
                TestData.OwnerAddress,
                new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero));
            return await new VideoManifestService(chunkService).CreateVideoManifestChunksAsync(
                manifest,
                tempDirectory.GetPath($"manifest-{Guid.NewGuid()}"));
        }

        /// <summary>
        /// Write an encoded video in its directory, as the encoding does
        /// </summary>
        private async Task<SourceVideo> EncodeVideoAsync(bool withOtherStreams = false)
        {
            var subtitlePath = Path.Combine(
                projectDirectory.EncodedDirectory.SubtitlesDir.CreateDirectory().FullName,
                "0.vtt");
            await File.WriteAllTextAsync(subtitlePath, "WEBVTT", TestContext.Current.CancellationToken);
            var thumbnailsPath = projectDirectory.EncodedDirectory.ThumbnailDir.CreateDirectory().FullName;

            return new SourceVideo(
                videoMetadata,
                [
                    await SubtitleFile.BuildNewAsync(
                        uFileProvider.BuildNewUFile(new BasicUUri(subtitlePath, UUriKind.Local)),
                        "English",
                        "en")
                ],
                [
                    await TestData.CreateThumbnailFileAsync(uFileProvider, Path.Combine(thumbnailsPath, "27.jpg"), 48, 27),
                    await TestData.CreateThumbnailFileAsync(uFileProvider, Path.Combine(thumbnailsPath, "54.jpg"), 96, 54)
                ],
                TestData.BuildHlsVideoEncoding(
                    uFileProvider,
                    projectDirectory.EncodedDirectory.VideoDir.DirPath,
                    [(720, 1280), (360, 640)],
                    TimeSpan.FromMilliseconds(12_345),
                    withAudioRendition: true,
                    withOtherStreams: withOtherStreams));
        }

        private async Task WriteDownloadAsync()
        {
            var sourceDirectoryPath = projectDirectory.SourceDirectory.CreateDirectory().FullName;
            await File.WriteAllTextAsync(
                Path.Combine(sourceDirectoryPath, "video.mp4"),
                "content",
                TestContext.Current.CancellationToken);
            await receiptService.CompleteDownloadAsync(
                new DownloadReceiptDto
                {
                    HasAutogeneratedSubtitles = false,
                    SubtitleTracks =
                    [
                        new SubtitleTrackDto { IsAutoGenerated = false, LanguageCode = "en", LanguageName = "English" }
                    ],
                    VideoFileName = "video.mp4",
                    VideoFramerate = 30,
                    VideoMaxHeight = 720,
                    YoutubeId = "dQw4w9WgXcQ"
                },
                projectDirectory);
        }
    }
}
