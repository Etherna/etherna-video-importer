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
using Etherna.VideoImporter.Core.Services;
using Moq;
using System;
using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    public class SourceListingTest
    {
        // Fields.
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor.
        public SourceListingTest()
        {
            videoProviderMock.SetupGet(p => p.SourceName).Returns("test-source");
        }

        // Tests.
        [Theory]
        [InlineData("test-source", true)]
        [InlineData("another-source", false)]
        public void Owns_IsTrueForEveryVideoPublishedFromItsProvider(string sourceProviderName, bool expectedResult)
        {
            // Setup.
            //also a video that the sources don't list
            var sourceListing = new SourceListing(videoProviderMock.Object, []);
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                sourceProviderName,
                "source-video-id");

            // Action.
            var result = sourceListing.Owns(personalData);

            // Assert.
            Assert.Equal(expectedResult, result);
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
