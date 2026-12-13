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
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public class YouTubeSourceVideoIdTest
    {
        // Consts.
        private const string ChannelId = "UCuAXFkgsw1L7xaCfnd5JJOw";
        private const string PlaylistId = "PLFgquLnL59alCl_2TQvOiD5Vgm1hCaGSI";
        private const string VideoId = "dQw4w9WgXcQ";

        // Tests.
        [Fact]
        public void ToString_FitsThePersonalDataOfTheIndexWithTheLongestIds()
        {
            // Setup.
            //the index refuses personal data longer than 200 chars: an album has the longest playlist ids
            var sourceVideoId = new YouTubeSourceVideoId(VideoId, ChannelId, "OLAK5uy_" + new string('x', 33));

            // Action.
            var personalData = new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                "0.10.10.100",
                "youtube",
                sourceVideoId.ToString(),
                null,
                null).Serialize();

            // Assert.
            Assert.InRange(personalData.Length, 0, 200);
        }

        [Theory]
        [InlineData(null, $"{{id:{VideoId},c:{ChannelId}}}")]
        [InlineData(PlaylistId, $"{{id:{VideoId},c:{ChannelId},p:{PlaylistId}}}")]
        public void ToString_GivesTheVideoTheChannelAndThePlaylist(string? playlistId, string expectedValue)
        {
            // Setup.
            var sourceVideoId = new YouTubeSourceVideoId(VideoId, ChannelId, playlistId);

            // Action.
            var result = sourceVideoId.ToString();

            // Assert.
            Assert.Equal(expectedValue, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0")] //the hash of the versions before
        [InlineData($"id:{VideoId},c:{ChannelId}")]
        [InlineData($"{{id:{VideoId}}}")]
        [InlineData($"{{c:{ChannelId}}}")]
        [InlineData($"{{id:,c:{ChannelId}}}")]
        [InlineData($"{{id:{VideoId},{ChannelId}}}")]
        public void TryParse_FailsWithoutTheVideoAndTheChannel(string? value)
        {
            // Action.
            var result = YouTubeSourceVideoId.TryParse(value, out var sourceVideoId);

            // Assert.
            Assert.False(result);
            Assert.Null(sourceVideoId);
        }

        [Fact]
        public void TryParse_IgnoresAFieldItDoesNotKnow()
        {
            // Action.
            var result = YouTubeSourceVideoId.TryParse(
                $"{{id:{VideoId},x:unknown,c:{ChannelId}}}",
                out var sourceVideoId);

            // Assert.
            Assert.True(result);
            Assert.Equal(new YouTubeSourceVideoId(VideoId, ChannelId, null), sourceVideoId);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(PlaylistId)]
        public void TryParse_ReadsWhatToStringWrites(string? playlistId)
        {
            // Setup.
            var sourceVideoId = new YouTubeSourceVideoId(VideoId, ChannelId, playlistId);

            // Action.
            var result = YouTubeSourceVideoId.TryParse(sourceVideoId.ToString(), out var parsedSourceVideoId);

            // Assert.
            Assert.True(result);
            Assert.Equal(sourceVideoId, parsedSourceVideoId);
        }

    }
}
