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

using Etherna.Authentication.Native;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    //the uploader writes its retries on the console
    [Collection(ConsoleCollection.Name)]
    public sealed class VideoUploaderServiceTest : IDisposable
    {
        // Consts.
        private static readonly PostageBatchId BoughtBatchId = PostageBatchId.FromString(new string('b', 64));
        private static readonly Version CurrentVersion = new(0, 4, 0, 0);
        private const string NewIndexId = "new-index-id";
        private static readonly string OwnerAddress = TestData.OwnerAddress.ToString();
        private const string PublishedSourceName = "test-published-source";
        private const string SourceId = "source-id";

        // Fields.
        private readonly Mock<IAppVersionService> appVersionServiceMock = new();
        private readonly ChunkService chunkService = new();
        private readonly Mock<IEthernaUserIndexClient> ethernaIndexClientMock = new();
        private readonly Mock<IGatewayService> gatewayServiceMock = new();
        private readonly Hasher hasher = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly ProjectDirectory projectDirectory;
        private readonly List<(int Depth, BzzValue Amount)> purchasedBatches = [];
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();
        private readonly List<(SwarmChunk[] Chunks, PostageBatchId BatchId)> uploadedChunkBatches = [];
        private readonly VideoManifestService videoManifestService;
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor and dispose.
        public VideoUploaderServiceTest()
        {
            projectDirectory = new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video");
            videoManifestService = new VideoManifestService(chunkService);

            appVersionServiceMock.SetupGet(s => s.CurrentVersion).Returns(CurrentVersion);
            ethernaIndexClientMock
                .Setup(c => c.PublishNewVideoAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<PostageBatchId?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(NewIndexId);
            gatewayServiceMock
                .Setup(g => g.BuyPostageBatchAsync(
                    It.IsAny<BzzValue>(),
                    It.IsAny<int>(),
                    It.IsAny<string?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<ulong?>(),
                    It.IsAny<XDaiValue?>(),
                    It.IsAny<Action?>(),
                    It.IsAny<Action<PostageBatchId>?>(),
                    It.IsAny<Action?>(),
                    It.IsAny<Action?>(),
                    It.IsAny<CancellationToken>()))
                .Returns((
                    BzzValue amount,
                    int depth,
                    string? _,
                    bool? _,
                    ulong? _,
                    XDaiValue? _,
                    Action? onWaitingBatchCreation,
                    Action<PostageBatchId>? onBatchCreated,
                    Action? onWaitingBatchUsable,
                    Action? onBatchUsable,
                    CancellationToken _) =>
                {
                    purchasedBatches.Add((depth, amount));
                    onWaitingBatchCreation?.Invoke();
                    onBatchCreated?.Invoke(BoughtBatchId);
                    onWaitingBatchUsable?.Invoke();
                    onBatchUsable?.Invoke();
                    return Task.FromResult((BoughtBatchId, EthTxHash.Zero));
                });
            gatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .Returns((SwarmChunk[] chunks, PostageBatchId batchId, CancellationToken _) =>
                {
                    uploadedChunkBatches.Add((chunks, batchId));
                    return Task.CompletedTask;
                });
            gatewayServiceMock
                .Setup(g => g.CreatePinAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            gatewayServiceMock
                .Setup(g => g.GetChainStateAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChainState(1, 1, BzzValue.FromPlurDecimal(24000), BzzValue.FromInt32(0), 12));
            videoProviderMock.SetupGet(p => p.PublishedSourceName).Returns(PublishedSourceName);
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, false)]
        [InlineData(false, true, true)] //in dry mode the gateway pins nothing, and answers as when it doesn't find it
        public async Task FundPinningAsync_WritesWhetherTheVideoIsPinned(bool isVideoFound, bool isDryMode, bool isFunded)
        {
            // Setup.
            var manifestReference = TestData.BuildReference(1);
            gatewayServiceMock
                .Setup(g => g.CreatePinAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(isVideoFound);
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(isDryMode);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await videoUploaderService.FundPinningAsync(manifestReference);

            // Assert.
            //a video not found is an answer: it is not tried again
            gatewayServiceMock.Verify(
                g => g.CreatePinAsync(manifestReference, null, It.IsAny<CancellationToken>()),
                Times.Once);
            ioServiceMock.Verify(io => io.WriteLine("Funded video pinning"), isFunded ? Times.Once : Times.Never);
            ioServiceMock.Verify(
                io => io.WriteErrorLine("Error funding video pinning: the video was not found"),
                isFunded ? Times.Never : Times.Once);
        }

        [Theory]
        [InlineData(ConsoleKey.Y)]
        [InlineData(ConsoleKey.Enter)]
        public async Task UploadVideoAsync_BuysTheBatchWhenTheUserConfirms(ConsoleKey confirmKey)
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var options = new VideoUploaderServiceOptions();
            ioServiceMock.Setup(io => io.ReadKey()).Returns(new ConsoleKeyInfo('\0', confirmKey, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(options);

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Single(purchasedBatches);
            Assert.False(options.AcceptPurchaseOfAllBatches);
            ioServiceMock.Verify(io => io.ReadKey(), Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_AsksAgainAfterAnInvalidSelection()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            ioServiceMock.SetupSequence(io => io.ReadKey())
                .Returns(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, false))
                .Returns(new ConsoleKeyInfo('y', ConsoleKey.Y, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions());

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Single(purchasedBatches);
            ioServiceMock.Verify(io => io.ReadKey(), Times.Exactly(2));
            ioServiceMock.Verify(io => io.WriteLine("Invalid selection"), Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_BuysABatchWithTheRequiredDepthAndTheAmountOfTheTtl()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var ttl = TimeSpan.FromDays(30);
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions
            {
                AcceptPurchaseOfAllBatches = true,
                TtlPostageStamp = ttl
            });

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var (depth, amount) = Assert.Single(purchasedBatches);
            Assert.Equal(PostageBatch.CalculateAmount(BzzValue.FromPlurDecimal(24000), ttl), amount);
            Assert.InRange(depth, PostageBatch.MinDepth, PostageBatch.MaxDepth);
            ioServiceMock.Verify(io => io.ReadKey(), Times.Never);
        }

        [Fact]
        public async Task UploadVideoAsync_BuysABatchWithRoomForTheChunksOfTheFiles()
        {
            // Setup.
            //100 chunks in the same bucket, as their hashes start with the same 16 bits: the batch needs 128 slots a
            //bucket, while the few chunks of the manifest need far less. In dry mode nothing reads their content
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(video, projectDirectory);
            for (var i = 0; i < 100; i++)
                await File.WriteAllTextAsync(
                    Path.Combine(
                        projectDirectory.ChunksDirectory.ContentDir.DirPath,
                        TestData.BuildReference(i) + LocalDirectoryChunkStore.CacFileExtension),
                    "",
                    TestContext.Current.CancellationToken);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory);

            // Assert.
            Assert.Equal(PostageBatch.BucketDepth + 7, Assert.Single(purchasedBatches).Depth);
        }

        [Fact]
        public async Task UploadVideoAsync_ConfirmsEveryNextPurchaseWhenTheUserAcceptsAll()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var options = new VideoUploaderServiceOptions();
            ioServiceMock.Setup(io => io.ReadKey()).Returns(new ConsoleKeyInfo('a', ConsoleKey.A, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(options);

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Single(purchasedBatches);
            Assert.True(options.AcceptPurchaseOfAllBatches);
        }

        [Fact]
        public async Task UploadVideoAsync_CreatesAManifestWithTheAspectRatioOfItsThumbnails()
        {
            // Setup.
            //a 16:9 video with 4:3 thumbnails, as the one a json list can give
            var video = await BuildHlsVideoAsync(thumbnails: await BuildThumbnailsAsync((48, 36), (96, 72)));
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            var manifest = publishedManifest.Manifest;
            Assert.NotNull(manifest);
            Assert.NotNull(manifest.Thumbnail);
            Assert.Equal(16f / 9, manifest.AspectRatio);
            Assert.Equal(4f / 3, manifest.Thumbnail.AspectRatio);
        }

        [Fact]
        public async Task UploadVideoAsync_CreatesAManifestWithTheDurationOfTheEncoding()
        {
            // Setup.
            //the source declares a duration that is not the one of the encoded video
            var metadata = new TestVideoMetadata(
                videoProviderMock.Object,
                SourceId,
                "My title",
                "My description",
                TimeSpan.FromSeconds(99));
            var video = await BuildHlsVideoAsync(metadata: metadata);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            Assert.Equal(TimeSpan.FromSeconds(12), video.VideoEncoding.Duration);
            Assert.Equal(TimeSpan.FromSeconds(12), publishedManifest.Manifest?.Duration);
        }

        [Fact]
        public async Task UploadVideoAsync_CreatesAManifestWithTheVideoData()
        {
            // Setup.
            var video = await BuildHlsVideoAsync(withSubtitles: true);
            var videoUploaderService = BuildVideoUploaderService();
            var startDateTime = GetCurrentManifestDateTime();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            var manifest = publishedManifest.Manifest;
            Assert.NotNull(manifest);

            //a new video is created now, and never updated
            Assert.InRange(manifest.CreatedAt, startDateTime, GetCurrentManifestDateTime());
            Assert.Null(manifest.UpdatedAt);

            Assert.Equal(video.AspectRatio, manifest.AspectRatio);
            Assert.Equal("My description", manifest.Description);
            Assert.Equal(TimeSpan.FromSeconds(12), manifest.Duration);
            Assert.Equal(TestData.OwnerAddress, manifest.OwnerEthAddress);
            Assert.Equal("My title", manifest.Title);

            Assert.Equal(
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    "0.4.0.0",
                    PublishedSourceName,
                    hasher.ComputeHash(SourceId).ToHex(),
                    null,
                    null),
                manifest.PersonalData);

            Assert.Equal(
                [
                    "sources/hls/master.m3u8",
                    "sources/hls/360p/playlist.m3u8",
                    "sources/hls/720p/playlist.m3u8"
                ],
                manifest.VideoSources.Select(s => s.Uri.ToString()));
            Assert.All(manifest.VideoSources, s => Assert.Equal(VideoType.Hls, s.Metadata.VideoType));
            Assert.Equal([null, "360p", "720p"], manifest.VideoSources.Select(s => s.Metadata.Quality));
            Assert.Equal(
                [0, .. video.VideoEncoding.Variants.Select(v => v.TotalByteSize)],
                manifest.VideoSources.Select(s => s.Metadata.TotalSourceSize));

            Assert.NotNull(manifest.Thumbnail);
            Assert.Equal(video.ThumbnailAspectRatio, manifest.Thumbnail.AspectRatio);
            Assert.Equal(video.ThumbnailBlurhash, manifest.Thumbnail.Blurhash);
            Assert.Equal([48, 96], manifest.Thumbnail.Sources.Select(s => s.Metadata.Width));

            var (_, captionSource) = Assert.Single(manifest.CaptionSources);
            Assert.Equal("English", captionSource.Label);
            Assert.Equal("en", captionSource.LanguageCode);
        }

        [Fact]
        public async Task UploadVideoAsync_DoesNotBuyABatchWhenOneIsGiven()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var givenBatchId = PostageBatchId.FromString(new string('a', 64));
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await videoUploaderService.CreateContentChunksAsync(video, projectDirectory);
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                givenBatchId);

            // Assert.
            Assert.Empty(purchasedBatches);
            Assert.NotEmpty(uploadedChunkBatches);
            Assert.All(uploadedChunkBatches, b => Assert.Equal(givenBatchId, b.BatchId));
            ethernaIndexClientMock.Verify(
                c => c.PublishNewVideoAsync(
                    video.EthernaPermalinkReference!.Value,
                    givenBatchId,
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_DoesNotChunkAgainTheFilesAlreadyOnSwarm()
        {
            // Setup.
            var video = await BuildHlsVideoAsync(withAudioRendition: true);
            var allFiles = GetAllFiles(video).ToArray();
            for (var i = 0; i < allFiles.Length; i++)
                allFiles[i].SwarmReference = TestData.BuildReference(1000 + i);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //only the chunks of the new manifest are created and uploaded
            Assert.Equal(
                Enumerable.Range(1000, allFiles.Length).Select(TestData.BuildReference),
                allFiles.Select(f => f.SwarmReference!.Value));

            var uploadedHashes = uploadedChunkBatches.SelectMany(b => b.Chunks).Select(c => c.Hash).ToHashSet();
            Assert.DoesNotContain(uploadedHashes, h => allFiles.Any(f => f.SwarmReference!.Value.Hash == h));
            Assert.Contains(video.EthernaPermalinkReference!.Value.Hash, uploadedHashes);
        }

        [Fact]
        public async Task UploadVideoAsync_DoesNotFailWhenTheDownloadFundingFails()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock
                .Setup(g => g.FundResourceDownloadAsync(It.IsAny<SwarmReference>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("gateway unavailable"));
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, true);

            // Assert.
            Assert.Equal(NewIndexId, video.EthernaIndexId);
            ioServiceMock.Verify(io => io.WriteErrorLine("Error funding public download"), Times.Once);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task UploadVideoAsync_FundsPinningAndDownloadOnlyWhenRequired(bool fundPinning, bool fundDownload)
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, fundPinning, fundDownload);

            // Assert.
            var manifestReference = video.EthernaPermalinkReference!.Value;
            gatewayServiceMock.Verify(
                g => g.CreatePinAsync(manifestReference, null, It.IsAny<CancellationToken>()),
                fundPinning ? Times.Once : Times.Never);
            gatewayServiceMock.Verify(
                g => g.FundResourceDownloadAsync(manifestReference, It.IsAny<CancellationToken>()),
                fundDownload ? Times.Once : Times.Never);
        }

        [Fact]
        public async Task UploadVideoAsync_KeepsTheFirstCreationDateOfTheVideo()
        {
            // Setup.
            var firstCreatedAt = new DateTimeOffset(2023, 6, 15, 10, 30, 0, TimeSpan.Zero);
            var video = await BuildHlsVideoAsync();
            video.EthernaIndexId = "existing-index-id";
            video.FirstCreatedAt = firstCreatedAt;
            var videoUploaderService = BuildVideoUploaderService();
            var startDateTime = GetCurrentManifestDateTime();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //the new manifest is an update: created when the video was the first time, and updated now
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            var manifest = publishedManifest.Manifest;
            Assert.NotNull(manifest);

            Assert.Equal(firstCreatedAt, manifest.CreatedAt);
            Assert.NotNull(manifest.UpdatedAt);
            Assert.InRange(manifest.UpdatedAt.Value, startDateTime, GetCurrentManifestDateTime());
        }

        [Fact]
        public async Task UploadVideoAsync_PublishesANewVideoOnTheIndex()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Equal(NewIndexId, video.EthernaIndexId);
            ethernaIndexClientMock.Verify(
                c => c.PublishNewVideoAsync(
                    video.EthernaPermalinkReference!.Value,
                    BoughtBatchId,
                    It.IsAny<CancellationToken>()),
                Times.Once);
            ethernaIndexClientMock.Verify(
                c => c.UpdateVideoManifestAsync(
                    It.IsAny<string>(),
                    It.IsAny<SwarmReference>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task UploadVideoAsync_PublishesTheAudioRenditionAsASourceOfTheManifest()
        {
            // Setup.
            var video = await BuildHlsVideoAsync(withAudioRendition: true);
            var audioRendition = Assert.Single(Assert.IsType<HlsVideoEncoding>(video.VideoEncoding).AudioRenditions);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //the files of the rendition are uploaded with the ones of the variants
            Assert.All(
                audioRendition.MediaFiles.Prepend(audioRendition.PlaylistFile),
                f => Assert.NotNull(f.SwarmReference));
            await VerifyAllChunksUploadedAsync();

            //its playlist is a source after the variants, without quality: the Dapp plays it as audio only
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            var manifest = publishedManifest.Manifest;
            Assert.NotNull(manifest);
            Assert.Equal(
                [
                    "sources/hls/master.m3u8",
                    "sources/hls/360p/playlist.m3u8",
                    "sources/hls/720p/playlist.m3u8",
                    "sources/hls/audio/playlist.m3u8"
                ],
                manifest.VideoSources.Select(s => s.Uri.ToString()));
            var audioSource = manifest.VideoSources.Last();
            Assert.Equal(VideoType.Hls, audioSource.Metadata.VideoType);
            Assert.Null(audioSource.Metadata.Quality);
            Assert.Equal(audioRendition.TotalByteSize, audioSource.Metadata.TotalSourceSize);
        }

        [Fact]
        public async Task UploadVideoAsync_PropagatesAnUploadFailureThatIsNotRetriable()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ArgumentException("not a network failure"));
            var videoUploaderService = BuildVideoUploaderService();

            // Assert.
            await Assert.ThrowsAsync<ArgumentException>(
                () => UploadAsync(videoUploaderService, video, true, true));
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_RetriesTheChunksUploadAfterATransientFailure()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var attempts = 0;
            gatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .Returns((SwarmChunk[] chunks, PostageBatchId batchId, CancellationToken _) =>
                {
                    if (attempts++ == 0)
                        return Task.FromException(new TimeoutException("the node did not answer"));

                    uploadedChunkBatches.Add((chunks, batchId));
                    return Task.CompletedTask;
                });
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Equal(2, attempts);
            await VerifyAllChunksUploadedAsync();
            Assert.Equal(NewIndexId, video.EthernaIndexId);
            ioServiceMock.Verify(io => io.WriteErrorLine("Error uploading chunks"), Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_RetriesThePinningAfterAFailure()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock
                .SetupSequence(g => g.CreatePinAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("gateway unavailable"))
                .ReturnsAsync(true);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, true, false);

            // Assert.
            gatewayServiceMock.Verify(
                g => g.CreatePinAsync(
                    video.EthernaPermalinkReference!.Value,
                    null,
                    It.IsAny<CancellationToken>()),
                Times.Exactly(2));
            ioServiceMock.Verify(io => io.WriteLine("Funded video pinning"), Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_SetsTheSwarmReferenceOfEveryFile()
        {
            // Setup.
            var video = await BuildHlsVideoAsync(withSubtitles: true);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var allFiles = GetAllFiles(video).ToArray();
            Assert.Equal(10, allFiles.Length); //master, 2 playlists with 2 segments each, 2 thumbnails, 1 subtitle
            Assert.All(allFiles, f => Assert.NotNull(f.SwarmReference));
            Assert.NotNull(video.EthernaPermalinkReference);
        }

        [Fact]
        public async Task UploadVideoAsync_SkipsUploadAndIndexInDryRun()
        {
            // Setup.
            //--dry puts the gateway service in dry mode, and the index writes read it from the options
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions
            {
                AcceptPurchaseOfAllBatches = true,
                IsDryRun = true
            });

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Empty(uploadedChunkBatches);
            Assert.Equal("0000000", video.EthernaIndexId);
            Assert.NotNull(video.EthernaPermalinkReference);
            VerifyNotPublished();
        }

        [Theory]
        [InlineData(nameof(IGatewayService.ChunksBulkUploadAsync))]
        [InlineData(nameof(IGatewayService.CreatePinAsync))]
        [InlineData(nameof(IGatewayService.FundResourceDownloadAsync))]
        public async Task UploadVideoAsync_StopsWithoutRetryAtTheEndOfTheSession(string failingCall)
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            switch (failingCall)
            {
                case nameof(IGatewayService.ChunksBulkUploadAsync):
                    gatewayServiceMock
                        .Setup(g => g.ChunksBulkUploadAsync(
                            It.IsAny<SwarmChunk[]>(),
                            It.IsAny<PostageBatchId>(),
                            It.IsAny<CancellationToken>()))
                        .ThrowsAsync(sessionEndedException);
                    break;
                case nameof(IGatewayService.CreatePinAsync):
                    gatewayServiceMock
                        .Setup(g => g.CreatePinAsync(
                            It.IsAny<SwarmReference>(),
                            It.IsAny<RedundancyLevel?>(),
                            It.IsAny<CancellationToken>()))
                        .ThrowsAsync(sessionEndedException);
                    break;
                default:
                    gatewayServiceMock
                        .Setup(g => g.FundResourceDownloadAsync(It.IsAny<SwarmReference>(), It.IsAny<CancellationToken>()))
                        .ThrowsAsync(sessionEndedException);
                    break;
            }
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            var exception = await Record.ExceptionAsync(
                () => UploadAsync(videoUploaderService, video, true, true));

            // Assert.
            //no request of the user can succeed until a new sign in
            Assert.Same(sessionEndedException, exception);
            Assert.Single(gatewayServiceMock.Invocations, i => i.Method.Name == failingCall);
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_ThrowsWhenTheUserDeniesThePurchase()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            ioServiceMock.Setup(io => io.ReadKey()).Returns(new ConsoleKeyInfo('n', ConsoleKey.N, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions());

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => UploadAsync(videoUploaderService, video, true, true));
            Assert.Equal("Batch purchase denied", exception.Message);
            Assert.Empty(purchasedBatches);
            Assert.Empty(uploadedChunkBatches);
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_ThrowsWhenTheChunksUploadKeepsFailing()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("gateway unavailable"));
            var videoUploaderService = BuildVideoUploaderService();

            // Assert.
            await Assert.ThrowsAnyAsync<Exception>(
                () => UploadAsync(videoUploaderService, video, true, true));
            gatewayServiceMock.Verify(
                g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()),
                Times.Exactly(10)); //the attempts in a row before the upload fails
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_ThrowsWithANullVideo()
        {
            // Setup.
            var videoUploaderService = BuildVideoUploaderService();

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => videoUploaderService.UploadVideoAsync(null!, false, false, false, OwnerAddress, projectDirectory));
        }

        [Fact]
        public async Task UploadVideoAsync_UpdatesTheManifestOfAVideoAlreadyOnTheIndex()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            video.EthernaIndexId = "existing-index-id";
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Equal("existing-index-id", video.EthernaIndexId);
            ethernaIndexClientMock.Verify(
                c => c.UpdateVideoManifestAsync(
                    "existing-index-id",
                    video.EthernaPermalinkReference!.Value,
                    It.IsAny<CancellationToken>()),
                Times.Once);
            ethernaIndexClientMock.Verify(
                c => c.PublishNewVideoAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<PostageBatchId?>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task UploadVideoAsync_UploadsEveryChunkWithTheBoughtBatch()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            await VerifyAllChunksUploadedAsync();
            Assert.All(uploadedChunkBatches, b => Assert.Equal(BoughtBatchId, b.BatchId));
            Assert.All(
                uploadedChunkBatches,
                b => Assert.InRange(b.Chunks.Length, 1, VideoUploaderService.ChunkBatchMaxSize));
        }

        [Fact]
        public async Task UploadVideoAsync_UploadsNoChunkOfTheManifestThatAnUploadBeforeLeft()
        {
            // Setup.
            //an upload that fails, then another one of the same chunks with a new title
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();
            await UploadAsync(videoUploaderService, video, false, false);
            var firstManifestReference = video.EthernaPermalinkReference!.Value;
            uploadedChunkBatches.Clear();
            var renamedVideo = new SourceVideo(
                new TestVideoMetadata(
                    videoProviderMock.Object,
                    SourceId,
                    "New title",
                    "My description",
                    TimeSpan.FromSeconds(12)),
                [],
                video.ThumbnailFiles.ToArray(),
                video.VideoEncoding);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                renamedVideo,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory);

            // Assert.
            await VerifyAllChunksUploadedAsync();
            Assert.NotEqual(firstManifestReference, renamedVideo.EthernaPermalinkReference);
            Assert.DoesNotContain(
                uploadedChunkBatches.SelectMany(b => b.Chunks),
                c => c.Hash == firstManifestReference.Hash);
        }

        [Fact]
        public async Task UploadVideoAsync_UploadsNoChunkThatAnUploadBeforeLeft()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var leftChunkReference = await chunkService.WriteDataChunksAsync(
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ContentDir.CreateDirectory().FullName),
                "left by a run before"u8.ToArray(),
                cancellationToken: TestContext.Current.CancellationToken);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //the batch is bought for the chunks of the video alone
            await VerifyAllChunksUploadedAsync();
            Assert.DoesNotContain(
                uploadedChunkBatches.SelectMany(b => b.Chunks),
                c => c.Hash == leftChunkReference.Hash);
        }

        [Fact]
        public async Task UploadVideoAsync_UploadsNoChunkWithTheGatewayInDryMode()
        {
            // Setup.
            //the gateway in dry mode alone, without the option of the index: the chunks follow the gateway
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Empty(uploadedChunkBatches);
        }

        [Fact]
        public async Task UploadVideoAsync_UploadsAnMp4Video()
        {
            // Setup.
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                projectDirectory.EncodedDirectory.VideoDir.DirPath,
                [(360, 640), (720, 1280)]);
            var video = new SourceVideo(BuildMetadata(), [], await BuildThumbnailsAsync((48, 27), (96, 54)), videoEncoding);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            Assert.NotNull(publishedManifest.Manifest);
            Assert.Equal(
                ["sources/mp4/360.mp4", "sources/mp4/720.mp4"],
                publishedManifest.Manifest.VideoSources.Select(s => s.Uri.ToString()));
            Assert.All(
                publishedManifest.Manifest.VideoSources,
                s => Assert.Equal(VideoType.Mp4, s.Metadata.VideoType));
            await VerifyAllChunksUploadedAsync();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task UploadVideoAsync_WritesOnlyTheManifestOfAVideoRebuiltFromItsPublishedOne(bool isHls)
        {
            // Setup.
            //a video published on a node, then rebuilt from its manifest, as the update of a manifest does
            using var fakeSwarm = new FakeSwarm();
            var swarmUFileProvider = fakeSwarm.BuildUFileProvider();
            var videoMappingService = new VideoMappingService(new HlsService(swarmUFileProvider), swarmUFileProvider);
            var videoUploaderService = new VideoUploaderService(
                appVersionServiceMock.Object,
                chunkService,
                ethernaIndexClientMock.Object,
                fakeSwarm.GatewayServiceMock.Object,
                hasher,
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(
                    new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true }),
                TimeProvider.System,
                videoManifestService,
                videoMappingService);

            var hlsVideo = await BuildHlsVideoAsync(withSubtitles: true, segmentsByVariant: 1);
            var video = isHls ?
                hlsVideo :
                new SourceVideo(
                    BuildMetadata(),
                    hlsVideo.SubtitleFiles.ToArray(),
                    hlsVideo.ThumbnailFiles.ToArray(),
                    TestData.BuildMp4VideoEncoding(uFileProvider, tempDirectory.GetPath("mp4"), [(360, 640)]));
            await UploadAsync(videoUploaderService, video, false, false);
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                fakeSwarm.ChunkStore);
            var manifest = publishedManifest.Manifest!;
            var contentChunksCount = fakeSwarm.UploadedChunkHashes.Count;

            var publishedVideo = await videoMappingService.BuildVideoAsync(publishedManifest, fakeSwarm.ChunkStore);
            var rebuiltVideo = new SourceVideo(
                new TestVideoMetadata(
                    videoProviderMock.Object,
                    SourceId,
                    "New title",
                    "My description",
                    TimeSpan.FromSeconds(12)),
                publishedVideo.SubtitleFiles.ToArray(),
                publishedVideo.ThumbnailFiles.ToArray(),
                publishedVideo.VideoEncoding);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                rebuiltVideo,
                true,
                false,
                false,
                OwnerAddress,
                new WorkingDirectory(tempDirectory.GetPath("update")).GetProjectDirectory("video"),
                FakeSwarm.BoughtBatchId);

            // Assert.
            var newPublishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                rebuiltVideo.EthernaPermalinkReference!.Value,
                fakeSwarm.ChunkStore);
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

        [Fact]
        public async Task UploadVideoAsync_WritesTheDaysOfTheTimeLeftWhenItIsADayOrMore()
        {
            // Setup.
            //more chunks than a batch: the progress is written before the batches after the first one
            var video = await BuildHlsVideoAsync(segmentsByVariant: 300);

            //each batch takes a month
            var timeProvider = new FakeTimeProvider();
            gatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => timeProvider.Advance(TimeSpan.FromDays(30)))
                .Returns(Task.CompletedTask);
            var videoUploaderService = BuildVideoUploaderService(timeProvider: timeProvider);

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            ioServiceMock.Verify(
                io => io.WriteProgress(It.IsRegex(@"^Uploading chunks .+\. ETA: \d+d \d{2}:\d{2}:\d{2}$")),
                Times.AtLeastOnce);
        }

        [Fact]
        public async Task UploadVideoAsync_WritesTheSourceVideoIdTheMetadataBuildsFromTheIndexedOne()
        {
            // Setup.
            var metadata = new TestVideoMetadata(
                videoProviderMock.Object,
                SourceId,
                "My title",
                "My description",
                TimeSpan.FromSeconds(12),
                buildSourceVideoIdHandler: indexedId => $"built-from:{indexedId}");
            var video = await BuildHlsVideoAsync(metadata: metadata);
            video.EthernaIndexId = "existing-index-id";
            video.IndexedSourceVideoId = "indexed-source-video-id";
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath));
            Assert.Equal(
                "built-from:indexed-source-video-id",
                publishedManifest.Manifest?.PersonalData?.SourceVideoId);
        }

        // Helpers.
        private async Task<SourceVideo> BuildHlsVideoAsync(
            bool withSubtitles = false,
            VideoMetadataBase? metadata = null,
            int segmentsByVariant = 2,
            ThumbnailFile[]? thumbnails = null,
            bool withAudioRendition = false)
        {
            var videoEncoding = TestData.BuildHlsVideoEncoding(
                uFileProvider,
                projectDirectory.EncodedDirectory.VideoDir.DirPath,
                [(360, 640), (720, 1280)],
                segmentsByVariant: segmentsByVariant,
                withAudioRendition: withAudioRendition);

            SubtitleFile[] subtitles = [];
            if (withSubtitles)
            {
                var subtitlesDirectory = projectDirectory.EncodedDirectory.SubtitlesDir.CreateDirectory();
                var subtitleFilePath = Path.Combine(subtitlesDirectory.FullName, "0.vtt");
                await File.WriteAllTextAsync(subtitleFilePath, "WEBVTT\n\n00:00.000 --> 00:02.000\nHello\n");
                subtitles =
                [
                    await SubtitleFile.BuildNewAsync(
                        uFileProvider.BuildNewUFile(new BasicUUri(subtitleFilePath, UUriKind.LocalAbsolute)),
                        "English",
                        "en")
                ];
            }

            return new SourceVideo(
                metadata ?? BuildMetadata(),
                subtitles,
                thumbnails ?? await BuildThumbnailsAsync((48, 27), (96, 54)),
                videoEncoding);
        }

        private TestVideoMetadata BuildMetadata() =>
            new(videoProviderMock.Object, SourceId, "My title", "My description", TimeSpan.FromSeconds(12));

        private async Task<ThumbnailFile[]> BuildThumbnailsAsync(params (int Width, int Height)[] sizes)
        {
            var thumbnailsDirectory = projectDirectory.EncodedDirectory.ThumbnailDir.CreateDirectory();

            List<ThumbnailFile> thumbnails = [];
            foreach (var (width, height) in sizes)
                thumbnails.Add(await TestData.CreateThumbnailFileAsync(
                    uFileProvider,
                    Path.Combine(thumbnailsDirectory.FullName, $"{height}.jpg"),
                    width,
                    height));
            return thumbnails.ToArray();
        }

        private VideoUploaderService BuildVideoUploaderService(
            VideoUploaderServiceOptions? options = null,
            TimeProvider? timeProvider = null) =>
            new(
                appVersionServiceMock.Object,
                chunkService,
                ethernaIndexClientMock.Object,
                gatewayServiceMock.Object,
                hasher,
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(
                    options ?? new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true }),
                timeProvider ?? TimeProvider.System,
                videoManifestService,
                new VideoMappingService(new HlsService(uFileProvider), uFileProvider));

        private static IEnumerable<FileBase> GetAllFiles(SourceVideo video)
        {
            if (video.VideoEncoding.MasterFile is not null)
                yield return video.VideoEncoding.MasterFile;
            foreach (var variant in video.VideoEncoding.Variants)
            {
                yield return variant.EntryFile;
                if (variant is HlsVideoVariant hlsVariant)
                    foreach (var mediaFile in hlsVariant.MediaFiles)
                        yield return mediaFile;
            }
            if (video.VideoEncoding is HlsVideoEncoding hlsEncoding)
                foreach (var audioRendition in hlsEncoding.AudioRenditions)
                {
                    yield return audioRendition.PlaylistFile;
                    foreach (var mediaFile in audioRendition.MediaFiles)
                        yield return mediaFile;
                }
            foreach (var thumbnail in video.ThumbnailFiles)
                yield return thumbnail;
            foreach (var subtitle in video.SubtitleFiles)
                yield return subtitle;
        }

        /// <summary>
        /// Get the current date as a manifest writes it, with the precision of the second
        /// </summary>
        private static DateTimeOffset GetCurrentManifestDateTime() =>
            DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        /// <summary>
        /// Upload a video with the chunks of its files
        /// </summary>
        private async Task UploadAsync(
            VideoUploaderService videoUploaderService,
            SourceVideo video,
            bool fundPinning,
            bool fundDownload)
        {
            await videoUploaderService.CreateContentChunksAsync(video, projectDirectory);
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                fundPinning,
                fundDownload,
                OwnerAddress,
                projectDirectory);
        }

        private async Task VerifyAllChunksUploadedAsync()
        {
            var createdHashes = (await new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ContentDir.DirPath)
                    .GetAllHashesAsync())
                .Concat(await new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath)
                    .GetAllHashesAsync());
            var uploadedHashes = uploadedChunkBatches.SelectMany(b => b.Chunks).Select(c => c.Hash).ToArray();

            Assert.NotEmpty(uploadedHashes);
            Assert.Equal(uploadedHashes.Length, uploadedHashes.Distinct().Count());
            Assert.Equal(createdHashes.Order(), uploadedHashes.Order());
        }

        private void VerifyNotPublished()
        {
            ethernaIndexClientMock.Verify(
                c => c.PublishNewVideoAsync(
                    It.IsAny<SwarmReference>(),
                    It.IsAny<PostageBatchId?>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
            ethernaIndexClientMock.Verify(
                c => c.UpdateVideoManifestAsync(
                    It.IsAny<string>(),
                    It.IsAny<SwarmReference>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }
}
