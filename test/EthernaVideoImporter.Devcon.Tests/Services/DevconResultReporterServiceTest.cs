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

using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Core.Utilities;
using Etherna.VideoImporter.Devcon.Models.Domain;
using Etherna.VideoImporter.Devcon.Options;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Devcon.Services
{
    public sealed class DevconResultReporterServiceTest : IDisposable
    {
        // Consts.
        private const string FileRelativePath = "devcon-1/talk.json";
        private static readonly SwarmReference NewReference = TestData.BuildReference(2);
        private static readonly SwarmReference OldReference = TestData.BuildReference(1);

        // Fields.
        private readonly string filePath;
        private readonly DevconFileVideoMetadata sourceMetadata;
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public DevconResultReporterServiceTest()
        {
            filePath = tempDirectory.GetPath("devcon-1", "talk.json");
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            sourceMetadata = new DevconFileVideoMetadata(
                "Talk",
                "Description",
                filePath,
                FileRelativePath,
                Mock.Of<IYoutubeDownloader>(),
                "dQw4w9WgXcQ",
                null,
                Mock.Of<IVideoProvider>());
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void Constructor_ThrowsWithNullOptions()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => new DevconResultReporterService(null!));
        }

        [Fact]
        public async Task ReportResultAsync_WritesNothingForARemoval()
        {
            // Setup.
            //the file of a video missing from the archive is gone, a video not of the archive has none
            var content = WriteFile(
                $$"""{ "title": "Talk", "sources_youtubeId": "dQw4w9WgXcQ", "sources_swarmHash": "{{OldReference}}" }""");

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(VideoRemovalResult.Removed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("index-id", lastValidManifestReference: OldReference)));

            // Assert.
            Assert.Equal(content, await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(filePath)!));
        }

        [Fact]
        public async Task StartReportAsync_WritesNothing()
        {
            // Setup.
            var content = WriteFile("""{ "title": "Talk", "sources_youtubeId": "dQw4w9WgXcQ", "duration": 1234 }""");

            // Action.
            await BuildDevconResultReporterService().StartReportAsync();

            // Assert.
            Assert.Equal(content, await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task ReportResultAsync_AddsTheSwarmHashAfterTheOtherSources()
        {
            // Setup.
            WriteFile(
                """
                {
                  "title": "Talk",
                  "sources_youtubeId": "dQw4w9WgXcQ",
                  "sources_ipfsHash": "QmHash",
                  "duration": 1234
                }
                """);

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                VideoImportResultSucceeded.FullUploaded(sourceMetadata, "index-id", NewReference));

            // Assert.
            Assert.Equal(
                ["title", "sources_youtubeId", "sources_ipfsHash", "sources_swarmHash", "duration"],
                await ReadPropertyNamesAsync());
            Assert.Equal(NewReference.ToString(), await ReadPropertyAsync("sources_swarmHash"));
        }

        [Fact]
        public async Task ReportResultAsync_AddsTheSwarmHashWhenTheYoutubeIdIsTheLastProperty()
        {
            // Setup.
            WriteFile("""{ "title": "Talk", "duration": 1234, "sources_youtubeId": "dQw4w9WgXcQ" }""");

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                VideoImportResultSucceeded.FullUploaded(sourceMetadata, "index-id", NewReference));

            // Assert.
            Assert.Equal(NewReference.ToString(), await ReadPropertyAsync("sources_swarmHash"));
        }

        [Fact]
        public async Task ReportResultAsync_KeepsTheOtherPropertiesAsTheyAre()
        {
            // Setup.
            WriteFile(
                """
                {
                  "title": "Talk è \"quoted\"",
                  "speakers": ["Alice", "Bob"],
                  "sources_youtubeId": "dQw4w9WgXcQ",
                  "duration": 1234,
                  "slides": null,
                  "track": { "name": "Security", "id": 7 }
                }
                """);

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                VideoImportResultSucceeded.FullUploaded(sourceMetadata, "index-id", NewReference));

            // Assert.
            using var file = JsonDocument.Parse(await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken));
            var root = file.RootElement;
            Assert.Equal(1234, root.GetProperty("duration").GetInt32());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("slides").ValueKind);
            Assert.Equal("dQw4w9WgXcQ", root.GetProperty("sources_youtubeId").GetString());
            Assert.Equal(["Alice", "Bob"], root.GetProperty("speakers").EnumerateArray().Select(s => s.GetString()));
            Assert.Equal("Talk è \"quoted\"", root.GetProperty("title").GetString());
            Assert.Equal(7, root.GetProperty("track").GetProperty("id").GetInt32());
            Assert.Equal("Security", root.GetProperty("track").GetProperty("name").GetString());
        }

        [Fact]
        public async Task ReportResultAsync_ReplacesTheSwarmHashInItsPosition()
        {
            // Setup.
            WriteFile(
                $$"""
                  {
                    "title": "Talk",
                    "sources_swarmHash": "{{OldReference}}",
                    "sources_youtubeId": "dQw4w9WgXcQ",
                    "duration": 1234
                  }
                  """);

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                VideoImportResultSucceeded.ManifestUpdated(sourceMetadata, "index-id", NewReference));

            // Assert.
            Assert.Equal(
                ["title", "sources_swarmHash", "sources_youtubeId", "duration"],
                await ReadPropertyNamesAsync());
            Assert.Equal(NewReference.ToString(), await ReadPropertyAsync("sources_swarmHash"));
        }

        [Fact]
        public async Task ReportResultAsync_RestoresTheMissingSwarmHashOfASkippedVideo()
        {
            // Setup.
            //the video is on the index, but a previous run failed to write its reference
            WriteFile("""{ "title": "Talk", "sources_youtubeId": "dQw4w9WgXcQ", "duration": 1234 }""");

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                VideoImportResultSucceeded.Skipped(sourceMetadata, "index-id", OldReference));

            // Assert.
            Assert.Equal(OldReference.ToString(), await ReadPropertyAsync("sources_swarmHash"));
        }

        [Fact]
        public async Task ReportResultAsync_WritesNothingInDryRun()
        {
            // Setup.
            var content = WriteFile("""{ "title": "Talk", "sources_youtubeId": "dQw4w9WgXcQ", "duration": 1234 }""");

            // Action.
            await BuildDevconResultReporterService(isDryRun: true).ReportResultAsync(
                VideoImportResultSucceeded.FullUploaded(sourceMetadata, "index-id", NewReference));

            // Assert.
            Assert.Equal(content, await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task ReportResultAsync_WritesNothingWhenTheImportFailed()
        {
            // Setup.
            var content = WriteFile("""{ "title": "Talk", "sources_youtubeId": "dQw4w9WgXcQ", "duration": 1234 }""");

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                new VideoImportResultFailed(sourceMetadata, new InvalidOperationException("import failed")));

            // Assert.
            Assert.Equal(content, await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task ReportResultAsync_WritesNothingWhenTheVideoIsSkippedWithItsHash()
        {
            // Setup.
            var content = WriteFile(
                $$"""{ "title": "Talk", "sources_youtubeId": "dQw4w9WgXcQ", "sources_swarmHash": "{{OldReference}}" }""");

            // Action.
            await BuildDevconResultReporterService().ReportResultAsync(
                VideoImportResultSucceeded.Skipped(sourceMetadata, "index-id", OldReference));

            // Assert.
            Assert.Equal(content, await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken));
        }

        // Helpers.
        private DevconResultReporterService BuildDevconResultReporterService(bool isDryRun = false) =>
            new(Microsoft.Extensions.Options.Options.Create(new DevconResultReporterOptions
            {
                IsDryRun = isDryRun
            }));

        private async Task<string?> ReadPropertyAsync(string propertyName)
        {
            using var file = JsonDocument.Parse(await File.ReadAllTextAsync(filePath));
            return file.RootElement.TryGetProperty(propertyName, out var property) ? property.GetString() : null;
        }

        private async Task<string[]> ReadPropertyNamesAsync()
        {
            using var file = JsonDocument.Parse(await File.ReadAllTextAsync(filePath));
            return file.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        }

        private string WriteFile(string content)
        {
            File.WriteAllText(filePath, content);
            return content;
        }
    }
}
