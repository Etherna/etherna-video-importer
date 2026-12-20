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

using Etherna.CliHelper.Commands;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Models.Domain;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class DirectoryVideoProviderTest : IDisposable
    {
        // Fields.
        private readonly string directoryPath;
        private readonly Mock<IFFmpegService> ffMpegServiceMock = new();
        private readonly Hasher hasher = new();
        private readonly TempDirectory tempDirectory = new();
        private readonly DirectoryVideoProvider videoProvider;

        // Constructor and dispose.
        public DirectoryVideoProviderTest()
        {
            directoryPath = tempDirectory.GetPath("videos");
            Directory.CreateDirectory(directoryPath);
            videoProvider = new DirectoryVideoProvider(
                Mock.Of<IEncodingService>(),
                ffMpegServiceMock.Object,
                hasher,
                TestData.BuildSwarmFileDownloader(),
                TestData.BuildSwarmHlsService());
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task GetVideosMetadataAsync_ListsTheVideoFilesOfTheDirectoryWithoutReadingThem()
        {
            // Setup.
            CreateFiles("second.talk.MKV", "first.mp4", "notes.txt", "cover.jpg", "playlist.m3u8", "segment0.ts", ".hidden.mp4");
            Directory.CreateDirectory(Path.Combine(directoryPath, "nested"));
            await File.WriteAllTextAsync(
                Path.Combine(directoryPath, "nested", "third.mp4"), "video", TestContext.Current.CancellationToken);
            if (OperatingSystem.IsWindows())
                File.SetAttributes(Path.Combine(directoryPath, ".hidden.mp4"), FileAttributes.Hidden);

            // Action.
            var result = await ListAsync(directoryPath);

            // Assert.
            //a file has no text of its own: its name is a default, that doesn't replace the title of a published video
            Assert.Equal(
                [Path.Combine(directoryPath, "first.mp4"), Path.Combine(directoryPath, "second.talk.MKV")],
                result.VideosMetadata.Select(m => m.SourceId));
            Assert.Equal(["first", "second.talk"], result.VideosMetadata.Select(m => m.Title));
            Assert.All(result.VideosMetadata, m =>
            {
                Assert.Equal("", m.Description);
                Assert.True(m.HasDefaultText);
                Assert.False(m.IsDataFetched);
            });
            Assert.Empty(ffMpegServiceMock.Invocations);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_OwnsThePublishedVideosOfItsFilesOnly()
        {
            // Setup.
            //a video published from the directory, also when its file was imported alone, whose file is deleted then
            CreateFiles("kept.mp4", "deleted.mp4");
            var otherDirectoryPath = Path.Combine(directoryPath, "nested");
            Directory.CreateDirectory(otherDirectoryPath);
            await File.WriteAllTextAsync(
                Path.Combine(otherDirectoryPath, "other.mp4"), "video", TestContext.Current.CancellationToken);

            var publishedFromDirectory = BuildPersonalData(
                (await ListAsync(directoryPath)).VideosMetadata.Single(m => m.Title == "deleted"));
            var publishedAlone = BuildPersonalData(await ListFileAsync(Path.Combine(directoryPath, "deleted.mp4")));
            var publishedFromOtherDirectory = BuildPersonalData(
                await ListFileAsync(Path.Combine(otherDirectoryPath, "other.mp4")));
            var publishedFromUrl = BuildPersonalData(await ListFileAsync("https://example.com/video.mp4"));
            File.Delete(Path.Combine(directoryPath, "deleted.mp4"));

            // Action.
            //the directory is the same however it is written
            var result = await ListAsync(Path.Combine(directoryPath, "nested", "..") + Path.DirectorySeparatorChar);

            // Assert.
            Assert.Equal(publishedFromDirectory, publishedAlone);
            Assert.True(result.Owns(publishedFromDirectory));
            Assert.DoesNotContain(result.VideosMetadata, m => m.IsSourceOf(publishedFromDirectory, hasher));
            Assert.False(result.Owns(publishedFromOtherDirectory));
            Assert.False(result.Owns(publishedFromUrl));
            Assert.False(result.Owns(new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier, "0.4.0.0", null, publishedAlone.SourceVideoId, publishedAlone.SourceChannelId, null)));
        }

        [Fact]
        public async Task GetVideosMetadataAsync_PublishesPersonalDataThatTheIndexTakes()
        {
            // Setup.
            CreateFiles("video.mp4");
            var metadata = Assert.Single((await ListAsync(directoryPath)).VideosMetadata);

            // Assert.
            //up to 200 chars, also with a long version
            var sourceIds = metadata.BuildPublishedSourceIds(hasher, null);
            Assert.Equal(hasher.ComputeHash(Path.Combine(directoryPath, "video.mp4")).ToHex(), sourceIds.VideoId);
            Assert.InRange(BuildPersonalData(metadata, "100.100.100.1000").Serialize().Length, 1, 200);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ThrowsWhenTheDirectoryDoesNotExist()
        {
            // Setup.
            var missingPath = tempDirectory.GetPath("missing");

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(() => ListAsync(missingPath));
            Assert.Equal($"There is no directory at '{missingPath}'.", exception.Message);
        }

        [Fact]
        public async Task GetVideosMetadataAsync_ThrowsWithoutVideoFiles()
        {
            // Setup.
            //a disk not mounted is an empty directory: --remove-missing would remove every video of it
            CreateFiles("notes.txt");

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(() => ListAsync(directoryPath));
            Assert.Equal($"There is no video file in '{directoryPath}'.", exception.Message);
        }

        // Helpers.
        private VideoManifestPersonalData BuildPersonalData(VideoMetadataBase metadata, string clientVersion = "0.4.0.0")
        {
            var sourceIds = metadata.BuildPublishedSourceIds(hasher, null);
            return new VideoManifestPersonalData(
                CommonConsts.ImporterIdentifier,
                clientVersion,
                metadata.PublishedSourceName,
                sourceIds.VideoId,
                sourceIds.ChannelId,
                sourceIds.PlaylistId);
        }

        private void CreateFiles(params string[] fileNames)
        {
            foreach (var fileName in fileNames)
                File.WriteAllText(Path.Combine(directoryPath, fileName), "video");
        }

        private Task<SourceListing> ListAsync(string path) =>
            videoProvider.GetVideosMetadataAsync(path, TestContext.Current.CancellationToken);

        private static async Task<VideoMetadataBase> ListFileAsync(string fileUri) =>
            Assert.Single((await new FileVideoProvider(
                    Mock.Of<IEncodingService>(),
                    Mock.Of<IFFmpegService>(),
                    Mock.Of<IIoService>(),
                    TestData.BuildSwarmFileDownloader(),
                    TestData.BuildSwarmHlsService())
                .GetVideosMetadataAsync(
                    new FileVideoSource(fileUri, "My title", "My description"),
                    TestContext.Current.CancellationToken)).VideosMetadata);
    }
}
