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
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public class YouTubeSourceListingTest
    {
        // Consts.
        private const string ChannelX = "UCxxxxxxxxxxxxxxxxxxxxxx";
        private const string ChannelY = "UCyyyyyyyyyyyyyyyyyyyyyy";
        private const string PlaylistP = "PLpppppppppppppppppppppppppppppppp";
        private const string PlaylistQ = "PLqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq";

        // Fields.
        private readonly Mock<IVideoProvider> videoProviderMock = new();

        // Constructor.
        public YouTubeSourceListingTest()
        {
            videoProviderMock.SetupGet(p => p.SourceName).Returns("youtube");
            videoProviderMock
                .Setup(p => p.HasSourceName(It.IsAny<string>()))
                .Returns((string sourceProviderName) => sourceProviderName == "youtube");
        }

        // Tests.
        [Fact]
        public void Owns_IsFalseForAVideoOfAnotherProvider()
        {
            // Setup.
            var sourceListing = BuildSourceListing(channelIds: [ChannelX]);

            // Action.
            var result = sourceListing.Owns(new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                "json",
                $"{{id:dQw4w9WgXcQ,c:{ChannelX}}}",
                null,
                null));

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void Owns_IsFalseForAVideoPublishedByThePreviousVersions()
        {
            // Setup.
            //they gave the hash of the video id, with no channel
            var sourceListing = BuildSourceListing(channelIds: [ChannelX], playlistIds: [PlaylistP]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(new string('a', 64)));

            // Assert.
            Assert.False(result);
        }

        [Fact]
        public void Owns_IsFalseWithoutCollections()
        {
            // Setup.
            //the sources are videos alone
            var sourceListing = BuildSourceListing();

            // Action.
            var result = sourceListing.Owns(BuildPersonalData($"{{id:dQw4w9WgXcQ,c:{ChannelX}}}"));

            // Assert.
            Assert.False(result);
        }

        [Theory]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelX}}}", true)]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelX},p:{PlaylistQ}}}", true)] //a channel owns its videos of any playlist
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY}}}", false)]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY},p:{PlaylistQ}}}", false)]
        public void Owns_IsTrueForTheVideosOfAChannelSource(string sourceVideoId, bool expectedResult)
        {
            // Setup.
            var sourceListing = BuildSourceListing(channelIds: [ChannelX]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(sourceVideoId));

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Theory]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelX}}}", true)]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY},p:{PlaylistP}}}", true)]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY},p:{PlaylistQ}}}", false)]
        public void Owns_IsTrueForTheVideosOfAnyOfTheSources(string sourceVideoId, bool expectedResult)
        {
            // Setup.
            var sourceListing = BuildSourceListing(channelIds: [ChannelX], playlistIds: [PlaylistP]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(sourceVideoId));

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Theory]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY},p:{PlaylistP}}}", true)]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY},p:{PlaylistQ}}}", false)]
        [InlineData($"{{id:dQw4w9WgXcQ,c:{ChannelY}}}", false)] //a playlist doesn't own the videos of its channels
        public void Owns_IsTrueForTheVideosPublishedFromAPlaylistSource(string sourceVideoId, bool expectedResult)
        {
            // Setup.
            var sourceListing = BuildSourceListing(playlistIds: [PlaylistP]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(sourceVideoId));

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        // Helpers.
        private static VideoManifestPersonalData BuildPersonalData(string sourceVideoId) =>
            new(CommonConsts.ImporterIdentifier, "0.4.0.0", "youtube", sourceVideoId, null, null);

        private YouTubeSourceListing BuildSourceListing(
            string[]? channelIds = null,
            string[]? playlistIds = null) =>
            new(videoProviderMock.Object, [], channelIds ?? [], playlistIds ?? []);
    }
}
