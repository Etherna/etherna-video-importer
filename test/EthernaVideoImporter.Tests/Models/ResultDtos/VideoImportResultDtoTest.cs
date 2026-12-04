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
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Models.Domain;
using Moq;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.ResultDtos
{
    public sealed class VideoImportResultDtoTest : IDisposable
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
            Assert.Throws<ArgumentNullException>(() => new VideoImportResultDto(null!));
        }

        [Fact]
        public void Constructor_ThrowsWithTheMetadataOfAnUnknownSource()
        {
            // Setup.
            var result = new VideoImportResultFailed(new TestVideoMetadata(Mock.Of<IVideoProvider>(), "my-id"));

            // Assert.
            Assert.Throws<InvalidOperationException>(() => new VideoImportResultDto(result));
        }

        [Fact]
        public async Task FailedResult_HasNoEthernaReference()
        {
            // Setup.
            var metadata = await BuildFetchedYouTubeVideoMetadataAsync();
            var result = new VideoImportResultFailed(metadata, new InvalidOperationException("import failed"));

            // Action.
            var resultDto = new VideoImportResultDto(result);

            // Assert.
            Assert.Equal(result.CompletedDateTime, resultDto.CompletedDateTimeUtc);
            Assert.Null(resultDto.EmbeddedIndexLink);
            Assert.Null(resultDto.EmbeddedPermalink);
            Assert.Null(resultDto.IndexId);
            Assert.Null(resultDto.NormalIndexLink);
            Assert.Null(resultDto.NormalPermalink);
            Assert.False(resultDto.Succeeded);
            Assert.Null(resultDto.SwarmReference);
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
            var resultDto = new VideoImportResultDto(result);

            // Assert.
            Assert.False(resultDto.Succeeded);
            Assert.Null(resultDto.SourceMetadata.Duration);
            Assert.Equal(VideoId, resultDto.SourceMetadata.SourceId);
            Assert.Null(resultDto.SourceMetadata.Title);
        }

        [Fact]
        public void JsonSourceMetadata_HasNoDurationWhenTheVideoWasNotRead()
        {
            // Setup.
            //a video already uploaded and not changed is skipped without reading its file
            var metadata = BuildJsonVideoMetadata(Mock.Of<IFFmpegService>());
            var result = VideoImportResultSucceeded.Skipped(metadata, "index-id", TestData.BuildReference(1));

            // Action.
            var resultDto = new VideoImportResultDto(result);

            // Assert.
            var sourceMetadataDto = Assert.IsType<JsonSourceMetadataDto>(resultDto.SourceMetadata);
            Assert.Null(sourceMetadataDto.Duration);
            Assert.Equal("my-id", sourceMetadataDto.SourceId);
            Assert.Equal("My title", sourceMetadataDto.Title);
            Assert.True(resultDto.Succeeded);
        }

        [Fact]
        public async Task JsonSourceMetadata_ReportsIdTitleAndDuration()
        {
            // Setup.
            var ffMpegServiceMock = new Mock<IFFmpegService>();
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(It.IsAny<BasicUUri>(), It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(TestData.BuildMp4VideoEncoding(
                    TestData.BuildUFileProvider(),
                    tempDirectory.GetPath("video"),
                    [(720, 1280)],
                    TimeSpan.FromSeconds(42)));
            var metadata = BuildJsonVideoMetadata(ffMpegServiceMock.Object);
            await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>());

            // Action.
            var resultDto = new VideoImportResultDto(new VideoImportResultFailed(metadata));

            // Assert.
            var sourceMetadataDto = Assert.IsType<JsonSourceMetadataDto>(resultDto.SourceMetadata);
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
            var resultDto = new VideoImportResultDto(result);

            // Assert.
            Assert.Equal(result.CompletedDateTime, resultDto.CompletedDateTimeUtc);
            Assert.Equal("https://etherna.io/embed/index-id", resultDto.EmbeddedIndexLink);
            Assert.Equal($"https://etherna.io/embed/{reference}", resultDto.EmbeddedPermalink);
            Assert.Equal("index-id", resultDto.IndexId);
            Assert.Equal("https://etherna.io/watch/index-id", resultDto.NormalIndexLink);
            Assert.Equal($"https://etherna.io/watch/{reference}", resultDto.NormalPermalink);
            Assert.True(resultDto.Succeeded);
            Assert.Equal(reference.ToString(), resultDto.SwarmReference);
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
            var resultDto = new VideoImportResultDto(new VideoImportResultFailed(metadata));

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
            var resultDto = new VideoImportResultDto(new VideoImportResultFailed(metadata));

            // Assert.
            var sourceMetadataDto = Assert.IsType<YouTubeSourceMetadataDto>(resultDto.SourceMetadata);
            Assert.Equal("My channel", sourceMetadataDto.ChannelName);
            Assert.Equal(TimeSpan.FromSeconds(212), sourceMetadataDto.Duration);
            Assert.Equal("My playlist", sourceMetadataDto.PlaylistName);
            Assert.Equal(VideoId, sourceMetadataDto.SourceId);
            Assert.Equal("My title", sourceMetadataDto.Title);
        }

        // Helpers.
        private JsonVideoMetadata BuildJsonVideoMetadata(IFFmpegService ffMpegService) =>
            new(
                "my-id",
                "My title",
                "My description",
                ["my-old-id"],
                new BasicUUri(tempDirectory.GetPath("video.mp4"), UUriKind.LocalAbsolute),
                null,
                ffMpegService,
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
            Assert.True(await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>()));
            return metadata;
        }
    }
}
