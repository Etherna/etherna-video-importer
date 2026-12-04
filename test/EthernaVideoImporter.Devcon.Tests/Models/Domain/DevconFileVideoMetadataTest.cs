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
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Services;
using Moq;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Devcon.Models.Domain
{
    public sealed class DevconFileVideoMetadataTest : IDisposable
    {
        // Consts.
        private const string VideoId = "dQw4w9WgXcQ";

        // Fields.
        private readonly FakeYouTube fakeYouTube = new();

        // Dispose.
        public void Dispose() => fakeYouTube.Dispose();

        // Tests.
        [Fact]
        public void Constructor_IdentifiesTheVideoByThePathOfItsFile()
        {
            // Action.
            var unixPathMetadata = BuildMetadata("devcon-1/track/talk.json");
            var windowsPathMetadata = BuildMetadata("devcon-1\\track\\talk.json");

            // Assert.
            //the same file has the same ids, whatever the system that listed it
            Assert.Equal("devcon-1/track/talk.json", unixPathMetadata.SourceId);
            Assert.Equal(["devcon-1\\track\\talk.json"], unixPathMetadata.SourceOldIds);
            Assert.Equal(unixPathMetadata.AllSourceIds, windowsPathMetadata.AllSourceIds);
            Assert.Equal("devcon-1\\track\\talk.json", windowsPathMetadata.DevconFileRelativePath);
        }

        [Fact]
        public void Constructor_KeepsTheDataOfTheDevconFile()
        {
            // Setup.
            var swarmHash = TestData.BuildReference(1).Hash;

            // Action.
            var metadata = new DevconFileVideoMetadata(
                "Devcon title",
                "Devcon description",
                "/archive/talk.json",
                "talk.json",
                fakeYouTube.BuildDownloader(),
                VideoId,
                swarmHash,
                Mock.Of<IVideoProvider>());

            // Assert.
            Assert.Equal("Devcon description", metadata.Description);
            Assert.Equal("/archive/talk.json", metadata.DevconFilePath);
            Assert.Equal(swarmHash, metadata.SwarmHash);
            Assert.Equal("Devcon title", metadata.Title);
            Assert.Equal(VideoId, metadata.YoutubeId);
            Assert.Equal($"https://youtu.be/{VideoId}", metadata.YoutubeUrl);
            Assert.Null(metadata.PlaylistName);
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        public void Constructor_ThrowsWithoutThePathOfTheFile(string devconFileRelativePath)
        {
            // Assert.
            Assert.Throws<ArgumentException>(() => BuildMetadata(devconFileRelativePath));
        }

        [Fact]
        public async Task TryFetchMetadataAsync_MarksTheDataAsFetched()
        {
            // Setup.
            fakeYouTube.AddVideo(VideoId, "YouTube title", "YouTube description", "Devcon channel", 1800);
            var metadata = BuildMetadata("talk.json");

            // Action.
            var result = await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>());

            // Assert.
            Assert.True(result);
            Assert.True(metadata.IsDataFetched);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_TakesFromYouTubeOnlyWhatTheDevconFileDoesNotGive()
        {
            // Setup.
            fakeYouTube.AddVideo(VideoId, "YouTube title", "YouTube description", "Devcon channel", 1800);
            var metadata = BuildMetadata("talk.json");

            // Action.
            var result = await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>());

            // Assert.
            Assert.True(result);
            Assert.Equal("Devcon channel", metadata.ChannelName);
            Assert.Equal("Devcon description", metadata.Description);
            Assert.Equal(TimeSpan.FromSeconds(1800), metadata.Duration);
            Assert.NotNull(metadata.Thumbnail);
            Assert.Equal("Devcon title", metadata.Title);
        }

        // Helpers.
        private DevconFileVideoMetadata BuildMetadata(string devconFileRelativePath) =>
            new(
                "Devcon title",
                "Devcon description",
                "/archive/" + devconFileRelativePath,
                devconFileRelativePath,
                fakeYouTube.BuildDownloader(),
                VideoId,
                null,
                Mock.Of<IVideoProvider>());
    }
}
