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
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Models.Domain.Directories;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using Video = Etherna.VideoImporter.Core.Models.Domain.Video;

namespace Etherna.VideoImporter.Services
{
    public sealed class JsonListVideoProviderTest : IDisposable
    {
        // Fields.
        private readonly List<string> decodedVideoUris = [];
        private readonly Mock<IEncodingService> encodingServiceMock = new();
        private readonly Mock<IFFmpegService> ffMpegServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly string listDirectoryPath;
        private readonly TempDirectory tempDirectory = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();
        private readonly WorkingDirectory workingDirectory;

        // Constructor and dispose.
        public JsonListVideoProviderTest()
        {
            listDirectoryPath = tempDirectory.GetPath("list");
            Directory.CreateDirectory(listDirectoryPath);
            workingDirectory = new WorkingDirectory(tempDirectory.GetPath("working"));
            workingDirectory.CreateDirectory();

            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(It.IsAny<BasicUUri>(), It.IsAny<SwarmAddress?>()))
                .Returns((BasicUUri uri, SwarmAddress? _) =>
                {
                    decodedVideoUris.Add(uri.OriginalUri);
                    return Task.FromResult<VideoEncodingBase>(BuildVideoEncoding(TimeSpan.FromSeconds(42)));
                });
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task BuildVideoFromMetadataAsync_EncodesTheVideoAndItsThumbnail()
        {
            // Setup.
            var projectDirectory = workingDirectory.NewProjectDirectory();
            var sourceEncoding = BuildVideoEncoding(TimeSpan.FromSeconds(42));
            var sourceThumbnail = await CreateThumbnailAsync("source-thumbnail.png");
            var jsonVideoProvider = BuildJsonListVideoProvider(WriteList());
            var metadata = new JsonVideoMetadata(
                "my-id",
                "My title",
                "My description",
                null,
                sourceEncoding,
                sourceThumbnail,
                jsonVideoProvider);

            var encodedVideo = BuildVideoEncoding(TimeSpan.FromSeconds(42));
            var encodedThumbnail = await CreateThumbnailAsync("encoded-thumbnail.png");
            encodingServiceMock
                .Setup(e => e.EncodeVideoAsync(sourceEncoding, projectDirectory.EncodedDirectory, VideoType.Hls))
                .ReturnsAsync(encodedVideo);
            encodingServiceMock
                .Setup(e => e.EncodeThumbnailsAsync(sourceThumbnail, projectDirectory.EncodedDirectory))
                .ReturnsAsync([encodedThumbnail]);

            // Action.
            var result = await jsonVideoProvider.BuildVideoFromMetadataAsync(metadata, projectDirectory);

            // Assert.
            Assert.Same(metadata, result.Metadata);
            Assert.Empty(result.SubtitleFiles);
            Assert.Equal([encodedThumbnail], result.ThumbnailFiles);
            Assert.Same(encodedVideo, result.VideoEncoding);
        }

        [Fact]
        public async Task BuildVideoFromMetadataAsync_ThrowsWithTheMetadataOfAnotherProvider()
        {
            // Setup.
            var jsonVideoProvider = BuildJsonListVideoProvider(WriteList());
            var metadata = new TestVideoMetadata(jsonVideoProvider, "my-id");

            // Assert.
            await Assert.ThrowsAsync<ArgumentException>(
                () => jsonVideoProvider.BuildVideoFromMetadataAsync(metadata, workingDirectory.NewProjectDirectory()));
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ExtractsTheThumbnailFromTheVideoWhenTheListGivesNone()
        {
            // Setup.
            var listPath = WriteList(new { Id = "my-id", Title = "My title", Description = "My description", VideoFilePath = "video.mp4" });
            ProjectDirectory? thumbnailProjectDirectory = null;
            ffMpegServiceMock
                .Setup(f => f.ExtractThumbnailAsync(It.IsAny<VideoVariantBase>(), It.IsAny<ProjectDirectory>()))
                .Returns((VideoVariantBase _, ProjectDirectory projectDirectory) =>
                {
                    thumbnailProjectDirectory = projectDirectory;
                    projectDirectory.CreateDirectory();
                    return Task.FromResult(TestData.CreateImageFile(
                        Path.Combine(projectDirectory.DirPath, "extracted.png"),
                        320,
                        180));
                });
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Action.
            var result = await jsonVideoProvider.GetVideosMetadataAsync(workingDirectory);

            // Assert.
            var metadata = Assert.IsType<JsonVideoMetadata>(Assert.Single(result));
            Assert.Equal("extracted.png", metadata.SourceThumbnail.FileName);
            Assert.Equal((320, 180), (metadata.SourceThumbnail.Width, metadata.SourceThumbnail.Height));
            Assert.Equal(workingDirectory.DirPath, Path.GetDirectoryName(thumbnailProjectDirectory?.DirPath));
        }

        [Fact]
        public async Task GetVideosMetadataAsync_KeepsInTheSourceTheVideosThatFailToLoad()
        {
            // Setup.
            var listPath = WriteList(
                new { Id = "failing-id", Title = "Failing", Description = "Description", VideoFilePath = "failing.mp4" },
                new { Id = "working-id", Title = "Working", Description = "Description", VideoFilePath = "working.mp4" });
            await CreateThumbnailAsync("unused.png");
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.Is<BasicUUri>(u => u.OriginalUri.EndsWith("failing.mp4", StringComparison.Ordinal)),
                    It.IsAny<SwarmAddress?>()))
                .ThrowsAsync(new IOException("the file is temporarily unreachable"));
            SetupExtractedThumbnail();
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Action.
            var result = await jsonVideoProvider.GetVideosMetadataAsync(workingDirectory);

