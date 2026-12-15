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
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public sealed class YouTubeVideoMetadataBaseTest : IDisposable
    {
        // Consts.
        private const string VideoId = "dQw4w9WgXcQ";

        // Fields.
        private readonly FakeYouTube fakeYouTube = new();
        private readonly Mock<IIoService> ioServiceMock = new();

        // Dispose.
        public void Dispose() => fakeYouTube.Dispose();

        // Tests.
        [Fact]
        public void Constructor_KeepsUrlAndPlaylistName()
        {
            // Action.
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}", "My playlist");

            // Assert.
            Assert.Null(metadata.ChannelId);
            Assert.Null(metadata.ChannelName);
            Assert.False(metadata.IsDataFetched);
            Assert.Equal("My playlist", metadata.PlaylistName);
            Assert.Empty(metadata.SourceOldIds);
            Assert.Null(metadata.Thumbnail);
            Assert.Equal($"https://www.youtube.com/watch?v={VideoId}", metadata.YoutubeUrl);
        }

        [Fact]
        public void Constructor_KnowsTheCustomTextBeforeAnyFetch()
        {
            // Action.
            var metadata = BuildMetadata(
                $"https://www.youtube.com/watch?v={VideoId}",
                description: "Custom description",
                title: "Custom title");

            // Assert.
            Assert.Equal("Custom description", metadata.Description);
            Assert.False(metadata.IsDataFetched);
            Assert.True(metadata.IsTextFetched);
            Assert.Equal("Custom title", metadata.Title);
            Assert.Empty(fakeYouTube.RequestedUris);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_FailsWithoutRetryingWhenTheVideoIsUnavailable()
        {
            // Setup.
            fakeYouTube.AddUnavailableVideo(VideoId);
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}");

            // Action.
            var result = await metadata.TryFetchMetadataAsync(
                ioServiceMock.Object,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            Assert.False(metadata.IsDataFetched);
            Assert.Single(fakeYouTube.RequestedUris);
            ioServiceMock.Verify(
                io => io.WriteErrorLine($"Unavailable video: https://www.youtube.com/watch?v={VideoId}. Skipped"),
                Times.Once);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_FetchesTheDataOfTheVideo()
        {
            // Setup.
            fakeYouTube.AddVideo(VideoId, "My title", "My description", "My channel", 212, 4096, 2304);
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}");

            // Action.
            var result = await metadata.TryFetchMetadataAsync(
                ioServiceMock.Object,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.True(result);
            Assert.True(metadata.IsDataFetched);
            Assert.Equal(FakeYouTube.ChannelId, metadata.ChannelId);
            Assert.Equal("My channel", metadata.ChannelName);
            Assert.Equal("My description", metadata.Description);
            Assert.Equal(TimeSpan.FromSeconds(212), metadata.Duration);
            Assert.Equal("My title", metadata.Title);

            //the thumbnail with the highest resolution is chosen
            Assert.NotNull(metadata.Thumbnail);
            Assert.Equal((4096, 2304), (metadata.Thumbnail.Resolution.Width, metadata.Thumbnail.Resolution.Height));
            Assert.Equal($"https://i.ytimg.com/vi/{VideoId}/custom.jpg", metadata.Thumbnail.Url);

            ioServiceMock.Verify(io => io.WriteLine("Fetched YouTube metadata for My title"), Times.Once);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_StopsTheWaitForARetryWhenTheRunIsCanceled()
        {
            // Setup.
            //YouTube doesn't know the video: the fetch is tried again after minutes, while the run is canceled
            using var cancellation = new CancellationTokenSource();
            ioServiceMock
                .Setup(io => io.WriteLine(It.Is<string?>(s => s != null && s.StartsWith("Retry in", StringComparison.Ordinal))))
                .Callback(cancellation.Cancel);
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}");

            // Assert.
            //the wait ends at once
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => metadata
                .TryFetchMetadataAsync(ioServiceMock.Object, cancellation.Token)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("Custom title", "Custom description", "Custom title", "Custom description")]
        [InlineData("Custom title", null, "Custom title", "YouTube description")]
        [InlineData(null, "Custom description", "YouTube title", "Custom description")]
        public async Task TryFetchMetadataAsync_TakesFromYouTubeOnlyTheTextWithoutACustomOne(
            string? title,
            string? description,
            string expectedTitle,
            string expectedDescription)
        {
            // Setup.
            fakeYouTube.AddVideo(VideoId, "YouTube title", "YouTube description", "My channel", 212);
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}", description: description, title: title);

            // Action.
            var result = await metadata.TryFetchMetadataAsync(
                ioServiceMock.Object,
                TestContext.Current.CancellationToken);

            // Assert.
            Assert.True(result);
            Assert.True(metadata.IsDataFetched);
            Assert.Equal("My channel", metadata.ChannelName);
            Assert.Equal(expectedDescription, metadata.Description);
            Assert.Equal(TimeSpan.FromSeconds(212), metadata.Duration);
            Assert.NotNull(metadata.Thumbnail);
            Assert.Equal(expectedTitle, metadata.Title);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_ThrowsWithALiveStream()
        {
            // Setup.
            //a live stream has no duration
            fakeYouTube.AddVideo(VideoId, "My live", "My description", "My channel", null);
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}");

            // Assert.
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => metadata.TryFetchMetadataAsync(ioServiceMock.Object, TestContext.Current.CancellationToken));
            Assert.Equal("Live streams are not supported", exception.Message);
            Assert.False(metadata.IsDataFetched);
        }

        [Fact]
        public async Task TryFetchMetadataAsync_ThrowsWithANullIoService()
        {
            // Setup.
            var metadata = BuildMetadata($"https://www.youtube.com/watch?v={VideoId}");

            // Assert.
            await Assert.ThrowsAsync<ArgumentNullException>(() => metadata.TryFetchMetadataAsync(
                null!,
                TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
        [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf")]
        [InlineData("https://www.youtube.com/watch?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf&v=dQw4w9WgXcQ")]
        [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ&t=10s")]
        [InlineData("https://youtu.be/dQw4w9WgXcQ")]
        [InlineData("https://youtu.be/dQw4w9WgXcQ?t=10")]
        [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ")]
        [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ")]
        [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ?feature=share")]
        public void YoutubeId_IsExtractedFromTheUrl(string youtubeUrl)
        {
            // Setup.
            var metadata = BuildMetadata(youtubeUrl);

            // Assert.
            Assert.Equal(VideoId, metadata.YoutubeId);
            Assert.Equal(VideoId, metadata.SourceId);
            Assert.Equal([VideoId], metadata.AllSourceIds.ToArray());
        }

        [Theory]
        [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ/")]
        [InlineData("https://youtu.be/dQw4w9WgXcQ/")]
        [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ/")]
        [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ/")]
        [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ/")]
        public void YoutubeId_IsExtractedFromAUrlEndingWithASlash(string youtubeUrl)
        {
            // Setup.
            var metadata = BuildMetadata(youtubeUrl);

            // Assert.
            Assert.Equal(VideoId, metadata.YoutubeId);
        }

        // Helpers.
        private TestYouTubeVideoMetadata BuildMetadata(
            string youtubeUrl,
            string? playlistName = null,
            string? description = null,
            string? title = null) =>
            new(fakeYouTube.BuildDownloader(), youtubeUrl, playlistName, Mock.Of<IVideoProvider>(), description, title);
    }
}
