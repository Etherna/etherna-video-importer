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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Moq;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class JsonResultReporterServiceTest : IDisposable
    {
        // Fields.
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void Constructor_ThrowsWithNullArguments()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => new JsonResultReporterService(
                null!,
                Microsoft.Extensions.Options.Options.Create(new JsonResultReporterOptions())));
            Assert.Throws<ArgumentNullException>(() => new JsonResultReporterService(ioServiceMock.Object, null!));
        }

        [Fact]
        public async Task ReportResultAsync_WritesEachResultAsALineAsSoonAsItIsReported()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.jsonl");
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);
            var succeededMetadata = await BuildJsonVideoMetadataAsync("succeeded-id", "Succeeded title");
            var failedMetadata = await BuildJsonVideoMetadataAsync("failed-id", "Failed title");
            var reference = TestData.BuildReference(1);
            await resultReporterService.StartReportAsync();

            // Action.
            await resultReporterService.ReportResultAsync(
                VideoImportResultSucceeded.FullUploaded(succeededMetadata, "index-id", reference));
            var linesAfterTheFirstResult = await ReadLinesAsync(outputFilePath);
            await resultReporterService.ReportResultAsync(
                new VideoImportResultFailed(failedMetadata, new InvalidOperationException("import failed")));

            // Assert.
            //a run ending now leaves the results of what it did
            Assert.Single(linesAfterTheFirstResult);

            var lines = await ReadLinesAsync(outputFilePath);
            Assert.Equal(2, lines.Length);

            using var succeededResult = JsonDocument.Parse(lines[0]);
            var succeededRoot = succeededResult.RootElement;
            Assert.Equal("imported", succeededRoot.GetProperty("Outcome").GetString());
            Assert.Equal(JsonValueKind.Null, succeededRoot.GetProperty("Removal").ValueKind);
            Assert.Equal("https://etherna.io/embed/index-id", succeededRoot.GetProperty("EmbeddedIndexLink").GetString());
            Assert.Equal($"https://etherna.io/embed/{reference}", succeededRoot.GetProperty("EmbeddedPermalink").GetString());
            Assert.Equal("index-id", succeededRoot.GetProperty("IndexId").GetString());
            Assert.Equal("https://etherna.io/watch/index-id", succeededRoot.GetProperty("NormalIndexLink").GetString());
            Assert.Equal($"https://etherna.io/watch/{reference}", succeededRoot.GetProperty("NormalPermalink").GetString());
            Assert.Equal(reference.ToString(), succeededRoot.GetProperty("SwarmReference").GetString());
            Assert.Equal("succeeded-id", succeededRoot.GetProperty("SourceMetadata").GetProperty("SourceId").GetString());
            Assert.Equal("Succeeded title", succeededRoot.GetProperty("SourceMetadata").GetProperty("Title").GetString());
            Assert.Equal("00:00:42", succeededRoot.GetProperty("SourceMetadata").GetProperty("Duration").GetString());
            Assert.Equal(JsonValueKind.Null, succeededRoot.GetProperty("Error").ValueKind);

            using var failedResult = JsonDocument.Parse(lines[1]);
            var failedRoot = failedResult.RootElement;
            Assert.Equal("failed", failedRoot.GetProperty("Outcome").GetString());
            Assert.Equal("import failed", failedRoot.GetProperty("Error").GetString());
            Assert.Equal(JsonValueKind.Null, failedRoot.GetProperty("IndexId").ValueKind);
            Assert.Equal(JsonValueKind.Null, failedRoot.GetProperty("NormalPermalink").ValueKind);
            Assert.Equal(JsonValueKind.Null, failedRoot.GetProperty("SwarmReference").ValueKind);
            Assert.Equal("failed-id", failedRoot.GetProperty("SourceMetadata").GetProperty("SourceId").GetString());
        }

        [Fact]
        public async Task ReportResultAsync_WritesNothingWithoutAnOutputFile()
        {
            // Setup.
            //not even the line of a source without a line format is built
            var resultReporterService = BuildJsonResultReporterService(null);
            await resultReporterService.StartReportAsync();

            // Action.
            await resultReporterService.ReportResultAsync(new VideoImportResultFailed(
                new TestVideoMetadata(Mock.Of<IVideoProvider>(), "unknown-source")));
            await resultReporterService.ReportResultAsync(VideoRemovalResult.Removed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("index-id")));

            // Assert.
            Assert.Empty(Directory.GetFiles(tempDirectory.DirPath));
            ioServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ReportResultAsync_WritesTheRemovals()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.jsonl");
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);
            await resultReporterService.StartReportAsync();

            // Action.
            await resultReporterService.ReportResultAsync(VideoRemovalResult.Removed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("removed-id", lastValidManifestReference: TestData.BuildReference(1))));
            await resultReporterService.ReportResultAsync(VideoRemovalResult.Failed(
                VideoRemovalReason.Unrecognized,
                TestData.BuildIndexedVideo("failed-id"),
                new InvalidOperationException("index unavailable")));

            // Assert.
            var lines = await ReadLinesAsync(outputFilePath);
            Assert.Equal(2, lines.Length);
            Assert.StartsWith("""{"Outcome":"removed","Removal":"missing",""", lines[0], StringComparison.Ordinal);
            Assert.StartsWith("""{"Outcome":"failed","Removal":"unrecognized",""", lines[1], StringComparison.Ordinal);
            Assert.EndsWith(""","Error":"index unavailable"}""", lines[1], StringComparison.Ordinal);
        }

        [Fact]
        public async Task ReportResultAsync_WritesTheResultsOnTheStandardOutputWithADash()
        {
            // Setup.
            var resultReporterService = BuildJsonResultReporterService("-");
            var metadata = await BuildJsonVideoMetadataAsync("failed-id", "Failed title");
            await resultReporterService.StartReportAsync();

            // Action.
            await resultReporterService.ReportResultAsync(new VideoImportResultFailed(metadata));
            await resultReporterService.ReportResultAsync(VideoRemovalResult.Removed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("removed-id")));

            // Assert.
            //the results are data of the program, apart from its log, and no file is named after the dash
            var lines = ioServiceMock.Invocations
                .Where(i => i.Method.Name == nameof(IIoService.WriteDataLine))
                .Select(i => (string)i.Arguments[0]!)
                .ToArray();
            Assert.Equal(2, lines.Length);
            Assert.StartsWith("""{"Outcome":"failed","Removal":null,""", lines[0], StringComparison.Ordinal);
            Assert.StartsWith("""{"Outcome":"removed","Removal":"missing",""", lines[1], StringComparison.Ordinal);
            Assert.All(lines, l => Assert.DoesNotContain('\n', l));
            Assert.Equal(2, ioServiceMock.Invocations.Count);
            Assert.False(File.Exists("-"));
        }

        [Fact]
        public async Task StartReportAsync_CreatesAnEmptyFile()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.jsonl");
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);

            // Action.
            await resultReporterService.StartReportAsync();

            // Assert.
            //a run ending before its first result leaves no results, not the ones of another run
            Assert.True(File.Exists(outputFilePath));
            Assert.Equal("", await File.ReadAllTextAsync(outputFilePath, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task StartReportAsync_EmptiesTheFileOfAPreviousRun()
        {
            // Setup.
            var outputFilePath = tempDirectory.GetPath("results.jsonl");
            await File.WriteAllTextAsync(outputFilePath, "{\"Outcome\":\"imported\"}\n", TestContext.Current.CancellationToken);
            var resultReporterService = BuildJsonResultReporterService(outputFilePath);

            // Action.
            await resultReporterService.StartReportAsync();
            await resultReporterService.ReportResultAsync(new VideoImportResultFailed(
                await BuildJsonVideoMetadataAsync("failed-id", "Failed title")));

            // Assert.
            var line = Assert.Single(await ReadLinesAsync(outputFilePath));
            Assert.StartsWith("""{"Outcome":"failed",""", line, StringComparison.Ordinal);
        }

        [Fact]
        public async Task StartReportAsync_ThrowsWhenTheFileCanNotBeWritten()
        {
            // Setup.
            //the run fails at its start, not after its first import
            var resultReporterService = BuildJsonResultReporterService(
                tempDirectory.GetPath("missing-folder", "results.jsonl"));

            // Assert.
            await Assert.ThrowsAsync<DirectoryNotFoundException>(resultReporterService.StartReportAsync);
        }

        // Helpers.
        private JsonResultReporterService BuildJsonResultReporterService(string? outputFilePath) =>
            new(
                ioServiceMock.Object,
                Microsoft.Extensions.Options.Options.Create(new JsonResultReporterOptions
                {
                    OutputFilePath = outputFilePath
                }));

        private static async Task<string[]> ReadLinesAsync(string filePath)
        {
            //every line ends with its terminator
            var content = await File.ReadAllTextAsync(filePath);
            Assert.EndsWith("\n", content, StringComparison.Ordinal);
            return content[..^1].Split('\n');
        }

        private async Task<JsonVideoMetadata> BuildJsonVideoMetadataAsync(string sourceId, string title)
        {
            var ffMpegServiceMock = new Mock<IFFmpegService>();
            ffMpegServiceMock
                .Setup(f => f.DecodeVideoEncodingFromUUriAsync(
                    It.IsAny<BasicUUri>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<SwarmAddress?>()))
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
            await metadata.TryFetchMetadataAsync(Mock.Of<IIoService>(), TestContext.Current.CancellationToken);
            return metadata;
        }
    }
}
