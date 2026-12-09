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

using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public sealed class SourceVideoTest : IDisposable
    {
        // Fields.
        private readonly TestVideoMetadata metadata = new(
            Mock.Of<IVideoProvider>(),
            "source-id",
            "Title",
            "Description");
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task Constructor_KeepsTheGivenData()
        {
            // Setup.
            var thumbnail = await TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath("thumb.jpg"));
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("video"),
                [(720, 1280)]);

            // Action.
            var video = new SourceVideo(metadata, [], [thumbnail], videoEncoding);

            // Assert.
            Assert.Null(video.EthernaIndexId);
            Assert.Null(video.EthernaPermalinkReference);
            Assert.Null(video.FirstCreatedAt);
            Assert.Null(video.IndexedSourceVideoId);
            Assert.Same(metadata, video.Metadata);
            Assert.Empty(video.SubtitleFiles);
            Assert.Equal([thumbnail], video.ThumbnailFiles);
            Assert.Same(videoEncoding, video.VideoEncoding);
        }

        [Fact]
        public async Task Constructor_TakesTheTextsOfTheMetadata()
        {
            // Setup.
            var thumbnail = await TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath("thumb.jpg"));
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("video"),
                [(720, 1280)]);

            // Action.
            var video = new SourceVideo(metadata, [], [thumbnail], videoEncoding);

            // Assert.
            Assert.Equal("Description", video.Description);
            Assert.Equal("Title", video.Title);
        }

        [Fact]
        public async Task Constructor_ThrowsWhenTheTextsOfTheMetadataAreNotFetched()
        {
            // Setup.
            var notFetchedMetadata = new TestVideoMetadata(Mock.Of<IVideoProvider>(), "source-id");
            var thumbnail = await TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath("thumb.jpg"));
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("video"),
                [(720, 1280)]);

            // Assert.
            Assert.Throws<InvalidOperationException>(
                () => new SourceVideo(notFetchedMetadata, [], [thumbnail], videoEncoding));
        }
    }
}
