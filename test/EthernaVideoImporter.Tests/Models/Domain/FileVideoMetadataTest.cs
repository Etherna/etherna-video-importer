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
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public sealed class FileVideoMetadataTest : IDisposable
    {
        // Fields.
        private readonly Mock<IFFmpegService> ffMpegServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly TempDirectory tempDirectory = new();
        private readonly BasicUUri videoUri;

        // Constructor and dispose.
        public FileVideoMetadataTest()
        {
            videoUri = new BasicUUri(tempDirectory.GetPath("video.mp4"), UUriKind.LocalAbsolute);
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void Constructor_KnowsTheTextOfTheListWithoutReadingTheVideo()
        {
            // Action.
            var metadata = BuildMetadata();

            // Assert.
            Assert.Equal(["my-id", "my-old-id"], metadata.AllSourceIds);
            Assert.Equal("My description", metadata.Description);
            Assert.False(metadata.IsDataFetched);
            Assert.True(metadata.IsTextFetched);
            Assert.Equal("My title", metadata.Title);
            Assert.Throws<InvalidOperationException>(() => metadata.VideoEncoding);
            Assert.Empty(ffMpegServiceMock.Invocations);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_ReadsTheVideo()
        {
            // Setup.
            VideoEncodingBase videoEncoding = TestData.BuildMp4VideoEncoding(
                TestData.BuildUFileProvider(),
                tempDirectory.GetPath("encoding"),
                [(720, 1280)],
                TimeSpan.FromSeconds(42));
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    videoUri,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(videoEncoding);
            var metadata = BuildMetadata();

            // Action.
            var result = await metadata.TryFetchMetadataAsync(
                ioServiceMock.Object,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.True(result);
            Assert.Equal(TimeSpan.FromSeconds(42), metadata.Duration);
            Assert.True(metadata.IsDataFetched);
            Assert.Same(videoEncoding, metadata.VideoEncoding);
            ioServiceMock.Verify(io => io.WriteLine("Loaded metadata for My title"), Times.Once);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_ThrowsWhenTheVideoCanNotBeRead()
        {
            // Setup.
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    videoUri,
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
                .ThrowsAsync(new IOException("the file is temporarily unreachable"));
            var metadata = BuildMetadata();

            // Assert.
            //the cause reaches the result of the import of this video
            var exception = await Assert.ThrowsAsync<IOException>(
                () => metadata.TryFetchMetadataAsync(ioServiceMock.Object, TestContext.Current.CancellationToken));
            Assert.Equal("the file is temporarily unreachable", exception.Message);
            Assert.False(metadata.IsDataFetched);
        }

        // Helpers.
        private FileVideoMetadata BuildMetadata() =>
            new(
                "my-id",
                "My title",
                "My description",
                ["my-old-id"],
                videoUri,
                null,
                ffMpegServiceMock.Object,
                TestData.BuildSwarmFileDownloader(),
                Mock.Of<IVideoProvider>());
    }
}
