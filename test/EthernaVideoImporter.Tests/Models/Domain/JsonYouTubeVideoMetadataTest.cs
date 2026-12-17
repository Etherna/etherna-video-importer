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
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain
{
    public sealed class JsonYouTubeVideoMetadataTest : IDisposable
    {
        // Consts.
        private const string VideoId = "dQw4w9WgXcQ";

        // Fields.
        private readonly FakeYouTube fakeYouTube = new();

        // Dispose.
        public void Dispose() => fakeYouTube.Dispose();

        // Tests.
        [Fact]
        public async Task BuildPublishedSourceIds_IsTheHashOfTheIdOfTheList()
        {
            // Setup.
            //a YouTube video of a list is a video of the list, not of a YouTube collection
            fakeYouTube.AddVideo(VideoId, "My title", "My description", "My channel", 212);
            var hasher = new Hasher();
            var metadata = new JsonYouTubeVideoMetadata(
                "my-id",
                null,
                null,
                null,
                null,
                fakeYouTube.BuildDownloader(),
                $"https://www.youtube.com/watch?v={VideoId}",
                Mock.Of<IVideoProvider>());
            Assert.True(await metadata.TryFetchMetadataAsync(
                Mock.Of<IIoService>(),
                TestContext.Current.CancellationToken));

            // Action.
            var result = metadata.BuildPublishedSourceIds(
                hasher,
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    "0.4.0.0",
                    "youtube",
                    VideoId,
                    FakeYouTube.ChannelId,
                    "PLpublished"));

            // Assert.
            //with no channel and no playlist
            Assert.Equal(new PublishedSourceIds(hasher.ComputeHash("my-id").ToHex()), result);
        }

        [Fact]
        public void Constructor_IdentifiesTheVideoByTheIdsOfTheList()
        {
            // Setup.
            var thumbnailUri = new BasicUUri("/list/thumbnail.png", UUriKind.LocalAbsolute);

            // Action.
            var metadata = new JsonYouTubeVideoMetadata(
                "my-id",
                "List title",
                "List description",
                ["my-old-id"],
                thumbnailUri,
                fakeYouTube.BuildDownloader(),
                $"https://www.youtube.com/watch?v={VideoId}",
                Mock.Of<IVideoProvider>());

            // Assert.
            Assert.Equal(["my-id", "my-old-id"], metadata.AllSourceIds);
            Assert.Equal("List description", metadata.Description);
            Assert.Null(metadata.PlaylistName);
            Assert.Equal("my-id", metadata.SourceId);
            Assert.Same(thumbnailUri, metadata.ThumbnailUri);
            Assert.Equal("List title", metadata.Title);
            Assert.Equal(VideoId, metadata.YoutubeId);
        }
    }
}
