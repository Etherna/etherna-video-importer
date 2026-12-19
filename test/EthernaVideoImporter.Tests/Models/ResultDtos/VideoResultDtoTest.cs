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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.ResultDtos
{
    public sealed class VideoResultDtoTest : IDisposable
    {
        // Consts.
        private const string VideoId = "dQw4w9WgXcQ";

        // Fields.
        private readonly FakeYouTube fakeYouTube = new();
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose()
        {
            fakeYouTube.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Fact]
        public void Constructor_ThrowsWithANullResult()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => new VideoResultDto((VideoImportResultBase)null!));
            Assert.Throws<ArgumentNullException>(() => new VideoResultDto((VideoRemovalResult)null!));
        }

        [Fact]
        public void Constructor_ThrowsWithTheMetadataOfAnUnknownSource()
        {
            // Setup.
            var result = new VideoImportResultFailed(new TestVideoMetadata(Mock.Of<IVideoProvider>(), "my-id"));

            // Assert.
            Assert.Throws<InvalidOperationException>(() => new VideoResultDto(result));
        }

        [Fact]
        public async Task FailedResult_HasNoEthernaReference()
        {
            // Setup.
            var metadata = await BuildFetchedYouTubeVideoMetadataAsync();
            var result = new VideoImportResultFailed(metadata, new InvalidOperationException("import failed"));

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            Assert.Equal(result.CompletedDateTime, resultDto.CompletedDateTimeUtc);
            Assert.Null(resultDto.EmbeddedIndexLink);
            Assert.Null(resultDto.EmbeddedPermalink);
            Assert.Null(resultDto.IndexId);
            Assert.Null(resultDto.NormalIndexLink);
            Assert.Null(resultDto.NormalPermalink);
            Assert.Equal("failed", resultDto.Outcome);
            Assert.Null(resultDto.SwarmReference);
        }

        [Fact]
        public async Task FailedResult_HasTheMessageOfItsException()
        {
            // Setup.
            var metadata = await BuildFetchedYouTubeVideoMetadataAsync();

            // Action.
            var resultDto = new VideoResultDto(
                new VideoImportResultFailed(metadata, new InvalidOperationException("import failed")));

            // Assert.
            Assert.Equal("import failed", resultDto.Error);
            Assert.Null(resultDto.Removal);
        }

        [Fact]
        public void FailedResult_IsBuiltAlsoWhenTheMetadataWereNotFetched()
        {
            // Setup.
            //the import of a YouTube video fails first of all when its metadata can't be fetched
            var metadata = new YouTubeVideoMetadata(
                fakeYouTube.BuildDownloader(),
                $"https://www.youtube.com/watch?v={VideoId}",
                null,
                null,
                Mock.Of<IVideoProvider>());
            var result = new VideoImportResultFailed(metadata, new InvalidOperationException("Can't fetch source metadata"));

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            Assert.Equal("failed", resultDto.Outcome);
            Assert.Equal("Can't fetch source metadata", resultDto.Error);
            Assert.NotNull(resultDto.SourceMetadata);
            Assert.Null(resultDto.SourceMetadata.Duration);
            Assert.Equal(VideoId, resultDto.SourceMetadata.SourceId);
            Assert.Null(resultDto.SourceMetadata.Title);
        }

        [Fact]
        public void FileSourceMetadata_HasNoDurationWhenTheVideoWasNotRead()
        {
            // Setup.
            //a video already uploaded and not changed is skipped without reading its file
            var metadata = BuildFileVideoMetadata(Mock.Of<IFFmpegService>());
            var result = VideoImportResultSucceeded.Skipped(metadata, "index-id", TestData.BuildReference(1));

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            var sourceMetadataDto = Assert.IsType<FileSourceMetadataDto>(resultDto.SourceMetadata);
            Assert.Null(sourceMetadataDto.Duration);
            Assert.Equal("my-id", sourceMetadataDto.SourceId);
            Assert.Equal("My title", sourceMetadataDto.Title);
            Assert.Equal("skipped", resultDto.Outcome);
        }

        [Fact]
        public async Task FileSourceMetadata_ReportsIdTitleAndDuration()
        {
            // Setup.
            var ffMpegServiceMock = new Mock<IFFmpegService>();
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.IsAny<BasicUUri>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(TestData.BuildMp4VideoEncoding(
                    TestData.BuildUFileProvider(),
                    tempDirectory.GetPath("video"),
                    [(720, 1280)],
                    TimeSpan.FromSeconds(42)));
            var metadata = BuildFileVideoMetadata(ffMpegServiceMock.Object);
            await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>(), TestContext.Current.CancellationToken);

            // Action.
            var resultDto = new VideoResultDto(new VideoImportResultFailed(metadata));

            // Assert.
            var sourceMetadataDto = Assert.IsType<FileSourceMetadataDto>(resultDto.SourceMetadata);
            Assert.Equal(TimeSpan.FromSeconds(42), sourceMetadataDto.Duration);
            Assert.Equal("my-id", sourceMetadataDto.SourceId);
            Assert.Equal("My title", sourceMetadataDto.Title);
        }

        [Fact]
        public async Task SucceededResult_HasTheLinksOfIndexIdAndReference()
        {
            // Setup.
            var metadata = await BuildFetchedYouTubeVideoMetadataAsync();
            var reference = TestData.BuildReference(1);
            var result = VideoImportResultSucceeded.FullUploaded(metadata, "index-id", reference);

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            Assert.Equal(result.CompletedDateTime, resultDto.CompletedDateTimeUtc);
            Assert.Equal("https://etherna.io/embed/index-id", resultDto.EmbeddedIndexLink);
            Assert.Equal($"https://etherna.io/embed/{reference}", resultDto.EmbeddedPermalink);
            Assert.Equal("index-id", resultDto.IndexId);
            Assert.Equal("https://etherna.io/watch/index-id", resultDto.NormalIndexLink);
            Assert.Equal($"https://etherna.io/watch/{reference}", resultDto.NormalPermalink);
            Assert.Null(resultDto.Error);
            Assert.Null(resultDto.Removal);
            Assert.Equal(reference.ToString(), resultDto.SwarmReference);
        }

        [Theory]
        [InlineData("imported")]
        [InlineData("updated")]
        [InlineData("skipped")]
        public async Task SucceededResult_HasTheOutcomeOfTheUpload(string expectedOutcome)
        {
            // Setup.
            //a video uploaded again, forced or with a changed content, is imported in full
            var metadata = await BuildFetchedYouTubeVideoMetadataAsync();
            var reference = TestData.BuildReference(1);
            var result = expectedOutcome switch
            {
                "imported" => VideoImportResultSucceeded.FullUploaded(metadata, "index-id", reference),
                "updated" => VideoImportResultSucceeded.ManifestUpdated(metadata, "index-id", reference),
                _ => VideoImportResultSucceeded.Skipped(metadata, "index-id", reference)
            };

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            Assert.Equal(expectedOutcome, resultDto.Outcome);
        }

        [Theory]
        [InlineData(nameof(VideoRemovalReason.Missing), "missing")]
        [InlineData(nameof(VideoRemovalReason.Unrecognized), "unrecognized")]
        public void RemovalResult_HasItsOptionAndNoSource(string reasonName, string expectedRemoval)
        {
            // Setup.
            var reason = Enum.Parse<VideoRemovalReason>(reasonName);
            var reference = TestData.BuildReference(1);
            var result = VideoRemovalResult.Removed(
                reason,
                TestData.BuildIndexedVideo("index-id", lastValidManifestReference: reference));

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            Assert.Equal(result.CompletedDateTime, resultDto.CompletedDateTimeUtc);
            Assert.Null(resultDto.Error);
            Assert.Equal("index-id", resultDto.IndexId);
            Assert.Equal("https://etherna.io/watch/index-id", resultDto.NormalIndexLink);
            Assert.Equal("removed", resultDto.Outcome);
            Assert.Equal(expectedRemoval, resultDto.Removal);
            Assert.Null(resultDto.SourceMetadata);
            Assert.Equal(reference.ToString(), resultDto.SwarmReference); //its last valid manifest
        }

        [Fact]
        public void RemovalResult_IsFailedWithTheMessageOfTheIndex()
        {
            // Setup.
            //a video without a valid manifest has no reference
            var result = VideoRemovalResult.Failed(
                VideoRemovalReason.Unrecognized,
                TestData.BuildIndexedVideo("index-id"),
                new InvalidOperationException("index unavailable"));

            // Action.
            var resultDto = new VideoResultDto(result);

            // Assert.
            Assert.Equal("index unavailable", resultDto.Error);
            Assert.Equal("failed", resultDto.Outcome);
            Assert.Equal("unrecognized", resultDto.Removal);
            Assert.Null(resultDto.EmbeddedPermalink);
            Assert.Null(resultDto.SwarmReference);
        }

        [Fact]
        public void Serialize_WritesEveryKeyOnOneLineInTheOrderOfTheReadme()
        {
            // Setup.
            var resultDto = new VideoResultDto(VideoRemovalResult.Removed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("index-id")));

            // Action.
            //through the source generated context, as the program does
            var json = JsonSerializer.Serialize(resultDto, VideoResultJsonSerializerContext.Default.VideoResultDto);

            // Assert.
            //the null keys are written too, so every line has the same keys
            Assert.DoesNotContain('\n', json);
            using var document = JsonDocument.Parse(json);
            Assert.Equal(
                [
                    "Outcome", "Removal", "CompletedDateTimeUtc", "SourceMetadata", "IndexId", "SwarmReference",
                    "NormalIndexLink", "EmbeddedIndexLink", "NormalPermalink", "EmbeddedPermalink", "Error"
                ],
                document.RootElement.EnumerateObject().Select(p => p.Name));
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("SourceMetadata").ValueKind);
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("Error").ValueKind);
        }

        [Fact]
        public void YouTubeSourceMetadata_IsReportedAlsoForAYouTubeVideoOfAJsonList()
        {
            // Setup.
            var metadata = new JsonYouTubeVideoMetadata(
                "my-id",
                "List title",
                "List description",
                null,
                null,
                fakeYouTube.BuildDownloader(),
                $"https://www.youtube.com/watch?v={VideoId}",
                Mock.Of<IVideoProvider>());

            // Action.
            var resultDto = new VideoResultDto(new VideoImportResultFailed(metadata));

            // Assert.
            //the video is reported with the id of the list, and with the data that were fetched from YouTube
            var sourceMetadataDto = Assert.IsType<YouTubeSourceMetadataDto>(resultDto.SourceMetadata);
            Assert.Null(sourceMetadataDto.ChannelName);
            Assert.Null(sourceMetadataDto.Duration);
            Assert.Equal("my-id", sourceMetadataDto.SourceId);
            Assert.Equal("List title", sourceMetadataDto.Title);
        }

        [Fact]
        public async Task YouTubeSourceMetadata_ReportsAlsoChannelAndPlaylist()
        {
            // Setup.
            var metadata = await BuildFetchedYouTubeVideoMetadataAsync("My playlist");

            // Action.
            var resultDto = new VideoResultDto(new VideoImportResultFailed(metadata));

            // Assert.
            var sourceMetadataDto = Assert.IsType<YouTubeSourceMetadataDto>(resultDto.SourceMetadata);
            Assert.Equal("My channel", sourceMetadataDto.ChannelName);
            Assert.Equal(TimeSpan.FromSeconds(212), sourceMetadataDto.Duration);
            Assert.Equal("My playlist", sourceMetadataDto.PlaylistName);
            Assert.Equal(VideoId, sourceMetadataDto.SourceId);
            Assert.Equal("My title", sourceMetadataDto.Title);
        }

        // Helpers.
        private FileVideoMetadata BuildFileVideoMetadata(IFFmpegService ffMpegService) =>
            new(
                "my-id",
                "My title",
                "My description",
                ["my-old-id"],
                new BasicUUri(tempDirectory.GetPath("video.mp4"), UUriKind.LocalAbsolute),
                null,
                ffMpegService,
                TestData.BuildSwarmFileDownloader(),
                Mock.Of<IVideoProvider>());

        private async Task<YouTubeVideoMetadata> BuildFetchedYouTubeVideoMetadataAsync(string? playlistName = null)
        {
            fakeYouTube.AddVideo(VideoId, "My title", "My description", "My channel", 212);
            var metadata = new YouTubeVideoMetadata(
                fakeYouTube.BuildDownloader(),
                $"https://www.youtube.com/watch?v={VideoId}",
                null,
                playlistName,
                Mock.Of<IVideoProvider>());
            Assert.True(await metadata.TryFetchMetadataAsync(
                Mock.Of<IIoService>(),
                TestContext.Current.CancellationToken));
            return metadata;
        }
    }
}
