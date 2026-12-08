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
using Etherna.Sdk.Users.Index.Clients;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Video = Etherna.VideoImporter.Models.Domain.Video;

namespace Etherna.VideoImporter.Services
{
    public sealed class MigrationServiceTest : IDisposable
    {
        // Consts.
        private const string Description = "My description";
        private const string SourceId = "source-id";
        private const string Title = "My title";

        // Fields.
        private readonly FakeSwarm fakeSwarm = new();
        private readonly Hasher hasher = new();
        private readonly MigrationService migrationService;
        private readonly TestVideoMetadata sourceMetadata;
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider;

        // Constructor and dispose.
        public MigrationServiceTest()
        {
            uFileProvider = fakeSwarm.BuildUFileProvider();
            migrationService = new MigrationService(
                fakeSwarm.ClientMock.Object,
                hasher,
                new HlsService(uFileProvider),
                uFileProvider);
            sourceMetadata = BuildSourceMetadata(Title);
        }

        public void Dispose()
        {
            fakeSwarm.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Theory]
        [InlineData("0.1.0")]
        [InlineData("0.2.9")]
        [InlineData("0.3.0")]
        [InlineData("0.3.10")]
        [InlineData("0.3.10.0")]
        public void DecideOperation_ImportsAllWhenTheClientVersionIsOlderThanTheCurrentManifestFormat(
            string clientVersion)
        {
            // Setup.
            //metadata are equal: the version alone requires the full import
            var indexedVideo = BuildIndexedVideo(clientVersion, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.ImportAll, result);
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        public void DecideOperation_ImportsAllWhenTheClientVersionIsMissing(string clientVersion)
        {
            // Setup.
            var indexedVideo = BuildIndexedVideo(clientVersion, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.ImportAll, result);
        }

        [Fact]
        public void DecideOperation_ImportsAllWithoutPersonalData()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo("index-id", null, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.ImportAll, result);
        }

        [Theory]
        [InlineData("0.3.11")]
        [InlineData("0.3.11.0")]
        [InlineData("0.4.0.0")]
        [InlineData("1.0.0")]
        public void DecideOperation_SkipsWhenTheMetadataAreEqual(string clientVersion)
        {
            // Setup.
            var indexedVideo = BuildIndexedVideo(clientVersion, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.Skip, result);
        }

