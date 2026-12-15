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
        [InlineData(null, $"{{id:{VideoId},c:{FakeYouTube.ChannelId}}}")]
        [InlineData(PlaylistId, $"{{id:{VideoId},c:{FakeYouTube.ChannelId},p:{PlaylistId}}}")]
        public async Task BuildSourceVideoId_GivesTheVideoItsChannelAndThePlaylistItIsImportedFrom(
            string? playlistId,
            string expectedSourceVideoId)
        {
            // Setup.
            var metadata = await BuildFetchedMetadataAsync(playlistId);

            // Action.
            var result = metadata.BuildSourceVideoId(hasher, null);

            // Assert.
            Assert.Equal(expectedSourceVideoId, result);
        }

        [Theory]
        [InlineData(null, $"{{id:{VideoId},c:{FakeYouTube.ChannelId},p:PLpublished}}")]
        [InlineData(PlaylistId, $"{{id:{VideoId},c:{FakeYouTube.ChannelId}}}")]
        public async Task BuildSourceVideoId_KeepsTheCollectionTheIndexedVideoWasPublishedFrom(
            string? playlistId,
            string indexedSourceVideoId)
        {
            // Setup.
            //another collection that lists the video doesn't take it
            var metadata = await BuildFetchedMetadataAsync(playlistId);

            // Action.
            var result = metadata.BuildSourceVideoId(hasher, indexedSourceVideoId);

            // Assert.
            Assert.Equal(indexedSourceVideoId, result);
        }

        [Theory]
        [InlineData("{id:anotherVideo,c:UCanotherchannelxxxxxxxx,p:PLpublished}")]
        [InlineData("0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0")]
        public async Task BuildSourceVideoId_TakesNothingFromTheIdOfAnotherVideo(string indexedSourceVideoId)
        {
            // Setup.
            var metadata = await BuildFetchedMetadataAsync(PlaylistId);

            // Action.
            var result = metadata.BuildSourceVideoId(hasher, indexedSourceVideoId);

            // Assert.
            Assert.Equal($"{{id:{VideoId},c:{FakeYouTube.ChannelId},p:{PlaylistId}}}", result);
        }

        [Fact]
        public void BuildSourceVideoId_ThrowsBeforeTheChannelIsFetched()
        {
            // Setup.
            var metadata = BuildMetadata(null);

            // Assert.
            Assert.Throws<InvalidOperationException>(() => metadata.BuildSourceVideoId(hasher, null));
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
        [InlineData("youtube", $"{{id:{VideoId},c:UCanotherchannelxxxxxxxx}}", true)]
        [InlineData("youtube", $"{{id:{VideoId},c:UCanotherchannelxxxxxxxx,p:PLanotherplaylist}}", true)]
        [InlineData("youtube", "{id:anotherVideo,c:UCanotherchannelxxxxxxxx}", false)]
        [InlineData("json", $"{{id:{VideoId},c:UCanotherchannelxxxxxxxx}}", false)]
        public void IsSourceOf_RecognizesTheVideoByItsIdWhateverItsCollection(
            string sourceProviderName,
            string sourceVideoId,
            bool expectedResult)
        {
            // Setup.
            //it is recognized also before its metadata are fetched
            var metadata = BuildMetadata(PlaylistId);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                sourceProviderName,
                sourceVideoId,
                null,
                null);

            // Action.
            var result = metadata.IsSourceOf(personalData, hasher);

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        // Helpers.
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
