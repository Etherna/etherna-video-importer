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

using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Options;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Core.Services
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
        }

        // Tests.
        [Fact]
        public async Task DeleteExogenousVideosAsync_CountsOnlyTheVideosRemovedFromTheIndex()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("removed", clientName: "another-client"),
                BuildIndexedVideo("kept", clientName: CommonConsts.ImporterIdentifier),
                BuildIndexedVideo("removed-too", clientName: "another-client")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var result = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false);

            // Assert.
            Assert.Equal(2, result);
            VerifyRemovedFromIndex("removed", "removed-too");
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_DoesNotCountAVideoTheIndexFailsToRemove()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("failing", clientName: "another-client"),
                BuildIndexedVideo("removed", clientName: "another-client")
            ];
            ethernaIndexClientMock
                .Setup(c => c.OwnerRemoveVideoAsync("failing", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("index unavailable"));
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var result = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false);

            // Assert.
            Assert.Equal(1, result);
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
            await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true);

            // Assert.
            VerifyRemovedFromIndex("failing", "removed");
            VerifyUnpinned(2); //the video that is still on the index keeps its pin
            ioServiceMock.Verify(
                io => io.WriteErrorLine("Unable to remove video with index Id failing", true),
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
            var result = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false);

            // Assert.
            Assert.Equal(0, result);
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
            var result = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false);

            // Assert.
            Assert.Equal(1, result);
            VerifyRemovedFromIndex("without-personal-data");
        }

        [Fact]
        public async Task DeleteExogenousVideosAsync_ThrowsWithNullVideos()
        {
            // Setup.
            var cleanerVideoService = BuildCleanerVideoService();

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => cleanerVideoService.DeleteExogenousVideosAsync(null!, false));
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
            var result = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                [BuildSourceMetadata("source-1")],
                indexedVideos,
                false,
                SourceProviderName);

            // Assert.
            Assert.Equal(0, result);
            VerifyRemovedFromIndex();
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
            var result = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                [
                    BuildSourceMetadata("source-1"),
                    BuildSourceMetadata("source-2", "old-source-2")
                ],
                indexedVideos,
                false,
                SourceProviderName);

            // Assert.
            Assert.Equal(1, result);
            VerifyRemovedFromIndex("missing");
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_RemovesEveryVideoWhenTheSourceIsEmpty()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("first", sourceId: "source-1"),
                BuildIndexedVideo("second", sourceId: "source-2")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            var result = await cleanerVideoService.DeleteVideosRemovedFromSourceAsync(
                [],
                indexedVideos,
                false,
                SourceProviderName);

            // Assert.
            Assert.Equal(2, result);
            VerifyRemovedFromIndex("first", "second");
        }

        [Fact]
        public async Task DeleteVideosRemovedFromSourceAsync_ThrowsWithNullIndexedVideos()
        {
            // Setup.
            var cleanerVideoService = BuildCleanerVideoService();

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(
                () => cleanerVideoService.DeleteVideosRemovedFromSourceAsync([], null!, false, SourceProviderName));
        }

        [Fact]
        public async Task Removal_DoesNotCallTheIndexInDryRun()
        {
            // Setup.
            IndexedVideo[] indexedVideos =
            [
                BuildIndexedVideo("exogenous", clientName: "another-client")
            ];
            var cleanerVideoService = BuildCleanerVideoService(isDryRun: true);

            // Action.
            var result = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false);

            // Assert.
            Assert.Equal(1, result);
            VerifyRemovedFromIndex();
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
            await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, false);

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
                BuildIndexedVideo("exogenous", clientName: "another-client")
            ];
            var cleanerVideoService = BuildCleanerVideoService();

            // Action.
            await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true);

            // Assert.
            VerifyRemovedFromIndex("exogenous");
            VerifyUnpinned();
        }

        [Fact]
        public async Task Removal_StillCountsAVideoTheGatewayFailsToUnpin()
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
            var result = await cleanerVideoService.DeleteExogenousVideosAsync(indexedVideos, true);

            // Assert.
            Assert.Equal(1, result);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(
                    $"Unable to unpin resource with reference {TestData.BuildReference(1)} from gateway",
                    true),
                Times.Once);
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
                [],
                indexedVideos,
                true,
                SourceProviderName);

            // Assert.
            VerifyRemovedFromIndex("missing");
            VerifyUnpinned(1);
        }

        // Helpers.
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
            int? manifestReferenceSeed = null) =>
            TestData.BuildIndexedVideo(
                id,
                new VideoManifestPersonalData(
                    clientName,
                    "0.4.0",
                    sourceProviderName,
                    hasher.ComputeHash(sourceId).ToHex()),
                "title",
                "description",
                manifestReferenceSeed is null ? (SwarmReference?)null : TestData.BuildReference(manifestReferenceSeed.Value));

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
