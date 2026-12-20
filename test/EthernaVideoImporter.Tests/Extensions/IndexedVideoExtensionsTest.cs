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
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using Xunit;

namespace Etherna.VideoImporter.Extensions
{
    public class IndexedVideoExtensionsTest
    {
        // Consts.
        private const string Description = "My description";
        private const string SourceId = "source-id";
        private const string Title = "My title";

        // Fields.
        private readonly Hasher hasher = new();
        private readonly TestVideoMetadata metadata = new(
            Mock.Of<IVideoProvider>(),
            SourceId,
            Title,
            Description,
            TimeSpan.FromSeconds(10),
            ["old-source-id"]);

        // Tests.
        [Theory]
        [InlineData("source-id", "my-channel", "kept", true)]
        [InlineData("another-source-id", "my-channel", "kept", false)]
        [InlineData("source-id", "another-channel", "kept", false)]
        [InlineData("source-id", "my-channel", "another-playlist", false)]
        public void HasEqualMetadata_ComparesTheSourceIdsTheMetadataBuildFromTheIndexedOnes(
            string indexedSourceVideoId,
            string indexedChannelId,
            string indexedPlaylistId,
            bool expectedResult)
        {
            // Setup.
            //a source can keep in a new manifest a part of the source ids of the indexed one
            var keepingMetadata = new TestVideoMetadata(
                Mock.Of<IVideoProvider>(),
                SourceId,
                Title,
                Description,
                buildPublishedSourceIdsHandler: indexedPersonalData => new PublishedSourceIds(
                    "source-id",
                    "my-channel",
                    indexedPersonalData?.SourcePlaylistId == "kept" ? "kept" : "new-playlist"));
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    "0.4.0",
                    "test-source",
                    indexedSourceVideoId,
                    indexedChannelId,
                    indexedPlaylistId),
                Title,
                Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(keepingMetadata, hasher);

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Fact]
        public void HasEqualMetadata_ComparesNoDefaultText()
        {
            // Setup.
            //a default text doesn't replace the one of the published video, but its ids do
            var defaultTextMetadata = new TestVideoMetadata(
                Mock.Of<IVideoProvider>(), SourceId, "my-file", "", hasDefaultText: true);

            // Assert.
            Assert.True(TestData.BuildIndexedVideo("index-id", BuildPersonalData(SourceId), Title, Description)
                .HasEqualMetadata(defaultTextMetadata, hasher));
            Assert.False(TestData.BuildIndexedVideo("index-id", BuildPersonalData("another-source-id"), Title, Description)
                .HasEqualMetadata(defaultTextMetadata, hasher));
        }

        [Fact]
        public void HasEqualMetadata_IsFalseWhenTheDescriptionDiffers()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                BuildPersonalData(SourceId),
                Title,
                "Another description");

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void HasEqualMetadata_IsFalseWhenTheSourceIdDiffers()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                BuildPersonalData("another-source-id"),
                Title,
                Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void HasEqualMetadata_IsFalseWhenTheSourceIdIsNotHashed()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                new VideoManifestPersonalData(CommonConsts.ImporterIdentifier, "0.4.0", "test-source", SourceId, null, null),
                Title,
                Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void HasEqualMetadata_IsFalseWhenTheTitleDiffers()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                BuildPersonalData(SourceId),
                "Another title",
                Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void HasEqualMetadata_IsFalseWhenTheVideoHasAnOldSourceId()
        {
            // Setup.
            //only the current id of the source is compared: a video indexed with an old id has to be updated
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                BuildPersonalData("old-source-id"),
                Title,
                Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void HasEqualMetadata_IsFalseWithoutPersonalData()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo("index-id", null, Title, Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void HasEqualMetadata_IsTrueWhenSourceIdTitleAndDescriptionAreEqual()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo(
                "index-id",
                BuildPersonalData(SourceId),
                Title,
                Description);

            // Action.
            var result = indexedVideo.HasEqualMetadata(metadata, hasher);

            // Assert.
            Assert.True(result);
        }

        [Fact]
        public void HasEqualMetadata_ThrowsWithNullArguments()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo("index-id");

            // Assert.
            Assert.Throws<ArgumentNullException>(() => indexedVideo.HasEqualMetadata(metadata, null!));
            Assert.Throws<ArgumentNullException>(() => indexedVideo.HasEqualMetadata(null!, hasher));
            Assert.Throws<ArgumentNullException>(
                () => IndexedVideoExtensions.HasEqualMetadata(null!, metadata, hasher));
        }

        // Helpers.
        private VideoManifestPersonalData BuildPersonalData(string sourceId) =>
            new(
                CommonConsts.ImporterIdentifier,
                "0.4.0",
                "test-source",
                hasher.ComputeHash(sourceId).ToHex(),
                null,
                null);
    }
}
