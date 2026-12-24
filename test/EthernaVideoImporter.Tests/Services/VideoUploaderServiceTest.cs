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
using Etherna.SwarmSdk.Exceptions;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Hashing.Postage;
using Etherna.SwarmSdk.Manifest;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.Receipts;
using Etherna.VideoImporter.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class VideoUploaderServiceTest : IDisposable
    {
        // Consts.
        private static readonly PostageBatchId BoughtBatchId = PostageBatchId.FromString(new string('b', 64));
        private static readonly Version CurrentVersion = new(0, 4, 0, 0);
        private static readonly PostageBatchId KeptBatchId = PostageBatchId.FromString(new string('a', 64));
        private const string NewIndexId = "new-index-id";
        private static readonly string OwnerAddress = TestData.OwnerAddress.ToString();
        private const string PublishedSourceName = "test-published-source";
        private const string SourceId = "source-id";

        // Fields.
        private readonly Mock<IAppVersionService> appVersionServiceMock = new();
        private readonly ChunkService chunkService = new();
        private readonly List<(PostageBatchId BatchId, int Depth)> dilutedBatches = [];
        private readonly Mock<IEthernaUserIndexClient> ethernaIndexClientMock = new();
        private readonly Mock<IGatewayService> gatewayServiceMock = new();
        private readonly Hasher hasher = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly ProjectDirectory projectDirectory;
        private readonly List<(int Depth, BzzValue Amount)> purchasedBatches = [];
        private readonly ReceiptService receiptService;
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();
        private readonly List<(SwarmChunk[] Chunks, PostageBatchId BatchId)> uploadedChunkBatches = [];
        private readonly VideoManifestService videoManifestService;
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor and dispose.
        public VideoUploaderServiceTest()
        {
            projectDirectory = new WorkingDirectory(tempDirectory.DirPath).GetProjectDirectory("video");
            receiptService = new ReceiptService(
                Mock.Of<IEncodingService>(),
                ioServiceMock.Object,
                uFileProvider,
                new VideoUploaderServiceOptions());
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
            SetupPostageBatchBuckets(new uint[PostageBuckets.BucketsSize], 20);
            videoProviderMock.SetupGet(p => p.PublishedSourceName).Returns(PublishedSourceName);
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Theory]
        [InlineData(0, false)]
        [InlineData(1, true)]
        [InlineData(ushort.MaxValue, true)]
        public async Task CreateContentChunksAsync_CompactsEveryFileUnlessTheLevelIsZero(int compactLevel, bool isCompacted)
        {
            // Setup.
            var video = await BuildHlsVideoAsync(withSubtitles: true, withAudioRendition: true, withOtherStreams: true);
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions
            {
                CompactLevel = (ushort)compactLevel
            });

            // Action.
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //a compacted chunk is encrypted, and the reference of a file holds the key of its root chunk
            Assert.All(GetAllFiles(video), f => Assert.Equal(isCompacted, f.SwarmReference!.Value.IsEncrypted));
        }

        [Fact]
        public async Task CreateContentChunksAsync_CompactsTheChunksOfEveryFileTogether()
        {
            // Setup.
            //every file has 200 chunks, of the thousands of the video: the ones of a file compacted alone, or not
            //compacted, would share a bucket with some of the other files
            var video = await BuildHlsVideoAsync(withSubtitles: true, withAudioRendition: true, withOtherStreams: true);
            var random = new Random(1);
            var content = new byte[800_000];
            foreach (var file in GetAllFiles(video))
            {
                random.NextBytes(content);
                await File.WriteAllBytesAsync(file.UUri.OriginalUri, content, TestContext.Current.CancellationToken);
            }
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            var hashes = (await new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ContentDir.DirPath)
                .GetAllHashesAsync()).ToArray();
            Assert.InRange(hashes.Length, 3000, PostageBuckets.BucketsSize);
            Assert.Equal(hashes.Length, hashes.Select(h => h.ToBucketId()).Distinct().Count());
        }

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
            await videoUploaderService.FundPinningAsync(manifestReference, TestContext.Current.CancellationToken);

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
            ioServiceMock.Setup(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(new ConsoleKeyInfo('\0', confirmKey, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(options);

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Single(purchasedBatches);
            Assert.False(options.AcceptPurchaseOfAllBatches);
            ioServiceMock.Verify(
                io => io.ReadKey(
                    "Confirm the batch purchase? Y to confirm, A to confirm all, N to deny [Y|a|n]",
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_AsksAgainAfterAnInvalidSelection()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            ioServiceMock.SetupSequence(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(new ConsoleKeyInfo('x', ConsoleKey.X, false, false, false))
                .Returns(new ConsoleKeyInfo('y', ConsoleKey.Y, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions());

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            Assert.Single(purchasedBatches);
            ioServiceMock.Verify(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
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
            ioServiceMock.Verify(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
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
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await FillContentBucketAsync(100);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(PostageBatch.BucketDepth + 7, Assert.Single(purchasedBatches).Depth);
        }

        [Fact]
        public async Task UploadVideoAsync_CompactsTheManifestInTheBucketsThatAGivenBatchHasFree()
        {
            // Setup.
            //the batch of a published video has one place left in a bucket every 64, and none in the other ones
            var video = await BuildHlsVideoAsync();
            var collisions = Enumerable.Range(0, PostageBuckets.BucketsSize).Select(i => i % 64 == 0 ? 1u : 2u).ToArray();
            SetupPostageBatchBuckets(collisions, PostageBatch.MinDepth);
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                true,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken,
                KeptBatchId);

            // Assert.
            var uploadedBucketIds = uploadedChunkBatches
                .SelectMany(b => b.Chunks)
                .Select(c => c.Hash.ToBucketId())
                .ToArray();
            Assert.NotEmpty(uploadedBucketIds);
            Assert.All(uploadedBucketIds, id => Assert.Equal(1u, collisions[id]));
            Assert.Equal(uploadedBucketIds.Length, uploadedBucketIds.Distinct().Count());

            //the batch has place for them all, so it stays as deep as it is
            VerifyNoDilution();
        }

        [Theory]
        [InlineData(ushort.MaxValue, PostageBatch.MinDepth)]
        [InlineData(0, PostageBatch.MinDepth + 1)] //without compaction a chunk stays where its content places it
        public async Task UploadVideoAsync_CompactsTheManifestInTheBucketsThatTheFilesLeaveFree(
            int compactLevel,
            int expectedBatchDepth)
        {
            // Setup.
            //the chunks of the files fill the buckets that the chunks of the manifest take without them, up to the 2
            //places of the smallest batch. The same manifest is made again: in dry mode nothing reads the content of a
            //chunk, and no batch is saved
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);
            var videoUploaderService = BuildVideoUploaderService(
                new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true, CompactLevel = (ushort)compactLevel },
                new FakeTimeProvider(DateTimeOffset.UtcNow));
            await UploadAsync(videoUploaderService, video, false, false);
            await FillContentBucketsOfManifestAsync();
            purchasedBatches.Clear();

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(expectedBatchDepth, Assert.Single(purchasedBatches).Depth);
        }

        [Fact]
        public async Task UploadVideoAsync_CompactsTheManifestInTheBucketsThatTheManifestsBeforeLeaveFree()
        {
            // Setup.
            //the manifests of the runs before fill, in the smallest batch, the buckets that the chunks of the manifest
            //take without them. The same manifest is made again
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);
            var videoUploaderService = BuildVideoUploaderService(timeProvider: new FakeTimeProvider(DateTimeOffset.UtcNow));
            await UploadAsync(videoUploaderService, video, false, false);
            await SavePostageBatchAsync(manifestChunkHashes: (await GetManifestChunkHashesAsync())
                .SelectMany(BuildHashesInTheSameBucket)
                .Select(h => h.ToString())
                .ToArray());
            SetupPostageBatch(TimeSpan.FromDays(365), PostageBatch.MinDepth);
            purchasedBatches.Clear();

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Empty(purchasedBatches);
        }

        [Fact]
        public async Task UploadVideoAsync_ConfirmsEveryNextPurchaseWhenTheUserAcceptsAll()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var options = new VideoUploaderServiceOptions();
            ioServiceMock.Setup(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(new ConsoleKeyInfo('a', ConsoleKey.A, false, false, false));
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
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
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
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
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
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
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

            //its source is the master playlist, with the streams that it lists
            var (videoSourceUri, videoSource) = Assert.Single(manifest.VideoSources);
            Assert.Equal("sources/hls/master.m3u8", videoSourceUri.ToString());
            Assert.Equal(VideoType.Hls, videoSource.VideoType);
            Assert.Equal(video.VideoEncoding.TotalByteSize, videoSource.TotalSourceSize);
            Assert.Equal(
                video.VideoEncoding.Variants.Cast<HlsVideoVariant>().Select(v =>
                    ($"sources/hls/{v.QualityLabel}/playlist.m3u8", v.QualityLabel, v.Codecs, v.TotalByteSize)),
                videoSource.Variants.Select(v =>
                    (v.Uri.ToString(), v.Variant.Quality, v.Variant.Codecs, v.Variant.TotalSourceSize)));
            Assert.Empty(videoSource.AudioStreams);
            Assert.False(manifest.IsNsfw);

            Assert.NotNull(manifest.Thumbnail);
            Assert.Equal(video.ThumbnailAspectRatio, manifest.Thumbnail.AspectRatio);
            Assert.Equal(video.ThumbnailBlurhash, manifest.Thumbnail.Blurhash);
            Assert.Equal([48, 96], manifest.Thumbnail.Sources.Select(s => s.Metadata.Width));

            var (_, captionSource) = Assert.Single(manifest.CaptionSources);
            Assert.Equal("English", captionSource.Label);
            Assert.Equal("en", captionSource.LanguageCode);
        }

        [Fact]
        public async Task UploadVideoAsync_DilutesAGivenBatchToTheDepthThatItsChunksNeed()
        {
            // Setup.
            //three chunks of the manifest in one bucket of a batch whose buckets are full with two chunks each: the
            //five chunks of that bucket need two levels more
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch();
            var videoManifestServiceMock = new Mock<IVideoManifestService>();
            videoManifestServiceMock
                .Setup(s => s.CreateVideoManifestChunksAsync(
                    It.IsAny<VideoManifest>(),
                    It.IsAny<string>(),
                    It.IsAny<bool>(),
                    It.IsAny<IPostageStamper?>(),
                    It.IsAny<ushort>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((VideoManifest _, string _, bool _, IPostageStamper? postageStamper, ushort _, CancellationToken _) =>
                {
                    for (var i = 0; i < 3; i++)
                        postageStamper!.Stamp(SwarmHash.FromString(i.ToString("x64", CultureInfo.InvariantCulture)));
                    return TestData.BuildReference(1);
                });
            var videoUploaderService = BuildVideoUploaderService(
                customVideoManifestService: videoManifestServiceMock.Object);

            // Action.
            await UploadManifestAsync(videoUploaderService, video);

            // Assert.
            //each level halves the time that the batch lasts
            Assert.Equal((KeptBatchId, PostageBatch.MinDepth + 2), Assert.Single(dilutedBatches));
            ioServiceMock.Verify(
                io => io.WriteLine(
                    "Diluting postage batch... Depth: from 17 to 19, days to the expiration: from 300.0 to 75.0"),
                Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_DilutesAGivenBatchWithNoPlaceForTheManifest()
        {
            // Setup.
            //every purchase and dilution is accepted: a question would deny this one
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch();
            ioServiceMock.Setup(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(new ConsoleKeyInfo('n', ConsoleKey.N, false, false, false));
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadManifestAsync(videoUploaderService, video);

            // Assert.
            //a chunk of the manifest in a full bucket asks for a level more, which halves the time that the batch lasts
            Assert.Equal((KeptBatchId, PostageBatch.MinDepth + 1), Assert.Single(dilutedBatches));
            ioServiceMock.Verify(
                io => io.WriteLine(
                    "Diluting postage batch... Depth: from 17 to 18, days to the expiration: from 300.0 to 150.0"),
                Times.Once);
            ioServiceMock.Verify(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

            Assert.Empty(purchasedBatches);
            Assert.NotEmpty(uploadedChunkBatches);
            Assert.All(uploadedChunkBatches, b => Assert.Equal(KeptBatchId, b.BatchId));
            ethernaIndexClientMock.Verify(
                c => c.PublishNewVideoAsync(
                    video.EthernaPermalinkReference!.Value,
                    KeptBatchId,
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_DilutesNoBatchWithTheGatewayInDryMode()
        {
            // Setup.
            //the gateway service in dry mode dilutes nothing, so the batch never has the new depth
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch(isDilutionRefused: true);
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions
            {
                AcceptPurchaseOfAllBatches = true,
                IsDryRun = true
            });

            // Action.
            await UploadManifestAsync(videoUploaderService, video);

            // Assert.
            //the run tells the dilution that it would ask for, and doesn't wait for it
            ioServiceMock.Verify(
                io => io.WriteLine(
                    "Diluting postage batch... Depth: from 17 to 18, days to the expiration: from 300.0 to 150.0"),
                Times.Once);
            VerifyNoDilution();
            gatewayServiceMock.Verify(
                g => g.GetPostageBatchAsync(KeptBatchId, It.IsAny<CancellationToken>()),
                Times.Once);
            Assert.Empty(uploadedChunkBatches);
        }

        [Fact]
        public async Task UploadVideoAsync_DoesNotBuyABatchWhenOneIsGiven()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var givenBatchId = PostageBatchId.FromString(new string('a', 64));
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken,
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

        [Fact]
        public async Task UploadVideoAsync_FailsWhenADilutedBatchKeepsItsDepth()
        {
            // Setup.
            //the node never gives the batch with the depth of its dilution
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch();
            SetupPostageBatch(TimeSpan.FromDays(300), PostageBatch.MinDepth);
            var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var videoUploaderService = BuildVideoUploaderService(timeProvider: timeProvider);

            // Action.
            var uploadTask = UploadManifestAsync(videoUploaderService, video);
            await WaitForDilutedBatchAsync(uploadTask, timeProvider, PostageBatchUsablePoller.DefaultTimeout * 2);

            // Assert.
            Assert.True(uploadTask.IsCompleted);
            var exception = await Assert.ThrowsAsync<TimeoutException>(() => uploadTask);
            Assert.Equal(
                $"Postage batch {KeptBatchId} did not reach depth 18 within {PostageBatchUsablePoller.DefaultTimeout}",
                exception.Message);
            Assert.Single(dilutedBatches);
            Assert.Empty(uploadedChunkBatches);
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_FailsWithoutDilutingWhenTheGivenBatchCanNotBeRead()
        {
            // Setup.
            //the gateway answers the batch with the error of its node, and without the time that it lasts
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch(isDilutionRefused: true);
            SetupPostageBatch(TimeSpan.Zero, PostageBatch.MinDepth, exists: false, error: "node unreachable");
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => UploadManifestAsync(videoUploaderService, video));

            // Assert.
            Assert.Equal($"Unable to read postage batch {KeptBatchId}: node unreachable", exception.Message);
            VerifyNoDilution();
            Assert.Empty(uploadedChunkBatches);
            VerifyNotPublished();
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task UploadVideoAsync_FundsPinningAndDownloadOnlyWhenRequired(bool fundPinning, bool fundDownload)
        {
            // Setup.
            //the reference of the manifest is an encrypted one, which its hash alone doesn't name
            var video = await BuildHlsVideoAsync();
            var manifestReference = new SwarmReference(new string('1', 64) + new string('3', 64));
            var videoManifestServiceMock = new Mock<IVideoManifestService>();
            videoManifestServiceMock
                .Setup(s => s.CreateVideoManifestChunksAsync(
                    It.IsAny<VideoManifest>(),
                    It.IsAny<string>(),
                    It.IsAny<bool>(),
                    It.IsAny<IPostageStamper?>(),
                    It.IsAny<ushort>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(manifestReference);
            var videoUploaderService = BuildVideoUploaderService(
                customVideoManifestService: videoManifestServiceMock.Object);

            // Action.
            await UploadAsync(videoUploaderService, video, fundPinning, fundDownload);

            // Assert.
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
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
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
        public async Task UploadVideoAsync_PublishesEveryStreamOfAnHlsEncoding()
        {
            // Setup.
            //with the subtitles, the audio rendition as a variant stream too, and an i-frame playlist of the segments of
            //a variant
            var video = await BuildHlsVideoAsync(withAudioRendition: true, withOtherStreams: true);
            var encoding = Assert.IsType<HlsVideoEncoding>(video.VideoEncoding);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //every file is uploaded, the ones that more streams list once
            Assert.All(encoding.PlaylistFiles.Concat(encoding.MediaFiles), f => Assert.NotNull(f.SwarmReference));
            await VerifyAllChunksUploadedAsync();
            foreach (var (streamName, times) in new[]
                     {
                         ("audio rendition", Times.Once()),
                         ("subtitles rendition", Times.Once()),
                         ("i-frame playlist", Times.Once()),
                         ("audio variant", Times.Never()) //its files are the ones of the audio rendition
                     })
                ioServiceMock.Verify(io => io.WriteLine($"Creating chunks of {streamName} in progress..."), times);

            //the manifest has each file at its path, and tells the audio once
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
            Assert.Empty(publishedManifest.ValidationErrors);
            var source = Assert.Single(publishedManifest.Manifest!.VideoSources).Metadata;
            Assert.Equal(encoding.TotalByteSize, source.TotalSourceSize);
            Assert.Equal("sources/hls/audio/playlist.m3u8", Assert.Single(source.AudioStreams).Uri.ToString());
            foreach (var file in encoding.PlaylistFiles.Where(f => f.FileName == "iframes.m3u8")
                         .Concat(encoding.Renditions.Last().MediaFiles.Prepend(encoding.Renditions.Last().PlaylistFile)))
                Assert.Equal(
                    file.SwarmReference,
                    await SwarmAddressResolver.ResolveReferenceAsync(
                        new SwarmAddress(
                            video.EthernaPermalinkReference.Value,
                            "sources/hls/" + Path.GetRelativePath(encoding.EncodingDirectoryPath!, file.UUri.OriginalUri)
                                .Replace(Path.DirectorySeparatorChar, '/')),
                        new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                        cancellationToken: TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task UploadVideoAsync_PublishesTheAudioRenditionInTheSourceOfTheManifest()
        {
            // Setup.
            var video = await BuildHlsVideoAsync(withAudioRendition: true);
            var audioRendition = Assert.Single(Assert.IsType<HlsVideoEncoding>(video.VideoEncoding).Renditions);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //the files of the rendition are uploaded with the ones of the variants
            Assert.All(
                audioRendition.MediaFiles.Prepend(audioRendition.PlaylistFile),
                f => Assert.NotNull(f.SwarmReference));
            await VerifyAllChunksUploadedAsync();

            //its playlist is listed by the source, with the size of its files
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
            var manifest = publishedManifest.Manifest;
            Assert.NotNull(manifest);
            var (audioUri, audioSource) = Assert.Single(Assert.Single(manifest.VideoSources).Metadata.AudioStreams);
            Assert.Equal("sources/hls/audio/playlist.m3u8", audioUri.ToString());
            Assert.Equal(audioRendition.TotalByteSize, audioSource.TotalSourceSize);
        }

        [Fact]
        public async Task UploadVideoAsync_PropagatesAChunkThatCanNotBeReadWithoutRetrying()
        {
            // Setup.
            //a chunk of the video is lost after it is counted, before its upload
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            ioServiceMock
                .Setup(io => io.WriteLine(It.Is<string?>(
                    s => s != null && s.StartsWith("Start uploading", StringComparison.Ordinal))))
                .Callback(() => File.Delete(Directory.EnumerateFiles(
                        projectDirectory.ChunksDirectory.ContentDir.DirPath,
                        "*",
                        SearchOption.AllDirectories)
                    .First()));

            // Action.
            var exception = await Record.ExceptionAsync(() => videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken));

            // Assert.
            //a retry would not find the chunk either
            Assert.IsType<FileNotFoundException>(exception, exactMatch: false);
            ioServiceMock.Verify(io => io.WriteLine("Retry..."), Times.Never);
            VerifyNotPublished();
        }

        [Theory]
        [InlineData(null)]
        [InlineData(400)]
        public async Task UploadVideoAsync_PropagatesAnUploadFailureThatIsNotRetriable(int? statusCode)
        {
            // Setup.
            //an answer of the gateway that a retry can't change, or a failure that is not of the network
            var video = await BuildHlsVideoAsync();
            Exception failure = statusCode is null ?
                new InvalidOperationException("not a network failure") :
                BuildApiException(statusCode.Value);
            gatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(failure);
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            var exception = await Record.ExceptionAsync(() => UploadAsync(videoUploaderService, video, true, true));

            // Assert.
            Assert.Same(failure, exception);
            gatewayServiceMock.Verify(
                g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()),
                Times.Once);
            VerifyNotPublished();
        }

        [Theory]
        [InlineData(null)]
        [InlineData(503)]
        public async Task UploadVideoAsync_RetriesTheChunksUploadAfterATransientFailure(int? statusCode)
        {
            // Setup.
            //a failure of the network, or an answer of the gateway that a retry can change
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
                        return Task.FromException(statusCode is null ?
                            new TimeoutException("the node did not answer") :
                            BuildApiException(statusCode.Value));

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

            //the files are compacted, so their references are encrypted, while the one of the manifest is not
            Assert.NotNull(video.EthernaPermalinkReference);
            Assert.False(video.EthernaPermalinkReference.Value.IsEncrypted);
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

        [Fact]
        public async Task UploadVideoAsync_StopsThePurchasePromptWhenTheRunIsCanceled()
        {
            // Setup.
            //the run is canceled while the prompt waits for the user
            var video = await BuildHlsVideoAsync();
            using var cancellation = new CancellationTokenSource();
            ioServiceMock.Setup(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string _, CancellationToken cancellationToken) =>
                {
                    cancellation.Cancel();
                    cancellationToken.ThrowIfCancellationRequested();
                    return new ConsoleKeyInfo('\0', ConsoleKey.Enter, false, false, false);
                });
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions());
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Action.
            var exception = await Record.ExceptionAsync(() => videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                cancellation.Token));

            // Assert.
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Empty(purchasedBatches);
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_StopsWaitingForADilutedBatchWhenTheRunIsCanceled()
        {
            // Setup.
            //the run is canceled while the batch is waited for, at its first read after the dilution
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch();
            using var cancellation = new CancellationTokenSource();
            var readsCount = 0;
            gatewayServiceMock
                .Setup(g => g.GetPostageBatchAsync(KeptBatchId, It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    if (++readsCount == 2)
                        cancellation.Cancel();
                    return Task.FromResult(BuildPostageBatchResponse(TimeSpan.FromDays(300), PostageBatch.MinDepth));
                });
            var videoUploaderService = BuildVideoUploaderService(
                timeProvider: new FakeTimeProvider(DateTimeOffset.UtcNow));

            // Action.
            //the time doesn't pass: only the cancellation ends the wait
            var exception = await Record.ExceptionAsync(() =>
                UploadManifestAsync(videoUploaderService, video, cancellation.Token)
                    .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

            // Assert.
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Equal(2, readsCount);
            Assert.Empty(uploadedChunkBatches);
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

        [Theory]
        [InlineData(nameof(IGatewayService.ChunksBulkUploadAsync))]
        [InlineData(nameof(IGatewayService.CreatePinAsync))]
        [InlineData(nameof(IGatewayService.FundResourceDownloadAsync))]
        public async Task UploadVideoAsync_StopsWithoutRetryWhenTheRunIsCanceled(string canceledCall)
        {
            // Setup.
            //the request is canceled with the token it is given, as the http client cancels it
            var video = await BuildHlsVideoAsync();
            using var cancellation = new CancellationTokenSource();
            switch (canceledCall)
            {
                case nameof(IGatewayService.ChunksBulkUploadAsync):
                    gatewayServiceMock
                        .Setup(g => g.ChunksBulkUploadAsync(
                            It.IsAny<SwarmChunk[]>(),
                            It.IsAny<PostageBatchId>(),
                            It.IsAny<CancellationToken>()))
                        .Returns(async (SwarmChunk[] _, PostageBatchId _, CancellationToken cancellationToken) =>
                        {
                            await cancellation.CancelAsync();
                            cancellationToken.ThrowIfCancellationRequested();
                        });
                    break;
                case nameof(IGatewayService.CreatePinAsync):
                    gatewayServiceMock
                        .Setup(g => g.CreatePinAsync(
                            It.IsAny<SwarmReference>(),
                            It.IsAny<RedundancyLevel?>(),
                            It.IsAny<CancellationToken>()))
                        .Returns(async (SwarmReference _, RedundancyLevel? _, CancellationToken cancellationToken) =>
                        {
                            await cancellation.CancelAsync();
                            cancellationToken.ThrowIfCancellationRequested();
                            return true;
                        });
                    break;
                default:
                    gatewayServiceMock
                        .Setup(g => g.FundResourceDownloadAsync(It.IsAny<SwarmReference>(), It.IsAny<CancellationToken>()))
                        .Returns(async (SwarmReference _, CancellationToken cancellationToken) =>
                        {
                            await cancellation.CancelAsync();
                            cancellationToken.ThrowIfCancellationRequested();
                        });
                    break;
            }
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Action.
            var exception = await Record.ExceptionAsync(() => videoUploaderService.UploadVideoAsync(
                video,
                false,
                true,
                true,
                OwnerAddress,
                projectDirectory,
                cancellation.Token));

            // Assert.
            //a canceled run is not a failure to report, nor to try again
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Single(gatewayServiceMock.Invocations, i => i.Method.Name == canceledCall);
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_ThrowsWhenTheUserDeniesTheDilution()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch();
            ioServiceMock.Setup(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(new ConsoleKeyInfo('n', ConsoleKey.N, false, false, false));
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions());

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => UploadManifestAsync(videoUploaderService, video));
            Assert.Equal("Batch dilution denied", exception.Message);
            ioServiceMock.Verify(
                io => io.ReadKey(
                    "Confirm the batch dilution? Y to confirm, A to confirm all, N to deny [Y|a|n]",
                    It.IsAny<CancellationToken>()),
                Times.Once);
            VerifyNoDilution();
            Assert.Empty(uploadedChunkBatches);
            VerifyNotPublished();
        }

        [Fact]
        public async Task UploadVideoAsync_ThrowsWhenTheUserDeniesThePurchase()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            ioServiceMock.Setup(io => io.ReadKey(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(new ConsoleKeyInfo('n', ConsoleKey.N, false, false, false));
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
                () => videoUploaderService.UploadVideoAsync(
                    null!,
                    false,
                    false,
                    false,
                    OwnerAddress,
                    projectDirectory,
                    TestContext.Current.CancellationToken));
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
        public async Task UploadVideoAsync_UploadsOnADilutedBatchOnceItsNodeGivesItsNewDepth()
        {
            // Setup.
            //after the dilution the node still gives the batch with its depth, then it can't read it, which the
            //gateway answers with the error of the node and the depth that the dilution asked for, then it gives it
            //with the new depth
            var video = await BuildHlsVideoAsync();
            SetupFullGivenBatch();
            List<int> uploadsAtEachRead = [];
            gatewayServiceMock
                .Setup(g => g.GetPostageBatchAsync(KeptBatchId, It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    uploadsAtEachRead.Add(uploadedChunkBatches.Count);
                    return Task.FromResult(uploadsAtEachRead.Count switch
                    {
                        <= 2 => BuildPostageBatchResponse(TimeSpan.FromDays(300), 17),
                        3 => BuildPostageBatchResponse(
                            TimeSpan.Zero, 18, exists: false, isUsable: false, error: "node unreachable"),
                        _ => BuildPostageBatchResponse(TimeSpan.FromDays(150), 18)
                    });
                });
            var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var videoUploaderService = BuildVideoUploaderService(timeProvider: timeProvider);

            // Action.
            var uploadTask = UploadManifestAsync(videoUploaderService, video);
            await WaitForDilutedBatchAsync(uploadTask, timeProvider, PostageBatchUsablePoller.DefaultTimeout / 2);

            // Assert.
            //the read before the dilution, and three after it: no chunk is uploaded before the last one
            Assert.True(uploadTask.IsCompleted);
            await uploadTask;
            Assert.Equal([0, 0, 0, 0], uploadsAtEachRead);
            Assert.Single(dilutedBatches);
            Assert.NotEmpty(uploadedChunkBatches);
            Assert.All(uploadedChunkBatches, b => Assert.Equal(KeptBatchId, b.BatchId));
        }

        [Fact]
        public async Task UploadVideoAsync_UploadsNoChunkOfTheManifestThatAnUploadBeforeLeft()
        {
            // Setup.
            //an upload that doesn't complete, then another one of the same chunks with a new title, which takes its batch
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();
            await UploadAsync(videoUploaderService, video, false, false);
            var firstManifestReference = video.EthernaPermalinkReference!.Value;
            uploadedChunkBatches.Clear();
            SetupPostageBatch(TimeSpan.FromDays(365), 24, batchId: BoughtBatchId);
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
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            await VerifyAllChunksUploadedAsync();
            Assert.NotEqual(firstManifestReference, renamedVideo.EthernaPermalinkReference);
            Assert.DoesNotContain(
                uploadedChunkBatches.SelectMany(b => b.Chunks),
                c => c.Hash == firstManifestReference.Hash);
            Assert.Single(purchasedBatches);
            Assert.All(uploadedChunkBatches, b => Assert.Equal(BoughtBatchId, b.BatchId));

            //the chunks of both the manifests are in the batch
            var receipt = await receiptService.TryGetPostageBatchAsync(projectDirectory);
            Assert.Contains(firstManifestReference.Hash.ToString(), receipt!.ManifestChunkHashes);
            Assert.Contains(renamedVideo.EthernaPermalinkReference!.Value.Hash.ToString(), receipt.ManifestChunkHashes);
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
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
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
                new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true },
                receiptService,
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
                fakeSwarm.ChunkStore,
                TestContext.Current.CancellationToken);
            var manifest = publishedManifest.Manifest!;
            var contentChunksCount = fakeSwarm.UploadedChunkHashes.Count;

            var publishedVideo = await videoMappingService.BuildVideoAsync(
                publishedManifest,
                fakeSwarm.ChunkStore,
                TestContext.Current.CancellationToken);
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
                TestContext.Current.CancellationToken,
                FakeSwarm.BoughtBatchId);

            // Assert.
            var newPublishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                rebuiltVideo.EthernaPermalinkReference!.Value,
                fakeSwarm.ChunkStore,
                TestContext.Current.CancellationToken);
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

        [Theory]
        [InlineData("still good", true)]
        [InlineData("lasting half of a new one", true)]
        [InlineData("lasting less than half of a new one", false)]
        [InlineData("too small", false)]
        [InlineData("not usable", false)]
        [InlineData("not existing", false)]
        [InlineData("not found, as an expired one", false)]
        public async Task UploadVideoAsync_TakesAgainTheBatchOfARunBeforeOnlyWhenItIsStillGood(
            string batchState,
            bool isTakenAgain)
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService(new VideoUploaderServiceOptions
            {
                AcceptPurchaseOfAllBatches = true,
                TtlPostageStamp = TimeSpan.FromDays(100)
            });
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await SavePostageBatchAsync();
            SetupPostageBatch(
                batchState switch
                {
                    "lasting half of a new one" => TimeSpan.FromDays(50),
                    "lasting less than half of a new one" => TimeSpan.FromDays(49),
                    _ => TimeSpan.FromDays(99)
                },
                depth: batchState == "too small" ? PostageBatch.MinDepth : 24,
                exists: batchState != "not existing",
                isUsable: batchState != "not usable",
                statusCode: batchState == "not found, as an expired one" ? 404 : null);

            //the chunks of the video need more than the smallest batch
            await FillContentBucketAsync(4);
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(isTakenAgain ? 0 : 1, purchasedBatches.Count);
            ethernaIndexClientMock.Verify(
                c => c.PublishNewVideoAsync(
                    video.EthernaPermalinkReference!.Value,
                    isTakenAgain ? KeptBatchId : BoughtBatchId,
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Theory]
        [InlineData(22, false)]
        [InlineData(23, true)]
        public async Task UploadVideoAsync_CountsInTheBatchOfARunBeforeTheFilesItCanHold(
            int batchDepth,
            bool isTakenAgain)
        {
            // Setup.
            //a run before bought the batch for the files of the video, and 100 of their chunks take a bucket that needs
            //128 places. This run uploads the manifest alone
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await FillContentBucketAsync(100);
            await SavePostageBatchAsync();
            SetupPostageBatch(TimeSpan.FromDays(365), batchDepth);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                true,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //a new batch is for the manifest alone
            var receipt = await receiptService.TryGetPostageBatchAsync(projectDirectory);
            Assert.NotNull(receipt);
            Assert.Equal((isTakenAgain ? KeptBatchId : BoughtBatchId).ToString(), receipt.BatchId);
            Assert.All(purchasedBatches, b => Assert.InRange(b.Depth, PostageBatch.MinDepth, batchDepth - 1));
            Assert.Equal(isTakenAgain ? 0 : 1, purchasedBatches.Count);
        }

        [Theory]
        [InlineData(22, false)]
        [InlineData(23, true)]
        public async Task UploadVideoAsync_CountsInTheBatchOfARunBeforeTheManifestsItUploaded(
            int batchDepth,
            bool isTakenAgain)
        {
            // Setup.
            //the manifests of the runs before took 100 places of a bucket, which needs 128 of them
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            string[] stampedHashes = [.. Enumerable.Range(0, 100).Select(i => TestData.BuildReference(i).ToString())];
            await SavePostageBatchAsync(manifestChunkHashes: stampedHashes);
            SetupPostageBatch(TimeSpan.FromDays(365), batchDepth);

            // Action.
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            //a new batch has none of them, and the receipt keeps count of all the ones in the batch
            var receipt = await receiptService.TryGetPostageBatchAsync(projectDirectory);
            Assert.NotNull(receipt);
            Assert.Equal((isTakenAgain ? KeptBatchId : BoughtBatchId).ToString(), receipt.BatchId);
            Assert.Contains(video.EthernaPermalinkReference!.Value.Hash.ToString(), receipt.ManifestChunkHashes);
            Assert.Equal(isTakenAgain ? 100 : 0, receipt.ManifestChunkHashes.Intersect(stampedHashes).Count());
            Assert.All(purchasedBatches, b => Assert.InRange(b.Depth, PostageBatch.MinDepth, batchDepth - 1));
            Assert.Equal(isTakenAgain ? 0 : 1, purchasedBatches.Count);
        }

        [Fact]
        public async Task UploadVideoAsync_TakesAgainABatchWhosePurchaseWasInterrupted()
        {
            // Setup.
            //the batch is created, and the run stops while it waits for it to be usable
            var video = await BuildHlsVideoAsync();
            var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var videoUploaderService = BuildVideoUploaderService(timeProvider: timeProvider);
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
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
                .Callback(new InvocationAction(invocation =>
                    ((Action<PostageBatchId>)invocation.Arguments[7]!)(KeptBatchId)))
                .ThrowsAsync(new TimeoutException("the batch is not usable yet"));
            await Assert.ThrowsAsync<TimeoutException>(() => videoUploaderService.UploadVideoAsync(
                video, false, false, false, OwnerAddress, projectDirectory,
                TestContext.Current.CancellationToken));

            //then the node doesn't know the batch yet, then it gives it as not usable, then it can't read it, which
            //the gateway answers with the error of the node, then the batch is usable
            var readsCount = 0;
            gatewayServiceMock
                .Setup(g => g.GetPostageBatchAsync(KeptBatchId, It.IsAny<CancellationToken>()))
                .Returns(() => ++readsCount switch
                {
                    1 => Task.FromException<PostageBatchResponse>(BuildApiException(404)),
                    2 => Task.FromResult(BuildPostageBatchResponse(TimeSpan.Zero, 0, isUsable: false)),
                    3 => Task.FromResult(BuildPostageBatchResponse(
                        TimeSpan.Zero, 24, exists: false, isUsable: false, error: "node unreachable")),
                    _ => Task.FromResult(BuildPostageBatchResponse(TimeSpan.FromDays(365), 24))
                });

            // Action.
            var uploadTask = videoUploaderService.UploadVideoAsync(
                video, false, false, false, OwnerAddress, projectDirectory,
                TestContext.Current.CancellationToken);
            while (!uploadTask.IsCompleted)
            {
                timeProvider.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
            await uploadTask;

            // Assert.
            Assert.Equal(4, readsCount);
            Assert.NotEmpty(uploadedChunkBatches);
            Assert.All(uploadedChunkBatches, b => Assert.Equal(KeptBatchId, b.BatchId));
        }

        [Fact]
        public async Task UploadVideoAsync_EndsAnInterruptedPurchaseOnceItsBatchIsSaved()
        {
            // Setup.
            //the batch is created, the purchase fails while it is saved
            var video = await BuildHlsVideoAsync();
            var savingCompletion = new TaskCompletionSource();
            var receiptServiceMock = new Mock<IReceiptService>();
            receiptServiceMock
                .Setup(r => r.SavePostageBatchAsync(It.IsAny<PostageBatchReceiptDto>(), projectDirectory))
                .Returns(savingCompletion.Task);
            var videoUploaderService = BuildVideoUploaderService(customReceiptService: receiptServiceMock.Object);
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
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
                .Callback(new InvocationAction(invocation =>
                    ((Action<PostageBatchId>)invocation.Arguments[7]!)(BoughtBatchId)))
                .ThrowsAsync(new TimeoutException("the batch is not usable yet"));

            // Action.
            var uploadTask = videoUploaderService.UploadVideoAsync(
                video, false, false, false, OwnerAddress, projectDirectory,
                TestContext.Current.CancellationToken);
            await Task.WhenAny(uploadTask, Task.Delay(500, TestContext.Current.CancellationToken));

            // Assert.
            //the next run finds the batch
            Assert.False(uploadTask.IsCompleted);
            savingCompletion.SetResult();
            await Assert.ThrowsAsync<TimeoutException>(() => uploadTask);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task UploadVideoAsync_FailsWithoutBuyingWhenTheBatchOfARunBeforeCanNotBeRead(bool isRequestFailed)
        {
            // Setup.
            //the node answers with an error, or it knows the batch but can't read it now
            var video = await BuildHlsVideoAsync();
            var videoUploaderService = BuildVideoUploaderService();
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await SavePostageBatchAsync();
            SetupPostageBatch(
                TimeSpan.Zero,
                24,
                statusCode: isRequestFailed ? 500 : null,
                error: isRequestFailed ? null : "node unreachable");

            // Assert.
            //the batch is paid: the next run looks for it again
            await Assert.ThrowsAnyAsync<Exception>(() => videoUploaderService.UploadVideoAsync(
                video, false, false, false, OwnerAddress, projectDirectory,
                TestContext.Current.CancellationToken));
            Assert.Empty(purchasedBatches);
            Assert.Empty(uploadedChunkBatches);
            Assert.Equal(
                KeptBatchId.ToString(),
                (await receiptService.TryGetPostageBatchAsync(projectDirectory))?.BatchId);
        }

        [Fact]
        public async Task UploadVideoAsync_GoesOnWhenTheBatchCanNotBeSaved()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            var receiptServiceMock = new Mock<IReceiptService>();
            receiptServiceMock
                .Setup(r => r.SavePostageBatchAsync(It.IsAny<PostageBatchReceiptDto>(), projectDirectory))
                .ThrowsAsync(new IOException("disk full"));
            var videoUploaderService = BuildVideoUploaderService(customReceiptService: receiptServiceMock.Object);

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            //the batch is paid
            await VerifyAllChunksUploadedAsync();
            ioServiceMock.Verify(
                io => io.WriteErrorLine(It.Is<string>(s => s.Contains(BoughtBatchId.ToString(), StringComparison.Ordinal))),
                Times.Once);
        }

        [Fact]
        public async Task UploadVideoAsync_SavesNoBatchInDryMode()
        {
            // Setup.
            var video = await BuildHlsVideoAsync();
            gatewayServiceMock.SetupGet(g => g.IsDryMode).Returns(true);

            // Action.
            await UploadAsync(BuildVideoUploaderService(), video, false, false);

            // Assert.
            Assert.Null(await receiptService.TryGetPostageBatchAsync(projectDirectory));
        }

        [Fact]
        public async Task CreateContentChunksAsync_LeavesNoBatchOfOtherChunks()
        {
            // Setup.
            //the batch has no place for other chunks than the ones it was bought for
            var video = await BuildHlsVideoAsync();
            projectDirectory.ChunksDirectory.CreateDirectory();
            await SavePostageBatchAsync();

            // Action.
            await BuildVideoUploaderService().CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.Null(await receiptService.TryGetPostageBatchAsync(projectDirectory));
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
        public async Task UploadVideoAsync_WritesTheSourceIdsTheMetadataBuildFromTheIndexedOnes()
        {
            // Setup.
            var metadata = new TestVideoMetadata(
                videoProviderMock.Object,
                SourceId,
                "My title",
                "My description",
                TimeSpan.FromSeconds(12),
                buildPublishedSourceIdsHandler: indexedPersonalData => new PublishedSourceIds(
                    $"built-from:{indexedPersonalData?.SourceVideoId}",
                    "my-channel",
                    indexedPersonalData?.SourcePlaylistId));
            var video = await BuildHlsVideoAsync(metadata: metadata);
            video.EthernaIndexId = "existing-index-id";
            video.IndexedPersonalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                "test-source",
                "indexed-source-video-id",
                "indexed-channel",
                "indexed-playlist");
            var videoUploaderService = BuildVideoUploaderService();

            // Action.
            await UploadAsync(videoUploaderService, video, false, false);

            // Assert.
            var publishedManifest = await videoManifestService.GetPublishedVideoManifestAsync(
                video.EthernaPermalinkReference!.Value,
                new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath),
                TestContext.Current.CancellationToken);
            var personalData = publishedManifest.Manifest?.PersonalData;
            Assert.Equal("built-from:indexed-source-video-id", personalData?.SourceVideoId);
            Assert.Equal("my-channel", personalData?.SourceChannelId);
            Assert.Equal("indexed-playlist", personalData?.SourcePlaylistId);
        }

        // Helpers.
        private async Task<SourceVideo> BuildHlsVideoAsync(
            bool withSubtitles = false,
            VideoMetadataBase? metadata = null,
            int segmentsByVariant = 2,
            ThumbnailFile[]? thumbnails = null,
            bool withAudioRendition = false,
            bool withOtherStreams = false)
        {
            var videoEncoding = TestData.BuildHlsVideoEncoding(
                uFileProvider,
                projectDirectory.EncodedDirectory.VideoDir.DirPath,
                [(360, 640), (720, 1280)],
                segmentsByVariant: segmentsByVariant,
                withAudioRendition: withAudioRendition,
                withOtherStreams: withOtherStreams);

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
            TimeProvider? timeProvider = null,
            IReceiptService? customReceiptService = null,
            IVideoManifestService? customVideoManifestService = null) =>
            new(
                appVersionServiceMock.Object,
                chunkService,
                ethernaIndexClientMock.Object,
                gatewayServiceMock.Object,
                hasher,
                ioServiceMock.Object,
                options ?? new VideoUploaderServiceOptions { AcceptPurchaseOfAllBatches = true },
                customReceiptService ?? receiptService,
                timeProvider ?? TimeProvider.System,
                customVideoManifestService ?? videoManifestService,
                new VideoMappingService(new HlsService(uFileProvider), uFileProvider));

        private static SwarmSdkApiException BuildApiException(int statusCode) =>
            new("the request failed", statusCode, null, new Dictionary<string, IEnumerable<string>>(), null);

        private static PostageBatchResponse BuildPostageBatchResponse(
            TimeSpan ttl,
            int depth,
            bool exists = true,
            bool isUsable = true,
            string? error = null) =>
            new(
                new PostageBatch(
                    KeptBatchId,
                    BzzValue.FromPlurDecimal(1),
                    1,
                    depth,
                    exists,
                    false,
                    isUsable,
                    null,
                    ttl,
                    0),
                error);

        /// <summary>
        /// Build two hashes of the bucket of a hash, which starts with the same 16 bits
        /// </summary>
        private static SwarmHash[] BuildHashesInTheSameBucket(SwarmHash hash) =>
        [
            .. Enumerable.Range(0, 2).Select(i =>
                SwarmHash.FromString(hash.ToString()[..4] + i.ToString("x60", CultureInfo.InvariantCulture)))
        ];

        /// <summary>
        /// Add chunks to the ones of the files of the video, all in the same bucket: their hashes start with the same 16
        /// bits. They have no content, so they can't be uploaded
        /// </summary>
        private async Task FillContentBucketAsync(int chunksCount)
        {
            for (var i = 0; i < chunksCount; i++)
                await File.WriteAllTextAsync(
                    Path.Combine(
                        projectDirectory.ChunksDirectory.ContentDir.DirPath,
                        TestData.BuildReference(i) + LocalDirectoryChunkStore.CacFileExtension),
                    "",
                    TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Add two chunks to the ones of the files of the video, in the bucket of each chunk of the manifest that
        /// was made. They have no content, so they can't be uploaded
        /// </summary>
        private async Task FillContentBucketsOfManifestAsync()
        {
            foreach (var hash in (await GetManifestChunkHashesAsync()).SelectMany(BuildHashesInTheSameBucket))
                await File.WriteAllTextAsync(
                    Path.Combine(
                        projectDirectory.ChunksDirectory.ContentDir.DirPath,
                        hash + LocalDirectoryChunkStore.CacFileExtension),
                    "",
                    TestContext.Current.CancellationToken);
        }

        private static IEnumerable<FileBase> GetAllFiles(SourceVideo video)
        {
            var hlsEncoding = video.VideoEncoding as HlsVideoEncoding;
            if (hlsEncoding is not null)
                yield return hlsEncoding.MasterFile;
            foreach (var variant in video.VideoEncoding.Variants)
            {
                yield return variant.EntryFile;
                if (variant is HlsVideoVariant hlsVariant)
                    foreach (var mediaFile in hlsVariant.MediaFiles)
                        yield return mediaFile;
            }
            if (hlsEncoding is not null)
                foreach (var otherStream in hlsEncoding.Renditions
                             .Concat<HlsStreamBase>(hlsEncoding.AudioVariants)
                             .Concat(hlsEncoding.IFramePlaylists))
                {
                    yield return otherStream.PlaylistFile;
                    foreach (var mediaFile in otherStream.MediaFiles)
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

        private async Task<SwarmHash[]> GetManifestChunkHashesAsync() =>
            (await new LocalDirectoryChunkStore(projectDirectory.ChunksDirectory.ManifestDir.DirPath).GetAllHashesAsync())
            .ToArray();

        /// <summary>
        /// Save a batch that a run of the day before bought
        /// </summary>
        private Task SavePostageBatchAsync(string[]? manifestChunkHashes = null) =>
            receiptService.SavePostageBatchAsync(
                new PostageBatchReceiptDto
                {
                    BatchId = KeptBatchId.ToString(),
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
                    ManifestChunkHashes = manifestChunkHashes ?? []
                },
                projectDirectory);

        /// <summary>
        /// Set the batch of the published video as one of the minimum depth whose buckets are all full, which lasts
        /// 300 days, and which its node gives with the depth of a dilution as soon as it is asked for
        /// </summary>
        /// <param name="isDilutionRefused">Whether a dilution fails, for a test where none is asked for</param>
        private void SetupFullGivenBatch(bool isDilutionRefused = false)
        {
            SetupPostageBatchBuckets(
                Enumerable.Repeat(2u, PostageBuckets.BucketsSize).ToArray(),
                PostageBatch.MinDepth);
            gatewayServiceMock
                .Setup(g => g.GetPostageBatchAsync(KeptBatchId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => dilutedBatches.Count == 0 ?
                    BuildPostageBatchResponse(TimeSpan.FromDays(300), PostageBatch.MinDepth) :
                    BuildPostageBatchResponse(TimeSpan.FromDays(150), dilutedBatches[^1].Depth));
            gatewayServiceMock
                .Setup(g => g.DilutePostageBatchAsync(
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<int>(),
                    It.IsAny<XDaiValue?>(),
                    It.IsAny<ulong?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((PostageBatchId batchId, int depth, XDaiValue? _, ulong? _, CancellationToken _) =>
                {
                    if (isDilutionRefused)
                        throw new InvalidOperationException("The batch must not be diluted");

                    dilutedBatches.Add((batchId, depth));
                    return EthTxHash.Zero;
                });
        }

        /// <summary>
        /// Set what the gateway answers for the batch of a run before
        /// </summary>
        private void SetupPostageBatch(
            TimeSpan ttl,
            int depth,
            bool exists = true,
            bool isUsable = true,
            int? statusCode = null,
            string? error = null,
            PostageBatchId? batchId = null) =>
            gatewayServiceMock
                .Setup(g => g.GetPostageBatchAsync(batchId ?? KeptBatchId, It.IsAny<CancellationToken>()))
                .Returns(() => statusCode is null ?
                    Task.FromResult(BuildPostageBatchResponse(ttl, depth, exists, isUsable, error)) :
                    Task.FromException<PostageBatchResponse>(BuildApiException(statusCode.Value)));

        /// <summary>
        /// Set the chunks that the gateway answers for each bucket of a batch
        /// </summary>
        private void SetupPostageBatchBuckets(uint[] collisions, int depth) =>
            gatewayServiceMock
                .Setup(g => g.GetPostageBatchBucketsAsync(It.IsAny<PostageBatchId>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PostageBucketsStatus(
                    PostageBatch.BucketDepth,
                    PostageBuckets.PostageBatchDepthToMaxCollisions(depth),
                    collisions,
                    depth));

        /// <summary>
        /// Upload a video with the chunks of its files
        /// </summary>
        private async Task UploadAsync(
            VideoUploaderService videoUploaderService,
            SourceVideo video,
            bool fundPinning,
            bool fundDownload)
        {
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await videoUploaderService.UploadVideoAsync(
                video,
                false,
                fundPinning,
                fundDownload,
                OwnerAddress,
                projectDirectory,
                TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Upload the manifest alone of a video, with the batch of its published one
        /// </summary>
        private async Task UploadManifestAsync(
            VideoUploaderService videoUploaderService,
            SourceVideo video,
            CancellationToken? cancellationToken = null)
        {
            await videoUploaderService.CreateContentChunksAsync(
                video,
                projectDirectory,
                TestContext.Current.CancellationToken);
            await videoUploaderService.UploadVideoAsync(
                video,
                true,
                false,
                false,
                OwnerAddress,
                projectDirectory,
                cancellationToken ?? TestContext.Current.CancellationToken,
                KeptBatchId);
        }

        /// <summary>
        /// Let the time pass once the batch is diluted, until the upload ends, or for the given time at most
        /// </summary>
        private async Task WaitForDilutedBatchAsync(Task uploadTask, FakeTimeProvider timeProvider, TimeSpan maxWait)
        {
            var waited = TimeSpan.Zero;
            while (!uploadTask.IsCompleted && waited < maxWait)
            {
                if (dilutedBatches.Count > 0)
                {
                    timeProvider.Advance(PostageBatchUsablePoller.DefaultPollInterval);
                    waited += PostageBatchUsablePoller.DefaultPollInterval;
                }
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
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

        private void VerifyNoDilution() =>
            gatewayServiceMock.Verify(
                g => g.DilutePostageBatchAsync(
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<int>(),
                    It.IsAny<XDaiValue?>(),
                    It.IsAny<ulong?>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);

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
