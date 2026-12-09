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
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Models;
using SkiaSharp;
using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Utilities
{
    public sealed class ThumbnailFileBuilderTest : IDisposable
    {
        // Fields.
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task BuildNewAsync_ComputesTheSameBlurhashForTheSameImage()
        {
            // Setup.
            var firstFilePath = TestData.CreateImageFile(tempDirectory.GetPath("first.png"), 320, 180);
            var secondFilePath = TestData.CreateImageFile(tempDirectory.GetPath("second.png"), 320, 180);

            // Action.
            var firstThumbnail = await ThumbnailFileBuilder.BuildNewAsync(BuildUFile(firstFilePath));
            var secondThumbnail = await ThumbnailFileBuilder.BuildNewAsync(BuildUFile(secondFilePath));

            // Assert.
            Assert.False(string.IsNullOrWhiteSpace(firstThumbnail.Blurhash));
            Assert.Equal(firstThumbnail.Blurhash, secondThumbnail.Blurhash);
        }

        [Theory]
        [InlineData(SKEncodedImageFormat.Jpeg, ImageType.Jpeg)]
        [InlineData(SKEncodedImageFormat.Png, ImageType.Png)]
        [InlineData(SKEncodedImageFormat.Webp, ImageType.Webp)]
        public async Task BuildNewAsync_DetectsTheImageTypeFromTheContent(
            SKEncodedImageFormat format,
            ImageType expectedImageType)
        {
            // Setup.
            //the extension of the file is not the one of its format
            var filePath = TestData.CreateImageFile(tempDirectory.GetPath("thumbnail.bin"), 64, 36, format);

            // Action.
            var thumbnail = await ThumbnailFileBuilder.BuildNewAsync(BuildUFile(filePath));

            // Assert.
            Assert.Equal(expectedImageType, thumbnail.ImageType);
        }

        [Fact]
        public async Task BuildNewAsync_KeepsTheSwarmHashWhenGiven()
        {
            // Setup.
            var filePath = TestData.CreateImageFile(tempDirectory.GetPath("thumbnail.png"), 64, 36);
            var swarmHash = TestData.BuildReference(7).Hash;

            // Action.
            var thumbnail = await ThumbnailFileBuilder.BuildNewAsync(BuildUFile(filePath), swarmHash);

            // Assert.
            Assert.Equal(SwarmReference.FromSwarmHash(swarmHash), thumbnail.SwarmReference);
        }

        [Fact]
        public async Task BuildNewAsync_ReadsSizeNameAndResolutionOfTheImage()
        {
            // Setup.
            var filePath = TestData.CreateImageFile(tempDirectory.GetPath("thumbnail.png"), 320, 180);

            // Action.
            var thumbnail = await ThumbnailFileBuilder.BuildNewAsync(BuildUFile(filePath));

            // Assert.
            Assert.Equal(320f / 180, thumbnail.AspectRatio);
            Assert.Equal(new FileInfo(filePath).Length, thumbnail.ByteSize);
            Assert.Equal("thumbnail.png", thumbnail.FileName);
            Assert.Equal(180, thumbnail.Height);
            Assert.Null(thumbnail.SwarmReference);
            Assert.Equal(320, thumbnail.Width);
        }

        [Fact]
        public async Task BuildNewAsync_ThrowsWhenTheFileDoesNotExist()
        {
            // Setup.
            var uFile = BuildUFile(tempDirectory.GetPath("missing.png"));

            // Assert.
            await Assert.ThrowsAnyAsync<IOException>(() => ThumbnailFileBuilder.BuildNewAsync(uFile));
        }

        [Fact]
        public async Task BuildNewAsync_ThrowsWithANullFile()
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(() => ThumbnailFileBuilder.BuildNewAsync(null!));
        }

        // Helpers.
        private BasicUFile BuildUFile(string filePath) =>
            uFileProvider.BuildNewUFile(new BasicUUri(filePath, UUriKind.LocalAbsolute));
    }
}
