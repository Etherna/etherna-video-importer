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
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public class CleanerVideoServiceTest
    {
        // Consts.
        private const string SourceProviderName = "test-source";

        // Fields.
        private readonly Mock<IEthernaUserIndexClient> ethernaIndexClientMock = new();
        private readonly Mock<IGatewayService> gatewayServiceMock = new();
        private readonly Hasher hasher = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor.
        public CleanerVideoServiceTest()
        {
            videoProviderMock.SetupGet(p => p.SourceName).Returns(SourceProviderName);
            videoProviderMock
                .Setup(p => p.HasSourceName(It.IsAny<string>()))
                .Returns((string sourceProviderName) => sourceProviderName == SourceProviderName);
        }

        // Tests.
        [Fact]
        public async Task DeleteExogenousVideosAsync_GivesTheResultOfEachVideoRemovedFromTheIndex()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("removed", clientName: "another-client", manifestReferenceSeed: 1),
                BuildIndexedVideo("kept", clientName: CommonConsts.ImporterIdentifier, manifestReferenceSeed: 2),
                BuildIndexedVideo("removed-too", clientName: "another-client", manifestReferenceSeed: 3)
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(["removed", "removed-too"], results.Select(r => r.IndexId));
            Assert.All(results, r =>
            {
                Assert.True(r.IsRemoved);
                Assert.Null(r.Exception);
                Assert.Equal(VideoRemovalReason.Unrecognized, r.Reason);
            });
            Assert.Equal([TestData.BuildReference(1), TestData.BuildReference(3)], results.Select(r => r.Reference));
            VerifyRemovedFromIndex("removed", "removed-too");
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_GoesOnWithTheOtherVideosWhenARemovalFails()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("failing", clientName: "another-client", manifestReferenceSeed: 1),
                BuildIndexedVideo("removed", clientName: "another-client", manifestReferenceSeed: 2)
            ];
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("failing", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("index unavailable"));
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            VerifyRemovedFromIndex("failing", "removed");
            VerifyUnpinned(2); //the video that is still on the index keeps its pin
            ioServiceMock.Verify(
                io => io.WriteErrorLine("Unable to remove video with index Id failing"),
                Times.Once);
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_KeepsTheVideosWithoutAValidatedManifest()
        {
            // Setup.
            //the index gives title, description and personal data from the last valid manifest: a video still
            //waiting for its validation has none of them, whoever uploaded it
            IndexedVideo[] indexedVideos =
            [
                TestData.BuildIndexedVideo("waiting-validation")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Empty(results);
            VerifyRemovedFromIndex();
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_RemovesTheVideosWithAValidManifestWithoutPersonalData()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                TestData.BuildIndexedVideo(
                    "without-personal-data",
                    title: "title",
                    description: "description",
                    lastValidManifestReference: TestData.BuildReference(1))
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            var result = Assert.Single(results);
            Assert.Equal("without-personal-data", result.IndexId);
            Assert.True(result.IsRemoved);
            VerifyRemovedFromIndex("without-personal-data");
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_ReportsAsFailedAVideoTheIndexFailsToRemove()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("failing", clientName: "another-client", manifestReferenceSeed: 1),
                BuildIndexedVideo("removed", clientName: "another-client", manifestReferenceSeed: 2)
            ];
            var exception = new HttpRequestException("index unavailable");
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("failing", It.IsAny<CancellationToken>()))
                .ThrowsAsync(exception);
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            //the video is still on the index
            Assert.Equal(2, results.Length);
            Assert.Equal("failing", results[0].IndexId);
            Assert.False(results[0].IsRemoved);
            Assert.Same(exception, results[0].Exception);
            Assert.Equal("removed", results[1].IndexId);
            Assert.True(results[1].IsRemoved);
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_StopsAtTheEndOfTheSession()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("first", clientName: "another-client", manifestReferenceSeed: 1),
                BuildIndexedVideo("second", clientName: "another-client", manifestReferenceSeed: 2)
            ];
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("first", It.IsAny<CancellationToken>()))
                .ThrowsAsync(sessionEndedException);
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var (results, exception) = await EnumerateAsync(
                cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken));

            // Assert.
            //no other video can be removed until a new sign in: the video being removed fails, then the removals
            //stop, with the end of the session left to the run to write
            Assert.Same(sessionEndedException, exception);
            var result = Assert.Single(results);
            Assert.Equal("first", result.IndexId);
            Assert.False(result.IsRemoved);
            Assert.Same(sessionEndedException, result.Exception);
            VerifyRemovedFromIndex("first");
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
            ioServiceMock.Verify(io => io.WriteException(It.IsAny<Exception>()), Times.Never);
        }

        [Fact]
        public void DeleteExogenousVideosAsync_ThrowsWithNullVideos()
        {
            // Setup.
            var cleanerVideoService = BuildCleanerVideoService();

            // Assert.
            //the arguments are verified when the removals are asked, not when they are enumerated
            Assert.Throws<ArgumentNullException>(
                () => cleanerVideoService.DeleteExogenousVideosAsync(null!, false, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_GivesTheResultOfEachVideoRemovedFromTheIndex()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("first", sourceId: "source-1", manifestReferenceSeed: 1),
                BuildIndexedVideo("second", sourceId: "source-2")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    BuildSourceListing(),
                    indexedVideos,
                    false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(["first", "second"], results.Select(r => r.IndexId));
            Assert.All(results, r =>
            {
                Assert.True(r.IsRemoved);
                Assert.Equal(VideoRemovalReason.Missing, r.Reason);
            });
            Assert.Equal([TestData.BuildReference(1), null], results.Select(r => r.Reference));
            VerifyRemovedFromIndex("first", "second");
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_KeepsTheVideosOfOtherClientsAndSources()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("another-client", clientName: "another-client", sourceId: "missing-1"),
                BuildIndexedVideo("another-source", sourceProviderName: "another-source", sourceId: "missing-2"),
                TestData.BuildIndexedVideo("without-personal-data")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    BuildSourceListing(BuildSourceMetadata("source-1")),
                    indexedVideos,
                    false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Empty(results);
            VerifyRemovedFromIndex();
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_KeepsTheVideosOfWhichAListedVideoIsTheSource()
        {
            // Setup.
            //a source can recognize its videos by something else than the hash of their ids
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("recognized", sourceVideoId: "{id:source-1,c:from-another-collection}"),
                BuildIndexedVideo("missing", sourceVideoId: "{id:source-2,c:from-another-collection}")
            ];
            var sourceMetadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "source-1",
                isSourceOfHandler: personalData =>
                    personalData.SourceVideoId?.StartsWith("{id:source-1,", StringComparison.Ordinal) == true);
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    BuildSourceListing(sourceMetadata),
                    indexedVideos,
                    false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal("missing", Assert.Single(results).IndexId);
            VerifyRemovedFromIndex("missing");
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_KeepsTheVideosStillInTheSource()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("by-current-id", sourceId: "source-1"),
                BuildIndexedVideo("by-old-id", sourceId: "old-source-2"),
                BuildIndexedVideo("missing", sourceId: "source-3")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    BuildSourceListing(
                        BuildSourceMetadata("source-1"),
                        BuildSourceMetadata("source-2", "old-source-2")),
                    indexedVideos,
                    false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal("missing", Assert.Single(results).IndexId);
            VerifyRemovedFromIndex("missing");
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_RemovesOnlyTheVideosTheSourcesOwn()
        {
            // Setup.
            //the sources of the run decide which published videos are theirs, also of the same provider
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("owned", sourceId: "source-1"),
                BuildIndexedVideo("of-another-collection", sourceId: "source-2")
            ];
            var sourceListingMock = new Mock<SourceListing>(
                videoProviderMock.Object,
                Array.Empty<VideoMetadataBase>());
            sourceListingMock
                .Setup(l => l.Owns(It.IsAny<VideoManifestPersonalData>()))
                .Returns((VideoManifestPersonalData personalData) =>
                    personalData.SourceVideoId == hasher.ComputeHash("source-1").ToHex());
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    sourceListingMock.Object,
                    indexedVideos,
                    false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal("owned", Assert.Single(results).IndexId);
            VerifyRemovedFromIndex("owned");
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_StopsAtTheEndOfTheSession()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("first", sourceId: "source-1"),
                BuildIndexedVideo("second", sourceId: "source-2")
            ];
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("first", It.IsAny<CancellationToken>()))
                .ThrowsAsync(sessionEndedException);
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var (results, exception) = await EnumerateAsync(
                cleanerVideoService.DeleteVideosRemovedFromSourceAsync(BuildSourceListing(), indexedVideos, false, TestContext.Current.CancellationToken));

            // Assert.
            Assert.Same(sessionEndedException, exception);
            var result = Assert.Single(results);
            Assert.Equal("first", result.IndexId);
            Assert.False(result.IsRemoved);
            VerifyRemovedFromIndex("first");
        }

        [Fact]
        public void DeleteVideosRemovedFromSourceAsync_ThrowsWithNullArguments()
        {
            // Setup.
            var cleanerVideoService = BuildCleanerVideoService();

            // Assert.
            Assert.Throws<ArgumentNullException>(
                () => cleanerVideoService.DeleteVideosRemovedFromSourceAsync(BuildSourceListing(), null!, false, TestContext.Current.CancellationToken));
            Assert.Throws<ArgumentNullException>(
                () => cleanerVideoService.DeleteVideosRemovedFromSourceAsync(null!, [], false, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task Removal_DoesNotCallTheIndexInDryRun()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("exogenous", clientName: "another-client", manifestReferenceSeed: 1)
            ];
            var cleanerVideoService = BuildCleanerVideoService(isDryRun: true);

            // Action.
            var results = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            //the video is removed for the run, as its log says
            Assert.True(Assert.Single(results).IsRemoved);
            VerifyRemovedFromIndex();
        }

        [Fact]
        public async Task Removal_GivesNoResultForARemovalTheRunCancels()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("canceled", clientName: "another-client", manifestReferenceSeed: 1)
            ];
            using var cancellationTokenSource = new CancellationTokenSource();
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("canceled", It.IsAny<CancellationToken>()))
                .Returns(async (string _, CancellationToken cancellationToken) =>
                {
                    await cancellationTokenSource.CancelAsync();
                    cancellationToken.ThrowIfCancellationRequested();
                });
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var (results, exception) = await EnumerateAsync(
                cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, cancellationTokenSource.Token));

            // Assert.
            //the cancellation goes up as it is, not as a failed removal
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Empty(results);
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task Removal_GivesTheCancellationTokenToTheIndexAndTheGateway()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("exogenous", clientName: "another-client", manifestReferenceSeed: 1)
            ];
            using var cancellationTokenSource = new CancellationTokenSource();
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            //enumerated with no token of its own: a second one would be linked to the one given to the method
            var (results, exception) = await EnumerateAsync(
                cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true, cancellationTokenSource.Token));

            // Assert.
            Assert.Null(exception);
            Assert.Single(results);
            ethernaIndexClientMock.Verify(
                c => c.OwnerRemoveVideoAsync("exogenous", cancellationTokenSource.Token),
                Times.Once);
            gatewayServiceMock.Verify(
                g => g.DeletePinAsync(TestData.BuildReference(1), cancellationTokenSource.Token),
                Times.Once);
        }

        [Fact]
        public async Task Removal_RemovesNoOtherVideoWhenCanceled()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("first", sourceId: "source-1"),
                BuildIndexedVideo("second", sourceId: "source-2")
            ];
            using var cancellationTokenSource = new CancellationTokenSource();
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("first", It.IsAny<CancellationToken>()))
                .Returns(() => cancellationTokenSource.CancelAsync());
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            //canceled during the first removal, which completes
            var (results, exception) = await EnumerateAsync(cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                BuildSourceListing(),
                indexedVideos,
                false,
                cancellationTokenSource.Token));

            // Assert.
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            var result = Assert.Single(results);
            Assert.Equal("first", result.IndexId);
            Assert.True(result.IsRemoved);
            VerifyRemovedFromIndex("first");
        }

        [Fact]
        public async Task Removal_DoesNotUnpinWhenNotRequired()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("exogenous", clientName: "another-client", manifestReferenceSeed: 1)
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            VerifyRemovedFromIndex("exogenous");
            VerifyUnpinned();
        }

        [Fact]
        public async Task Removal_DoesNotUnpinAVideoWithoutAValidManifest()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("missing", sourceId: "source-1")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    BuildSourceListing(),
                    indexedVideos,
                    true, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            VerifyRemovedFromIndex("missing");
            VerifyUnpinned();
        }

        [Fact]
        public async Task Removal_IsRemovedAlsoWhenTheGatewayFailsToUnpin()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("exogenous", clientName: "another-client", manifestReferenceSeed: 1)
            ];
            gatewayServiceMock
                .Setup(g => g.DeletePinAsync(It.IsAny<SwarmReference>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("gateway unavailable"));
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var results = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            //the video is out of the index, the failed unpin stays in the log
            Assert.True(Assert.Single(results).IsRemoved);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(
                    $"Unable to unpin resource with reference {TestData.BuildReference(1)} from gateway"),
                Times.Once);
        }

        [Fact]
        public async Task Removal_StopsAtTheEndOfTheSessionWhileUnpinning()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("first", clientName: "another-client", manifestReferenceSeed: 1),
                BuildIndexedVideo("second", clientName: "another-client", manifestReferenceSeed: 2)
            ];
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            gatewayServiceMock
                .Setup(g => g.DeletePinAsync(It.IsAny<SwarmReference>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(sessionEndedException);
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var (results, exception) = await EnumerateAsync(
                cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true, TestContext.Current.CancellationToken));

            // Assert.
            //the video is out of the index before the session ends
            Assert.Same(sessionEndedException, exception);
            var result = Assert.Single(results);
            Assert.Equal("first", result.IndexId);
            Assert.True(result.IsRemoved);
            VerifyRemovedFromIndex("first");
        }

        [Fact]
        public async Task Removal_UnpinsTheLastValidManifestWhenRequired()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("missing", sourceId: "source-1", manifestReferenceSeed: 1)
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                    BuildSourceListing(),
                    indexedVideos,
                    true, TestContext.Current.CancellationToken)
                .ToArrayAsync(TestContext.Current.CancellationToken);

            // Assert.
            VerifyRemovedFromIndex("missing");
            VerifyUnpinned(1);
        }

        // Helpers.
        /// <summary>
        /// Enumerate the results until the enumeration ends, or throws
        /// </summary>
        private static async Task<(List<VideoRemovalResult> Results, Exception? Exception)> EnumerateAsync(
            IAsyncEnumerable<VideoRemovalResult> removalResults)
        {
            List<VideoRemovalResult> results = [];
            var exception = await Record.ExceptionAsync(async () =>
            {
                await foreach (var result in removalResults)
                    results.Add(result);
            });
            return (results, exception);
        }

        private CleanerVideoService BuildCleanerVideoService(bool isDryRun = false) =>
            new(
                ethernaIndexClientMock.Object,
                gatewayServiceMock.Object,
                hasher,
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(new CleanerVideoServiceOptions { IsDryRun = isDryRun }));

        private IndexedVideo BuildIndexedVideo(
            string id,
            string clientName = CommonConsts.ImporterIdentifier,
            string sourceProviderName = SourceProviderName,
            string sourceId = "source-id",
            int? manifestReferenceSeed = null,
            string? sourceVideoId = null) =>
            TestData.BuildIndexedVideo(
                id,
                new VideoManifestPersonalData(
                    clientName,
                    "0.4.0",
                    sourceProviderName,
                    sourceVideoId ?? hasher.ComputeHash(sourceId).ToHex(),
                    null,
                    null),
                "title",
                "description",
                manifestReferenceSeed is null ? (SwarmReference?)null : TestData.BuildReference(manifestReferenceSeed.Value));

        private SourceListing BuildSourceListing(params VideoMetadataBase[] videosMetadata) =>
            new(videoProviderMock.Object, videosMetadata);

        private VideoMetadataBase BuildSourceMetadata(string sourceId, params string[] sourceOldIds) =>
            new TestVideoMetadata(videoProviderMock.Object, sourceId, sourceOldIds: sourceOldIds);

        private void VerifyRemovedFromIndex(params string[] expectedVideoIds)
        {
            var removedVideoIds = ethernaIndexClientMock.Invocations
                .Where(i => i.Method.Name == nameof(IEthernaUserIndexClient.OwnerRemoveVideoAsync))
                .Select(i => (string)i.Arguments[0]!);
            Assert.Equal(expectedVideoIds, removedVideoIds);
        }

        private void VerifyUnpinned(params int[] expectedReferenceSeeds)
        {
            var unpinnedReferences = gatewayServiceMock.Invocations
                .Where(i => i.Method.Name == nameof(IGatewayService.DeletePinAsync))
                .Select(i => (SwarmReference)i.Arguments[0]!);
            Assert.Equal(expectedReferenceSeeds.Select(TestData.BuildReference), unpinnedReferences);
        }
    }
}
