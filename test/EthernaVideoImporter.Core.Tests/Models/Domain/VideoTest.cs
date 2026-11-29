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
using Etherna.VideoImporter.Core.Services;
using Moq;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    public sealed class VideoTest : IDisposable
    {
        // Fields.
        private readonly TestVideoMetadata metadata = new(Mock.Of<IVideoProvider>(), "source-id");
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task AspectRatio_IsTheOneOfTheWidestVariant()
        {
            // Setup.
            var thumbnail = await TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath("thumb.jpg"));
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("video"),
                [(360, 640), (720, 1280), (480, 852)]);

            // Action.
            var video = new Video(metadata, [], [thumbnail], videoEncoding);

            // Assert.
            Assert.Equal(1280f / 720, video.AspectRatio);
        }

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
            var video = new Video(metadata, [], [thumbnail], videoEncoding);

            // Assert.
            Assert.Null(video.EthernaIndexId);
            Assert.Null(video.EthernaPermalinkReference);
            Assert.Same(metadata, video.Metadata);
            Assert.Empty(video.SubtitleFiles);
            Assert.Equal([thumbnail], video.ThumbnailFiles);
            Assert.Same(videoEncoding, video.VideoEncoding);
        }

        [Fact]
        public void Constructor_ThrowsWithoutThumbnails()
        {
            // Setup.
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("video"),
                [(720, 1280)]);

            // Assert.
            Assert.Throws<ArgumentException>(() => new Video(metadata, [], [], videoEncoding));
            Assert.Throws<ArgumentNullException>(() => new Video(metadata, [], null!, videoEncoding));
        }

        [Fact]
        public async Task Constructor_ThrowsWithoutVideoEncoding()
        {
            // Setup.
            var thumbnail = await TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath("thumb.jpg"));

            // Assert.
            Assert.Throws<ArgumentNullException>(() => new Video(metadata, [], [thumbnail], null!));
        }

        [Fact]
        public async Task ThumbnailBlurhash_IsTheOneOfTheFirstThumbnail()
        {
            // Setup.
            var firstThumbnail = await TestData.CreateThumbnailFileAsync(
                uFileProvider,
                tempDirectory.GetPath("first.jpg"),
                640,
                360);
            var secondThumbnail = await TestData.CreateThumbnailFileAsync(
                uFileProvider,
                tempDirectory.GetPath("second.jpg"),
                360,
                640);
            var videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("video"),
                [(720, 1280)]);

            // Action.
            var video = new Video(metadata, [], [firstThumbnail, secondThumbnail], videoEncoding);

            // Assert.
            Assert.Equal(firstThumbnail.Blurhash, video.ThumbnailBlurhash);
            Assert.NotEqual(secondThumbnail.Blurhash, video.ThumbnailBlurhash);
        }
    }
}