            // Assert.
            //the video is still listed by the source: nobody has to take it as removed
            Assert.Equal(["failing-id", "working-id"], result.Select(m => m.SourceId));
        }

        [Fact]
        public async Task GetVideosMetadataAsync_LoadsTheOtherVideosWhenOneFails()
        {
            // Setup.
            var listPath = WriteList(
                new { Id = "failing-id", Title = "Failing", Description = "Description", VideoFilePath = "failing.mp4" },
                new { Id = "working-id", Title = "Working", Description = "Description", VideoFilePath = "working.mp4" });
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.Is<BasicUUri>(u => u.OriginalUri.EndsWith("failing.mp4", StringComparison.Ordinal)),
                    It.IsAny<SwarmAddress?>()))
                .ThrowsAsync(new IOException("the file is temporarily unreachable"));
            SetupExtractedThumbnail();
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Action.
            var result = await jsonVideoProvider.GetVideosMetadataAsync(workingDirectory);

            // Assert.
            Assert.Contains(result, m => m.SourceId == "working-id");
            ioServiceMock.Verify(io => io.WriteErrorLine("Error importing video Id:failing-id.", true), Times.Once);
            ioServiceMock.Verify(io => io.WriteLine("Loaded metadata for Working", true), Times.Once);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ReadsTheVideosOfTheList()
        {
            // Setup.
            var thumbnailPath = TestData.CreateImageFile(Path.Combine(listDirectoryPath, "first-thumbnail.png"), 640, 360);
            var absoluteVideoPath = tempDirectory.GetPath("elsewhere", "second.mp4");
            var listPath = WriteList(
                new
                {
                    Id = "first-id",
                    Title = "First title",
                    Description = "First description",
                    VideoFilePath = "videos/first.mp4",
                    ThumbnailFilePath = "first-thumbnail.png",
                    OldIds = new[] { "first-old-id-1", "first-old-id-2" }
                },
                new
                {
                    Id = "second-id",
                    Title = "Second title",
                    Description = "Second description",
                    VideoFilePath = absoluteVideoPath,
                    ThumbnailFilePath = thumbnailPath,
                    OldIds = Array.Empty<string>()
                });
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Action.
            var result = await jsonVideoProvider.GetVideosMetadataAsync(workingDirectory);

            // Assert.
            Assert.Equal(2, result.Length);

            var firstMetadata = Assert.IsType<JsonVideoMetadata>(result[0]);
            Assert.Equal(["first-id", "first-old-id-1", "first-old-id-2"], firstMetadata.AllSourceIds);
            Assert.Equal("First description", firstMetadata.Description);
            Assert.Equal(TimeSpan.FromSeconds(42), firstMetadata.Duration);
            Assert.True(firstMetadata.IsDataFetched);
            Assert.Equal("first-id", firstMetadata.SourceId);
            Assert.Equal("json", firstMetadata.SourceName);
            Assert.Equal((640, 360), (firstMetadata.SourceThumbnail.Width, firstMetadata.SourceThumbnail.Height));
            Assert.Equal("First title", firstMetadata.Title);

            var secondMetadata = Assert.IsType<JsonVideoMetadata>(result[1]);
            Assert.Equal(["second-id"], secondMetadata.AllSourceIds);
            Assert.Equal("Second title", secondMetadata.Title);

            //the relative paths of the list are resolved against its directory, the absolute ones are kept
            Assert.Equal(
                [Path.Combine(listDirectoryPath, "videos", "first.mp4"), absoluteVideoPath],
                decodedVideoUris.Select(Path.GetFullPath));
            ffMpegServiceMock.Verify(
                f => f.ExtractThumbnailAsync(It.IsAny<VideoVariantBase>(), It.IsAny<ProjectDirectory>()),
                Times.Never);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ReturnsNothingWithAnEmptyList()
        {
            // Setup.
            var jsonVideoProvider = BuildJsonListVideoProvider(WriteList());

            // Action.
            var result = await jsonVideoProvider.GetVideosMetadataAsync(workingDirectory);

            // Assert.
            Assert.Empty(result);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ThrowsWhenAnIdIsUsedTwice()
        {
            // Setup.
            var listPath = WriteList(
                new { Id = "same-id", Title = "First", Description = "Description", VideoFilePath = "first.mp4" },
                new { Id = "same-id", Title = "Second", Description = "Description", VideoFilePath = "second.mp4" });
            SetupExtractedThumbnail();
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => jsonVideoProvider.GetVideosMetadataAsync(workingDirectory));
            Assert.Equal("Duplicate video Id found: same-id", exception.Message);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ThrowsWhenAnOldIdIsAlreadyUsed()
        {
            // Setup.
            var listPath = WriteList(
                new { Id = "first-id", Title = "First", Description = "Description", VideoFilePath = "first.mp4", OldIds = Array.Empty<string>() },
                new { Id = "second-id", Title = "Second", Description = "Description", VideoFilePath = "second.mp4", OldIds = new[] { "first-id" } });
            SetupExtractedThumbnail();
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => jsonVideoProvider.GetVideosMetadataAsync(workingDirectory));
            Assert.Equal("Duplicate video Id found: second-id has an already used old id first-id", exception.Message);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ThrowsWhenTheListDoesNotExist()
        {
            // Setup.
            var jsonVideoProvider = BuildJsonListVideoProvider(Path.Combine(listDirectoryPath, "missing.json"));

            // Assert.
            await Assert.ThrowsAnyAsync<IOException>(() => jsonVideoProvider.GetVideosMetadataAsync(workingDirectory));
        }

        [Theory]
        [InlineData("not a json", typeof(JsonException))]
        [InlineData("{}", typeof(JsonException))]
        [InlineData("null", typeof(InvalidDataException))]
        public async Task GetVideosMetadataAsync_ThrowsWhenTheListIsNotAJsonArray(string content, Type expectedException)
        {
            // Setup.
            var listPath = Path.Combine(listDirectoryPath, "list.json");
            await File.WriteAllTextAsync(listPath, content);
            var jsonVideoProvider = BuildJsonListVideoProvider(listPath);

            // Assert.
            await Assert.ThrowsAsync(expectedException, () => jsonVideoProvider.GetVideosMetadataAsync(workingDirectory));
        }

        [Fact]
        public void SourceName_IsJson()
        {
            // Setup.
            var jsonVideoProvider = BuildJsonListVideoProvider(WriteList());

            // Assert.
            Assert.Equal("json", jsonVideoProvider.SourceName);
        }

        // Helpers.
        private JsonListVideoProvider BuildJsonListVideoProvider(string listPath) =>
            new(
                encodingServiceMock.Object,
                ffMpegServiceMock.Object,
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(new JsonListVideoProviderOptions
                {
                    JsonMetadataUri = new BasicUUri(listPath, UUriKind.Local | UUriKind.OnlineAbsolute)
                }),
                uFileProvider);

        private Mp4VideoEncoding BuildVideoEncoding(TimeSpan duration) =>
            TestData.BuildMp4VideoEncoding(
                uFileProvider,
                tempDirectory.GetPath("encodings", Guid.NewGuid().ToString()),
                [(720, 1280)],
                duration);

        private Task<ThumbnailFile> CreateThumbnailAsync(string fileName) =>
            TestData.CreateThumbnailFileAsync(uFileProvider, tempDirectory.GetPath(fileName), 320, 180);

        private void SetupExtractedThumbnail() =>
            ffMpegServiceMock
                .Setup(f => f.ExtractThumbnailAsync(It.IsAny<VideoVariantBase>(), It.IsAny<ProjectDirectory>()))
                .Returns((VideoVariantBase _, ProjectDirectory projectDirectory) =>
                {
                    projectDirectory.CreateDirectory();
                    return Task.FromResult(TestData.CreateImageFile(
                        Path.Combine(projectDirectory.DirPath, "extracted.png"),
                        320,
                        180));
                });

        private string WriteList(params object[] videos)
        {
            var listPath = Path.Combine(listDirectoryPath, "list.json");
            File.WriteAllText(listPath, JsonSerializer.Serialize(videos));
            return listPath;
        }
    }
}