        [Fact]
        public void DecideOperation_ThrowsWithANullIndexedVideo()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => migrationService.DecideOperation(null!, sourceMetadata));
        }

        [Theory]
        [InlineData("Another title", Description)]
        [InlineData(Title, "Another description")]
        public void DecideOperation_UpdatesTheManifestWhenTheMetadataAreChanged(string title, string description)
        {
            // Setup.
            var indexedVideo = BuildIndexedVideo("0.4.0.0", title, description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.UpdateManifest, result);
        }

        [Fact]
        public async Task DownloadSubtitleFileAsync_DownloadsTheSubtitleWithItsSwarmReference()
        {
            // Setup.
            var (video, publishedManifest) = await UploadVideoAsync(isHls: true);
            var uploadedSubtitles = video.SubtitleFiles.ToArray();
            var subtitlesDirectory = new WorkingDirectory(tempDirectory.GetPath("download"))
                .NewProjectDirectory().EncodedDirectory.SubtitlesDir;

            // Action.
            List<SubtitleFile> result = [];
            foreach (var (captionSourceUri, captionSource) in publishedManifest.Manifest!.CaptionSources)
                result.Add(await migrationService.DownloadSubtitleFileAsync(
                    publishedManifest.Reference,
                    captionSourceUri,
                    captionSource,
                    subtitlesDirectory));

            // Assert.
            Assert.Equal(uploadedSubtitles.Select(s => s.ByteSize), result.Select(s => s.ByteSize));
            Assert.Equal(uploadedSubtitles.Select(s => s.FileName), result.Select(s => s.FileName));
            Assert.Equal(
                uploadedSubtitles.Select(s => (s.Label, s.LanguageCode)),
                result.Select(s => (s.Label, s.LanguageCode)));
            Assert.Equal(uploadedSubtitles.Select(s => s.SwarmReference), result.Select(s => s.SwarmReference));

            //the files are in the given directory, the one of the project: no file is left elsewhere
            Assert.All(
                result,
                s => Assert.Equal(subtitlesDirectory.DirPath, Path.GetDirectoryName(s.UUri.OriginalUri)));
        }

        [Fact]
        public async Task DownloadThumbnailFile_DownloadsTheThumbnailWithItsSwarmHash()
        {
            // Setup.
            var (video, publishedManifest) = await UploadVideoAsync(isHls: true);
            var uploadedThumbnails = video.ThumbnailFiles.ToArray();

            // Action.
            List<ThumbnailFile> result = [];
            foreach (var (thumbnailUri, _) in publishedManifest.Manifest!.Thumbnail!.Sources)
                result.Add(await migrationService.DownloadThumbnailFile(publishedManifest.Reference, thumbnailUri));

            // Assert.
            Assert.Equal(uploadedThumbnails.Select(t => t.Blurhash), result.Select(t => t.Blurhash));
            Assert.Equal(uploadedThumbnails.Select(t => t.ByteSize), result.Select(t => t.ByteSize));
            Assert.Equal(uploadedThumbnails.Select(t => t.FileName), result.Select(t => t.FileName));
            Assert.Equal(
                uploadedThumbnails.Select(t => (t.Width, t.Height)),
                result.Select(t => (t.Width, t.Height)));
            Assert.Equal(uploadedThumbnails.Select(t => t.SwarmReference), result.Select(t => t.SwarmReference));
        }

        [Fact]
        public async Task DownloadVideoEncodingFromManifestAsync_DownloadsAnHlsEncodingWithTheReferencesOfItsFiles()
        {
            // Setup.
            var (video, publishedManifest) = await UploadVideoAsync(isHls: true);
            var uploadedEncoding = video.VideoEncoding;

            // Action.
            var result = await migrationService.DownloadVideoEncodingFromManifestAsync(
                publishedManifest.Reference,
                publishedManifest.Manifest!);

            // Assert.
            var encoding = Assert.IsType<HlsVideoEncoding>(result);
            Assert.Equal(uploadedEncoding.Duration, encoding.Duration);
            Assert.NotNull(encoding.MasterFile);
            Assert.Equal(uploadedEncoding.MasterFile!.ByteSize, encoding.MasterFile.ByteSize);
            Assert.Equal(uploadedEncoding.MasterFile.SwarmReference, encoding.MasterFile.SwarmReference);

            Assert.Equal(
                uploadedEncoding.Variants.Select(v => (v.Height, v.Width, v.TotalByteSize)),
                encoding.Variants.Select(v => (v.Height, v.Width, v.TotalByteSize)));
            Assert.Equal(
                uploadedEncoding.Variants.Select(v => v.EntryFile.SwarmReference),
                encoding.Variants.Select(v => v.EntryFile.SwarmReference));
            Assert.Equal(
                uploadedEncoding.Variants.Cast<HlsVideoVariant>()
                    .SelectMany(v => v.HlsSegmentFiles)
                    .Select(s => s.SwarmReference),
                encoding.Variants.Cast<HlsVideoVariant>()
                    .SelectMany(v => v.HlsSegmentFiles)
                    .Select(s => s.SwarmReference));
        }

        [Fact]
        public async Task DownloadVideoEncodingFromManifestAsync_DownloadsAnMp4EncodingWithTheReferencesOfItsFiles()
        {
            // Setup.
            var (video, publishedManifest) = await UploadVideoAsync(isHls: false);
            var uploadedEncoding = video.VideoEncoding;

            // Action.
            var result = await migrationService.DownloadVideoEncodingFromManifestAsync(
                publishedManifest.Reference,
                publishedManifest.Manifest!);

            // Assert.
            var encoding = Assert.IsType<Mp4VideoEncoding>(result);
            Assert.Equal(uploadedEncoding.Duration, encoding.Duration);
            Assert.Equal(
                uploadedEncoding.Variants.Select(v => (v.Height, v.TotalByteSize)),
                encoding.Variants.Select(v => (v.Height, v.TotalByteSize)));
            Assert.Equal(
                uploadedEncoding.Variants.Select(v => v.EntryFile.SwarmReference),
                encoding.Variants.Select(v => v.EntryFile.SwarmReference));
        }

        [Fact]
        public async Task DownloadVideoEncodingFromManifestAsync_ThrowsWhenTheSourcesMixDifferentEncodings()
        {
            // Setup.
            var manifest = BuildManifest(VideoType.Hls, VideoType.Mp4);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => migrationService.DownloadVideoEncodingFromManifestAsync(TestData.BuildReference(1), manifest));
            Assert.Equal("Inconsistent encoding", exception.Message);
        }

        [Fact]
        public async Task DownloadVideoEncodingFromManifestAsync_ThrowsWithANullManifest()
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => migrationService.DownloadVideoEncodingFromManifestAsync(TestData.BuildReference(1), null!));
        }

        [Fact]
        public async Task DownloadVideoEncodingFromManifestAsync_ThrowsWithAnUnsupportedEncoding()
        {
            // Setup.
            var manifest = BuildManifest(VideoType.Dash);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => migrationService.DownloadVideoEncodingFromManifestAsync(TestData.BuildReference(1), manifest));
            Assert.Equal("Unsupported encoding", exception.Message);
        }

        [Fact]
        public async Task DownloadVideoEncodingFromManifestAsync_ThrowsWithoutVideoSources()
        {
            // Setup.
            var manifest = BuildManifest();

            // Assert.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => migrationService.DownloadVideoEncodingFromManifestAsync(TestData.BuildReference(1), manifest));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MigratedVideo_IsPublishedAgainWithTheSameFilesAndTheNewMetadata(bool isHls)
        {
            // Setup.
            var (_, publishedManifest) = await UploadVideoAsync(isHls);
            var manifest = publishedManifest.Manifest!;
            var contentChunksCount = fakeSwarm.UploadedChunkHashes.Count;

            List<SubtitleFile> subtitles = [];
            foreach (var (captionSourceUri, captionSource) in manifest.CaptionSources)
                subtitles.Add(await migrationService.DownloadSubtitleFileAsync(
                    publishedManifest.Reference,
                    captionSourceUri,
                    captionSource,
                    new WorkingDirectory(tempDirectory.GetPath("download"))
                        .NewProjectDirectory().EncodedDirectory.SubtitlesDir));
            List<ThumbnailFile> thumbnails = [];
            foreach (var (thumbnailUri, _) in manifest.Thumbnail!.Sources)
                thumbnails.Add(await migrationService.DownloadThumbnailFile(publishedManifest.Reference, thumbnailUri));
            var videoEncoding = await migrationService.DownloadVideoEncodingFromManifestAsync(
                publishedManifest.Reference,
                manifest);
            var migratedVideo = new Video(
                BuildSourceMetadata("New title"),
                subtitles.ToArray(),
                thumbnails.ToArray(),
                videoEncoding);

            // Action.
            var newPublishedManifest = await UploadVideoAsync(migratedVideo, FakeSwarm.BoughtBatchId);

            // Assert.
            var newManifest = newPublishedManifest.Manifest;
            Assert.NotNull(newManifest);
            Assert.NotEqual(publishedManifest.Reference, newPublishedManifest.Reference);
            Assert.Equal("New title", newManifest.Title);

            //the new manifest lists the files already on swarm, at the same paths
            Assert.Equal(
                manifest.VideoSources.Select(s => s.Uri.ToString()),
                newManifest.VideoSources.Select(s => s.Uri.ToString()));
            Assert.Equal(
                manifest.VideoSources.Select(s => s.Metadata),
                newManifest.VideoSources.Select(s => s.Metadata));
            Assert.Equal(manifest.Thumbnail, newManifest.Thumbnail);
            Assert.Equal(
                manifest.CaptionSources.Select(s => s.Uri.ToString()),
                newManifest.CaptionSources.Select(s => s.Uri.ToString()));
            Assert.Equal(
                manifest.CaptionSources.Select(s => s.Source),
                newManifest.CaptionSources.Select(s => s.Source));

            //only the chunks of the new manifest are uploaded
            Assert.InRange(fakeSwarm.UploadedChunkHashes.Count - contentChunksCount, 1, contentChunksCount - 1);
        }

        // Helpers.
        private TestVideoMetadata BuildSourceMetadata(string title) =>
            new(Mock.Of<IVideoProvider>(), SourceId, title, Description, TimeSpan.FromSeconds(10));

        private async Task<SubtitleFile> CreateSubtitleFileAsync(
            string filePath,
            string label,
            string languageCode,
            string text)
        {
            await File.WriteAllTextAsync(filePath, $"WEBVTT\n\n00:00.000 --> 00:02.000\n{text}\n");
            return await SubtitleFile.BuildNewAsync(
                uFileProvider.BuildNewUFile(new BasicUUri(filePath, UUriKind.LocalAbsolute)),
                label,
                languageCode);
        }

        private async Task<(Video Video, PublishedVideoManifest PublishedManifest)> UploadVideoAsync(bool isHls)
        {
            var sourceDirectoryPath = tempDirectory.GetPath("source");
            Directory.CreateDirectory(sourceDirectoryPath);

            //few files: every read of a file resolves its address on the node again
            VideoEncodingBase videoEncoding = isHls ?
                TestData.BuildHlsVideoEncoding(
                    uFileProvider,
                    Path.Combine(sourceDirectoryPath, "video"),
                    [(360, 640)],
                    TimeSpan.FromSeconds(10),
                    segmentsByVariant: 1) :
                TestData.BuildMp4VideoEncoding(
                    uFileProvider,
                    Path.Combine(sourceDirectoryPath, "video"),
                    [(360, 640)],
                    TimeSpan.FromSeconds(10));
            var video = new Video(
                sourceMetadata,
                [
                    await CreateSubtitleFileAsync(Path.Combine(sourceDirectoryPath, "0.vtt"), "English", "en", "Hello"),
                    await CreateSubtitleFileAsync(Path.Combine(sourceDirectoryPath, "1.vtt"), "Italiano", "it", "Buongiorno")
                ],
                [
                    await TestData.CreateThumbnailFileAsync(
                        uFileProvider,
                        Path.Combine(sourceDirectoryPath, "27.jpg"),
                        48,
                        27),
                    await TestData.CreateThumbnailFileAsync(
                        uFileProvider,
                        Path.Combine(sourceDirectoryPath, "54.jpg"),
                        96,
                        54)
                ],
                videoEncoding);

            return (video, await UploadVideoAsync(video, null));
        }

        private async Task<PublishedVideoManifest> UploadVideoAsync(Video video, PostageBatchId? batchId)
        {
            var appVersionServiceMock = new Mock<IAppVersionService>();
            appVersionServiceMock.SetupGet(s => s.CurrentVersion).Returns(new Version(0, 4, 0, 0));
            var chunkService = new ChunkService();
            var ethernaIndexClientMock = new Mock<IEthernaUserIndexClient>();
            ethernaIndexClientMock
                .Setup(c => c.PublishNewVideoAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<PostageBatchId?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync("index-id");
            var videoManifestService = new VideoManifestService(chunkService);

            var videoUploaderService = new VideoUploaderService(
                appVersionServiceMock.Object,
                chunkService,
                ethernaIndexClientMock.Object,
                fakeSwarm.GatewayServiceMock.Object,
                hasher,
                Mock.Of<IIoService>(),
                Microsoft.Extensions.Options.Options.Create(
                    new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true }),
                TimeProvider.System,
                videoManifestService);
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                TestData.OwnerAddress.ToString(),
                new WorkingDirectory(tempDirectory.GetPath("upload")).NewProjectDirectory(),
                batchId);

            return await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                fakeSwarm.ChunkStore);
        }

        private IndexedVideo BuildIndexedVideo(string clientVersion, string title, string description) =>
            TestData.BuildIndexedVideo(
                "index-id",
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    clientVersion,
                    "test-source",
                    hasher.ComputeHash(SourceId).ToHex()),
                title,
                description,
                TestData.BuildReference(1));

        private static VideoManifest BuildManifest(params VideoType[] videoSourceTypes) =>
            new(
                16f / 9,
                new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
                Description,
                TimeSpan.FromSeconds(10),
                Title,
                TestData.OwnerAddress,
                null,
                videoSourceTypes.Select((type, i) => new VideoManifestVideoSource(
                    $"source-{i}",
                    type,
                    "720p",
                    100,
                    [],
                    TestData.BuildReference(100 + i))),
                null,
                []);
    }
}
