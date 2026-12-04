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
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class JsonResultReporterServiceTest : IDisposable
    {
        // Fields.
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void Constructor_ThrowsWithNullOptions()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => new JsonResultReporterService(null!));
        }

        [Fact]
        public async Task FlushResultOutputAsync_WritesAnEmptyArrayWithoutResults()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.json");
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);

            // Action.
            await resultReporterService.FlushResultOutputAsync();

            // Assert.
            using var output = JsonDocument.Parse(await File.ReadAllTextAsync(outputFilePath, TestContext.Current.CancellationToken));
            Assert.Equal(JsonValueKind.Array, output.RootElement.ValueKind);
            Assert.Equal(0, output.RootElement.GetArrayLength());
        }

        [Fact]
        public async Task FlushResultOutputAsync_WritesEveryReportedResult()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.json");
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);
            var succeededMetadata = await BuildJsonVideoMetadataAsync("succeeded-id", "Succeeded title");
            var failedMetadata = await BuildJsonVideoMetadataAsync("failed-id", "Failed title");
            var reference = TestData.BuildReference(1);

            // Action.
            await resultReporterService.ReportResultAsync(
                VideoImportResultSucceeded.FullUploaded(succeededMetadata, "index-id", reference));
            await resultReporterService.ReportResultAsync(
                new VideoImportResultFailed(failedMetadata, new InvalidOperationException("import failed")));
            await resultReporterService.FlushResultOutputAsync();

            // Assert.
            using var output = JsonDocument.Parse(await File.ReadAllTextAsync(outputFilePath, TestContext.Current.CancellationToken));
            var results = output.RootElement.EnumerateArray().ToArray();
            Assert.Equal(2, results.Length);

            var succeededResult = results[0];
            Assert.Equal($"https://etherna.io/embed/index-id", succeededResult.GetProperty("EmbeddedIndexLink").GetString());
            Assert.Equal($"https://etherna.io/embed/{reference}", succeededResult.GetProperty("EmbeddedPermalink").GetString());
            Assert.Equal("index-id", succeededResult.GetProperty("IndexId").GetString());
            Assert.Equal("https://etherna.io/watch/index-id", succeededResult.GetProperty("NormalIndexLink").GetString());
            Assert.Equal($"https://etherna.io/watch/{reference}", succeededResult.GetProperty("NormalPermalink").GetString());
            Assert.True(succeededResult.GetProperty("Succeeded").GetBoolean());
            Assert.Equal(reference.ToString(), succeededResult.GetProperty("SwarmReference").GetString());
            Assert.Equal("succeeded-id", succeededResult.GetProperty("SourceMetadata").GetProperty("SourceId").GetString());
            Assert.Equal("Succeeded title", succeededResult.GetProperty("SourceMetadata").GetProperty("Title").GetString());
            Assert.Equal("00:00:42", succeededResult.GetProperty("SourceMetadata").GetProperty("Duration").GetString());

            var failedResult = results[1];
            Assert.Equal(JsonValueKind.Null, failedResult.GetProperty("IndexId").ValueKind);
            Assert.Equal(JsonValueKind.Null, failedResult.GetProperty("NormalPermalink").ValueKind);
            Assert.False(failedResult.GetProperty("Succeeded").GetBoolean());
            Assert.Equal(JsonValueKind.Null, failedResult.GetProperty("SwarmReference").ValueKind);
            Assert.Equal("failed-id", failedResult.GetProperty("SourceMetadata").GetProperty("SourceId").GetString());
        }

        [Fact]
        public async Task FlushResultOutputAsync_WritesNothingWithoutAnOutputFile()
        {
            // Setup.
            var resultReporterService = BuildJsonResultReporterService(null);
            await resultReporterService.ReportResultAsync(new VideoImportResultFailed(
                await BuildJsonVideoMetadataAsync("failed-id", "Failed title")));

            // Action.
            await resultReporterService.FlushResultOutputAsync();

            // Assert.
            Assert.Empty(Directory.GetFiles(tempDirectory.DirPath, "*.json"));
        }

        [Fact]
        public async Task ReportResultAsync_DoesNotWriteTheOutputFileBeforeTheFlush()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.json");
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);

            // Action.
            await resultReporterService.ReportResultAsync(new VideoImportResultFailed(
                await BuildJsonVideoMetadataAsync("failed-id", "Failed title")));

            // Assert.
            Assert.False(File.Exists(outputFilePath));
        }

        // Helpers.
        private static JsonResultReporterService BuildJsonResultReporterService(string? outputFilePath) =>
            new(Microsoft.Extensions.Options.Options.Create(new JsonResultReporterOptions
            {
                OutputFilePath = outputFilePath
            }));

        private async Task<JsonVideoMetadata> BuildJsonVideoMetadataAsync(string sourceId, string title)
        {
            var ffMpegServiceMock = new Mock<IFFmpegService>();
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(It.IsAny<BasicUUri>(), It.IsAny<SwarmAddress?>()))
                .ReturnsAsync(TestData.BuildMp4VideoEncoding(
                    TestData.BuildUFileProvider(),
                    tempDirectory.GetPath(sourceId),
                    [(720, 1280)],
                    TimeSpan.FromSeconds(42)));

            var metadata = new JsonVideoMetadata(
                sourceId,
                title,
                "description",
                null,
                new BasicUUri(tempDirectory.GetPath($"{sourceId}.mp4"), UUriKind.LocalAbsolute),
                null,
                ffMpegServiceMock.Object,
                Mock.Of<IVideoProvider>());
            await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>());
            return metadata;
        }
    }
}
