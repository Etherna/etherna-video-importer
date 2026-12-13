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
using Etherna.VideoImporter.Services;
using Moq;
using System;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public class SourceListingTest
    {
        // Fields.
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor.
        public SourceListingTest()
        {
            videoProviderMock
                .Setup(p => p.HasSourceName(It.IsAny<string>()))
                .Returns((string sourceProviderName) => sourceProviderName == "test-source");
        }

        // Tests.
        [Theory]
        [InlineData("test-source", true)]
        [InlineData("another-source", false)]
        public void Owns_IsTrueForAVideoWithAnIdAndASourceNameOfItsProvider(string sourceProviderName, bool expectedResult)
        {
            // Setup.
            //also a video that the sources don't list
            var sourceListing = new SourceListing(videoProviderMock.Object, []);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                sourceProviderName,
                "source-video-id",
                null,
                null);

            // Action.
            var result = sourceListing.Owns(personalData);

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Theory]
        [InlineData("{\"v\":\"1\",\"cliName\":\"{client}\",\"cliV\":\"0.4.0.0\",\"srcName\":\"test-source\",\"srcVId\":\"\"}")]
        [InlineData("{\"v\":\"2\",\"cn\":\"{client}\",\"cv\":\"0.4.0.0\",\"sn\":\"test-source\",\"sid\":\"\"}")]
        [InlineData("{\"v\":\"2\",\"cn\":\"{client}\",\"cv\":\"0.4.0.0\",\"sn\":\"test-source\"}")]
        public void Owns_IsFalseForAVideoWithoutASourceVideoId(string rawPersonalData)
        {
            // Setup.
            //the personal data as read from a manifest, also with no source video id at all, as only version 2 allows
            var sourceListing = new SourceListing(videoProviderMock.Object, []);
            Assert.True(VideoManifestPersonalData.TryDeserialize(
                rawPersonalData.Replace("{client}", CommonConsts.ImporterIdentifier, StringComparison.Ordinal),
                out var personalData));
            Assert.Equal("test-source", personalData.SourceProviderName);

            // Action.
            var result = sourceListing.Owns(personalData);

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void Owns_ThrowsWithNullPersonalData()
        {
            // Setup.
            var sourceListing = new SourceListing(videoProviderMock.Object, []);

            // Assert.
            Assert.Throws<ArgumentNullException>(() => sourceListing.Owns(null!));
        }

        [Fact]
        public void VideosMetadata_AreTheListedVideosInTheirOrder()
        {
            // Setup.
            var firstMetadata = new TestVideoMetadata(videoProviderMock.Object, "source-1");
            var secondMetadata = new TestVideoMetadata(videoProviderMock.Object, "source-2");

            // Action.
            var sourceListing = new SourceListing(videoProviderMock.Object, [firstMetadata, secondMetadata]);

            // Assert.
            Assert.Equal([firstMetadata, secondMetadata], sourceListing.VideosMetadata);
        }
    }
}
