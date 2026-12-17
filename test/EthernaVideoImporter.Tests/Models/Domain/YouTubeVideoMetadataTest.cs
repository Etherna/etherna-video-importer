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
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public sealed class YouTubeVideoMetadataTest : IDisposable
    {
        // Consts.
        private const string PlaylistId = "PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf";
        private const string VideoId = "dQw4w9WgXcQ";

        // Fields.
        private readonly FakeYouTube fakeYouTube = new();
        private readonly Hasher hasher = new();
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor and dispose.
        public YouTubeVideoMetadataTest()
        {
            videoProviderMock.SetupGet(p => p.SourceName).Returns("youtube");
        }

        public void Dispose() => fakeYouTube.Dispose();

        // Tests.
        [Theory]
        [InlineData(null)]
        [InlineData(PlaylistId)]
        public async Task BuildPublishedSourceIds_GivesTheVideoItsChannelAndThePlaylistItIsImportedFrom(
            string? playlistId)
        {
            // Setup.
            var metadata = await BuildFetchedMetadataAsync(playlistId);

            // Action.
            var result = metadata.BuildPublishedSourceIds(hasher, null);

            // Assert.
            //the id of the video in clear
            Assert.Equal(new PublishedSourceIds(VideoId, FakeYouTube.ChannelId, playlistId), result);
        }

        [Theory]
        [InlineData(null, "PLpublished")]
        [InlineData(PlaylistId, null)]
        public async Task BuildPublishedSourceIds_KeepsTheCollectionTheIndexedVideoWasPublishedFrom(
            string? playlistId,
            string? indexedPlaylistId)
        {
            // Setup.
            //another collection that lists the video doesn't take it
            var metadata = await BuildFetchedMetadataAsync(playlistId);

            // Action.
            var result = metadata.BuildPublishedSourceIds(
                hasher,
                BuildPersonalData("youtube", VideoId, FakeYouTube.ChannelId, indexedPlaylistId));

            // Assert.
            Assert.Equal(new PublishedSourceIds(VideoId, FakeYouTube.ChannelId, indexedPlaylistId), result);
        }

        [Theory]
        [InlineData("anotherVideo", "PLpublished")]
        [InlineData("0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0", null)]
        public async Task BuildPublishedSourceIds_TakesNothingFromTheIdsOfAnotherVideo(
            string indexedSourceVideoId,
            string? indexedPlaylistId)
        {
            // Setup.
            var metadata = await BuildFetchedMetadataAsync(PlaylistId);

            // Action.
            var result = metadata.BuildPublishedSourceIds(
                hasher,
                BuildPersonalData("youtube", indexedSourceVideoId, "UCanotherchannelxxxxxxxx", indexedPlaylistId));

            // Assert.
            Assert.Equal(new PublishedSourceIds(VideoId, FakeYouTube.ChannelId, PlaylistId), result);
        }

        [Fact]
        public void BuildPublishedSourceIds_ThrowsBeforeTheChannelIsFetched()
        {
            // Setup.
            var metadata = BuildMetadata(null);

            // Assert.
            Assert.Throws<InvalidOperationException>(() => metadata.BuildPublishedSourceIds(hasher, null));
        }

        [Fact]
        public void IsSourceOf_IsFalseForAVideoPublishedByThePreviousVersions()
        {
            // Setup.
            //they gave the hash of the video id
            var metadata = BuildMetadata(null);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.3.12.0",
                "youtube",
                hasher.ComputeHash(VideoId).ToHex(),
                null,
                null);

            // Action.
            var result = metadata.IsSourceOf(personalData, hasher);

            // Assert.
            Assert.False(result);
        }

        [Theory]
        [InlineData("youtube", VideoId, null, true)]
        [InlineData("youtube", VideoId, "PLanotherplaylist", true)]
        [InlineData("youtube", "anotherVideo", null, false)]
        [InlineData("json", VideoId, null, false)]
        public void IsSourceOf_RecognizesTheVideoByItsIdWhateverItsCollection(
            string sourceProviderName,
            string sourceVideoId,
            string? sourcePlaylistId,
            bool expectedResult)
        {
            // Setup.
            //it is recognized also before its metadata are fetched
            var metadata = BuildMetadata(PlaylistId);
            var personalData = BuildPersonalData(
                sourceProviderName,
                sourceVideoId,
                "UCanotherchannelxxxxxxxx",
                sourcePlaylistId);

            // Action.
            var result = metadata.IsSourceOf(personalData, hasher);

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        // Helpers.
        private static VideoManifestPersonalData BuildPersonalData(
            string sourceProviderName,
            string sourceVideoId,
            string sourceChannelId,
            string? sourcePlaylistId) =>
            new(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                sourceProviderName,
                sourceVideoId,
                sourceChannelId,
                sourcePlaylistId);

        private async Task<YouTubeVideoMetadata> BuildFetchedMetadataAsync(string? playlistId)
        {
            fakeYouTube.AddVideo(VideoId, "My title", "My description", "My channel", 212);
            var metadata = BuildMetadata(playlistId);
            Assert.True(await metadata.TryFetchMetadataAsync(
                Mock.Of<IIoService>(),
                TestContext.Current.CancellationToken));
            return metadata;
        }

        private YouTubeVideoMetadata BuildMetadata(string? playlistId) =>
            new(
                fakeYouTube.BuildDownloader(),
                $"https://www.youtube.com/watch?v={VideoId}",
                playlistId,
                playlistId is null ? null : "My playlist",
                videoProviderMock.Object);
    }
}
