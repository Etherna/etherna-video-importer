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
        private const string VideoId = "dQw4w9WgXcQ";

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
                VideoId,
                ChannelX,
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
            var result = sourceListing.Owns(BuildPersonalData(null, null, new string('a', 64)));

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
            var result = sourceListing.Owns(BuildPersonalData(ChannelX, null));

            // Assert.
            Assert.False(result);
        }

        [Theory]
        [InlineData(ChannelX, null, true)]
        [InlineData(ChannelX, PlaylistQ, true)] //a channel owns its videos of any playlist
        [InlineData(ChannelY, null, false)]
        [InlineData(ChannelY, PlaylistQ, false)]
        public void Owns_IsTrueForTheVideosOfAChannelSource(string? sourceChannelId, string? sourcePlaylistId, bool expectedResult)
        {
            // Setup.
            var sourceListing = BuildSourceListing(channelIds: [ChannelX]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(sourceChannelId, sourcePlaylistId));

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Theory]
        [InlineData(ChannelX, null, true)]
        [InlineData(ChannelY, PlaylistP, true)]
        [InlineData(ChannelY, PlaylistQ, false)]
        public void Owns_IsTrueForTheVideosOfAnyOfTheSources(string? sourceChannelId, string? sourcePlaylistId, bool expectedResult)
        {
            // Setup.
            var sourceListing = BuildSourceListing(channelIds: [ChannelX], playlistIds: [PlaylistP]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(sourceChannelId, sourcePlaylistId));

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        [Theory]
        [InlineData(ChannelY, PlaylistP, true)]
        [InlineData(ChannelY, PlaylistQ, false)]
        [InlineData(ChannelY, null, false)] //a playlist doesn't own the videos of its channels
        public void Owns_IsTrueForTheVideosPublishedFromAPlaylistSource(string? sourceChannelId, string? sourcePlaylistId, bool expectedResult)
        {
            // Setup.
            var sourceListing = BuildSourceListing(playlistIds: [PlaylistP]);

            // Action.
            var result = sourceListing.Owns(BuildPersonalData(sourceChannelId, sourcePlaylistId));

            // Assert.
            Assert.Equal(expectedResult, result);
        }

        // Helpers.
        private static VideoManifestPersonalData BuildPersonalData(
            string? sourceChannelId,
            string? sourcePlaylistId,
            string sourceVideoId = VideoId) =>
            new(
                CommonConsts.ImporterIdentifier,
                "0.4.0.0",
                "youtube",
                sourceVideoId,
                sourceChannelId,
                sourcePlaylistId);

        private YouTubeSourceListing BuildSourceListing(
            string[]? channelIds = null,
            string[]? playlistIds = null) =>
            new(videoProviderMock.Object, [], channelIds ?? [], playlistIds ?? []);
    }
}
