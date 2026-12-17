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
    public class VideoMetadataBaseTest
    {
        // Fields.
        private readonly Hasher hasher = new();
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor.
        public VideoMetadataBaseTest()
        {
            videoProviderMock.SetupGet(p => p.SourceName).Returns("test-source");
            videoProviderMock
                .Setup(p => p.HasSourceName(It.IsAny<string>()))
                .Returns((string sourceProviderName) => sourceProviderName == "test-source");
        }

        // Tests.
        [Fact]
        public void AllSourceIds_ListsTheCurrentIdBeforeTheOldOnes()
        {
            // Setup.
            var metadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "current-id",
                sourceOldIds: ["old-id-1", "old-id-2"]);

            // Assert.
            Assert.Equal(["current-id", "old-id-1", "old-id-2"], metadata.AllSourceIds);
        }

        [Fact]
        public void AllSourceIds_ListsOnlyTheCurrentIdWithoutOldIds()
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "current-id");

            // Assert.
            Assert.Equal(["current-id"], metadata.AllSourceIds);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("indexed-source-video-id")]
        public void BuildPublishedSourceIds_IsTheHashOfTheSourceId(string? indexedSourceVideoId)
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "current-id", sourceOldIds: ["old-id"]);
            var indexedPersonalData = indexedSourceVideoId is null ?
                null :
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    "0.4.0.0",
                    "test-source",
                    indexedSourceVideoId,
                    "indexed-channel",
                    "indexed-playlist");

            // Action.
            var result = metadata.BuildPublishedSourceIds(hasher, indexedPersonalData);

            // Assert.
            //with no channel and no playlist
            Assert.Equal(new PublishedSourceIds(hasher.ComputeHash("current-id").ToHex()), result);
        }

        [Fact]
        public void Data_IsReturnedOnceFetched()
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "id");

            // Action.
            metadata.SetFetchedData("My title", "My description", TimeSpan.FromSeconds(42));

            // Assert.
            Assert.True(metadata.IsDataFetched);
            Assert.Equal("My description", metadata.Description);
            Assert.Equal(TimeSpan.FromSeconds(42), metadata.Duration);
            Assert.Equal("My title", metadata.Title);
        }

        [Fact]
        public void Data_ThrowsWhenNotFetched()
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "id");

            // Assert.
            Assert.False(metadata.IsDataFetched);
            Assert.Throws<InvalidOperationException>(() => metadata.Description);
            Assert.Throws<InvalidOperationException>(() => metadata.Duration);
            Assert.Throws<InvalidOperationException>(() => metadata.Title);
        }

        [Theory]
        [InlineData(null, "description", 10)]
        [InlineData("title", null, 10)]
        [InlineData("title", "description", null)]
        public void IsDataFetched_IsFalseWhenAnyDataIsMissing(string? title, string? description, int? durationSeconds)
        {
            // Setup.
            var metadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "id",
                title,
                description,
                durationSeconds is null ? null : TimeSpan.FromSeconds(durationSeconds.Value));

            // Assert.
            Assert.False(metadata.IsDataFetched);
        }

        [Fact]
        public void IsDataFetched_IsTrueWithAnEmptyDescription()
        {
            // Setup.
            var metadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "id",
                "title",
                "",
                TimeSpan.FromSeconds(10));

            // Assert.
            Assert.True(metadata.IsDataFetched);
        }

        [Fact]
        public void IsSourceOf_IsFalseForAnIdThatIsNotHashed()
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "current-id");
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                "test-source",
                "current-id",
                null,
                null);

            // Action.
            var result = metadata.IsSourceOf(personalData, hasher);

            // Assert.
            Assert.False(result);
        }

        [Theory]
        [InlineData("test-source", "current-id", true)]
        [InlineData("test-source", "old-id", true)]
        [InlineData("test-source", "another-id", false)]
        [InlineData("another-source", "current-id", false)]
        public void IsSourceOf_IsTrueForTheHashOfAnIdOfTheVideoFromItsProvider(
            string sourceProviderName,
            string hashedSourceId,
            bool expectedResult)
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "current-id", sourceOldIds: ["old-id"]);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                sourceProviderName,
                hasher.ComputeHash(hashedSourceId).ToHex(),
                null,
                null);

            // Action.
            var result = metadata.IsSourceOf(personalData, hasher);

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Theory]
        [InlineData(null, "description", false)]
        [InlineData("title", null, false)]
        [InlineData("title", "description", true)]
        public void IsTextFetched_IsTrueWithTitleAndDescriptionAlsoWithoutTheDuration(
            string? title,
            string? description,
            bool expectedIsTextFetched)
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "id", title, description);

            // Assert.
            Assert.False(metadata.IsDataFetched);
            Assert.Equal(expectedIsTextFetched, metadata.IsTextFetched);
        }

        [Fact]
        public void PublishedSourceName_IsTheOneOfTheVideoProvider()
        {
            // Setup.
            videoProviderMock.SetupGet(p => p.PublishedSourceName).Returns("test-published-source");
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "id");

            // Assert.
            Assert.Equal("test-published-source", metadata.PublishedSourceName);
        }

        [Fact]
        public void SourceName_IsTheNameOfTheVideoProvider()
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "id");

            // Assert.
            Assert.Equal("test-source", metadata.SourceName);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_SucceedsByDefaultWithoutFetchingAnything()
        {
            // Setup.
            var metadata = new TestVideoMetadata(videoProviderMock.Object, "id");

            // Action.
            var result = await metadata.TryFetchMetadataAsync(
                Mock.Of<IIoService>(),
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.True(result);
            Assert.False(metadata.IsDataFetched);
        }
    }
}
