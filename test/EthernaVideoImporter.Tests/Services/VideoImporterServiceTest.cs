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

using Etherna.Authentication;
using Etherna.Authentication.Native;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Exceptions;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Import;
using Etherna.VideoImporter.Import.Steps;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class VideoImporterServiceTest : IDisposable
    {
        // Consts.
        private static readonly PostageBatchId ExistingBatchId = PostageBatchId.FromString(new string('e', 64));
        private const string ExistingIndexId = "existing-index-id";
        private static readonly DateTimeOffset ExistingManifestCreatedAt = new(2023, 6, 15, 10, 30, 0, TimeSpan.Zero);
        private static readonly SwarmReference ExistingManifestReference = TestData.BuildReference(1);
        private const string NewIndexId = "new-index-id";
        private const string SourceName = "test-source";
        private const string SourceUri = "source-uri";
        private static readonly SwarmReference UploadedManifestReference = TestData.BuildReference(2);
        private static readonly string UserEthAddress = TestData.OwnerAddress.ToString();

        // Classes.
        private sealed record UploadCall(
            SourceVideo Video,
            bool IsContentUploaded,
            bool FundPinning,
            bool FundDownload,
            string OwnerEthAddress,
            ProjectDirectory ProjectDirectory,
            PostageBatchId? BatchId,
            bool ProjectDirectoryExisted);

        // Fields.
        private readonly Mock<ICleanerVideoService> cleanerVideoServiceMock = new();
        private readonly Mock<IEthernaUserIndexClient> ethernaIndexClientMock = new();
        private readonly Mock<IEthernaSignInService> ethernaSignInServiceMock = new();
        private readonly Hasher hasher = new();
        private readonly ImportOutcome importOutcome = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly VideoImporterServiceOptions options = new();
        private readonly Mock<IReceiptService> receiptServiceMock = new();
        private readonly List<string> reportCalls = [];
        private readonly List<VideoRemovalResult> reportedRemovals = [];
        private readonly List<VideoImportResultBase> reportedResults = [];
        private readonly List<string> stepEvents = []; //the steps of the videos, as they start and end
        private readonly Mock<IResultReporterService> resultReporterServiceMock = new();
        private readonly TempDirectory tempDirectory = new();
        private readonly FakeTimeProvider timeProvider = new();
        private readonly IUFileProvider uFileProvider = TestData.BuildUFileProvider();
        private readonly List<UploadCall> uploadCalls = [];
        private readonly Mock<IVideoManifestService> videoManifestServiceMock = new();
        private readonly Mock<IVideoMappingService> videoMappingServiceMock = new();
        private readonly Mock<IVideoProvider<string>> videoProviderMock = new();
        private readonly Mock<IVideoUploaderService> videoUploaderServiceMock = new();
        private readonly string workingDirectoryPath;

        // Constructor and dispose.
        public VideoImporterServiceTest()
        {
            workingDirectoryPath = tempDirectory.GetPath("working");
            options.CustomWorkingDirectory = workingDirectoryPath;

            var authenticatedUserMock = new Mock<IEthernaOpenIdConnectClient>();
            authenticatedUserMock.Setup(u => u.GetEtherAddressAsync(It.IsAny<CancellationToken>())).ReturnsAsync(UserEthAddress);
            authenticatedUserMock.Setup(u => u.GetUsernameAsync(It.IsAny<CancellationToken>())).ReturnsAsync("tester");
            ethernaIndexClientMock.SetupGet(c => c.AuthenticatedUser).Returns(authenticatedUserMock.Object);
            ethernaIndexClientMock
                .Setup(c => c.GetIndexParametersAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new IndexParameters(1000, 50, 200, 20));
            SetupIndexedVideos();

            resultReporterServiceMock
                .Setup(r => r.ReportResultAsync(It.IsAny<VideoImportResultBase>()))
                .Returns((VideoImportResultBase result) =>
                {
                    reportCalls.Add(result.SourceMetadata.SourceId);
                    reportedResults.Add(result);
                    return Task.CompletedTask;
                });
            resultReporterServiceMock
                .Setup(r => r.ReportResultAsync(It.IsAny<VideoRemovalResult>()))
                .Returns((VideoRemovalResult result) =>
                {
                    reportCalls.Add(result.IndexId);
                    reportedRemovals.Add(result);
                    return Task.CompletedTask;
                });
            resultReporterServiceMock
                .Setup(r => r.StartReportAsync())
                .Returns(() =>
                {
                    reportCalls.Add("start");
                    return Task.CompletedTask;
                });

            videoProviderMock.SetupGet(p => p.SourceName).Returns(SourceName);
            videoProviderMock
                .Setup(p => p.HasSourceName(It.IsAny<string>()))
                .Returns((string sourceProviderName) => sourceProviderName == SourceName);
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (VideoMetadataBase metadata, ProjectDirectory _, CancellationToken _) =>
                    await BuildVideoAsync(metadata));

            videoUploaderServiceMock
                .Setup(u => u.UploadVideoAsync(
                    It.IsAny<SourceVideo>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<string>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<PostageBatchId?>()))
                .Returns((
                    SourceVideo video,
                    bool isContentUploaded,
                    bool fundPinning,
                    bool fundDownload,
                    string ownerEthAddress,
                    ProjectDirectory projectDirectory,
                    CancellationToken _,
                    PostageBatchId? batchId) =>
                {
                    //the uploader works in the project directory
                    projectDirectory.CreateDirectory();

                    uploadCalls.Add(new UploadCall(
                        video,
                        isContentUploaded,
                        fundPinning,
                        fundDownload,
                        ownerEthAddress,
                        projectDirectory,
                        batchId,
                        projectDirectory.Exists()));
                    video.EthernaIndexId ??= NewIndexId;
                    video.EthernaPermalinkReference = UploadedManifestReference;
                    return Task.CompletedTask;
                });
        }

        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public async Task RunAsync_CleansTheIndexOnlyWhenRequired()
        {
            // Setup.
            var sourceListing = SetupSourceVideos(BuildSourceMetadata("source-1"));
            var indexedVideos = SetupIndexedVideos(BuildIndexedVideo("another-source-id"));
            cleanerVideoServiceMock
                .Setup(c => c.DeleteVideosRemovedFromSourceAsync(sourceListing, indexedVideos, true, TestContext.Current.CancellationToken))
                .Returns(BuildRemovalResults(VideoRemovalReason.Missing, "missing-1", "missing-2"));
            cleanerVideoServiceMock
                .Setup(c => c.DeleteExogenousVideosAsync(indexedVideos, true, TestContext.Current.CancellationToken))
                .Returns(BuildRemovalResults(VideoRemovalReason.Unrecognized, "unrecognized-1"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(
                importer,
                removeUnrecognizedVideos: true,
                removeMissingVideosFromSource: true,
                unpinRemovedVideos: true);

            // Assert.
            cleanerVideoServiceMock.Verify(
                c => c.DeleteVideosRemovedFromSourceAsync(sourceListing, indexedVideos, true, TestContext.Current.CancellationToken),
                Times.Once);
            cleanerVideoServiceMock.Verify(c => c.DeleteExogenousVideosAsync(indexedVideos, true, TestContext.Current.CancellationToken), Times.Once);

            //each removal is reported when it completes, after the imports
            Assert.Equal(["start", "source-1", "missing-1", "missing-2", "unrecognized-1"], reportCalls);
            Assert.False(importOutcome.HasFailedResults);

            var summary = GetSummary();
            Assert.Contains("Total video deleted for missing in source: 2", summary);
            Assert.Contains("Total video deleted because not from this tool: 1", summary);
        }

        [Fact]
        public async Task RunAsync_CountsOnlyTheVideosRemovedFromTheIndex()
        {
            // Setup.
            var sourceListing = SetupSourceVideos(BuildSourceMetadata("source-1"));
            var indexedVideos = SetupIndexedVideos(BuildIndexedVideo("another-source-id"));
            var failedRemoval = VideoRemovalResult.Failed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("still-indexed"),
                new InvalidOperationException("index unavailable"));
            cleanerVideoServiceMock
                .Setup(c => c.DeleteVideosRemovedFromSourceAsync(sourceListing, indexedVideos, false, TestContext.Current.CancellationToken))
                .Returns(new[]
                {
                    failedRemoval,
                    VideoRemovalResult.Removed(VideoRemovalReason.Missing, TestData.BuildIndexedVideo("removed"))
                }.ToAsyncEnumerable());
            cleanerVideoServiceMock
                .Setup(c => c.DeleteExogenousVideosAsync(indexedVideos, false, TestContext.Current.CancellationToken))
                .Returns(new[]
                {
                    VideoRemovalResult.Failed(
                        VideoRemovalReason.Unrecognized,
                        TestData.BuildIndexedVideo("still-indexed-too"),
                        new InvalidOperationException("index unavailable"))
                }.ToAsyncEnumerable());
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, removeUnrecognizedVideos: true, removeMissingVideosFromSource: true);

            // Assert.
            //the failed removals are reported, and fail the results of the run
            Assert.Same(failedRemoval, reportedRemovals[0]);
            Assert.Equal(3, reportedRemovals.Count);
            Assert.True(importOutcome.HasFailedResults);

            var summary = GetSummary();
            Assert.Contains("Total video deleted for missing in source: 1", summary);
            Assert.Contains("Total video deleted because not from this tool: 0", summary);
        }

        [Fact]
        public async Task RunAsync_DeletesTheDirectoriesOfTheVideosNotTakenForTheirLifetime()
        {
            // Setup.
            SetupSourceVideos();
            var workingDirectory = new WorkingDirectory(workingDirectoryPath);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var expiredDirectory = CreateProjectDirectory(workingDirectory, "expired", now.AddDays(-8));
            var keptDirectory = CreateProjectDirectory(workingDirectory, "kept", now.AddDays(-6));
            var takenDirectory = workingDirectory.GetProjectDirectory("taken");
            var importer = BuildImporter();

            // Action.
            //another run took a directory before its lifetime, and has it now
            using (takenDirectory.Lock())
            {
                Directory.SetLastWriteTimeUtc(takenDirectory.DirPath, now.AddDays(-8));
                await RunAsync(importer);
            }

            // Assert.
            Assert.False(expiredDirectory.Exists());
            Assert.True(keptDirectory.Exists());
            Assert.True(takenDirectory.Exists());
        }

        [Fact]
        public async Task RunAsync_DoesNotCleanTheIndexByDefault()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            cleanerVideoServiceMock.VerifyNoOtherCalls();

            var summary = GetSummary();
            Assert.Contains("Total video deleted for missing in source: 0", summary);
            Assert.Contains("Total video deleted because not from this tool: 0", summary);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RunAsync_DoesNotImportAgainAVideoWhoseManifestMigrationIsCanceled(bool cancelsReadingTheManifest)
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1", "New title"));
            SetupIndexedVideos(BuildIndexedVideo("source-1"));
            await SetupMigrableManifestAsync();

            using var cancellationTokenSource = new CancellationTokenSource();
            if (cancelsReadingTheManifest)
                videoManifestServiceMock
                    .Setup(s => s.GetPublishedVideoManifestAsync(
                        ExistingManifestReference,
                        It.IsAny<IReadOnlyChunkStore>(),
                        It.IsAny<CancellationToken>()))
                    .Returns(async (SwarmReference _, IReadOnlyChunkStore _, CancellationToken cancellationToken) =>
                    {
                        await cancellationTokenSource.CancelAsync();
                        throw new OperationCanceledException(cancellationToken);
                    });
            else
                videoMappingServiceMock
                    .Setup(m => m.BuildVideoAsync(
                        It.IsAny<PublishedVideoManifest>(),
                        It.IsAny<IReadOnlyChunkStore>(),
                        It.IsAny<CancellationToken>()))
                    .Returns(async (PublishedVideoManifest _, IReadOnlyChunkStore _, CancellationToken cancellationToken) =>
                    {
                        await cancellationTokenSource.CancelAsync();
                        throw new OperationCanceledException(cancellationToken);
                    });
            var importer = BuildImporter();

            // Action.
            var exception = await Record.ExceptionAsync(
                () => RunAsync(importer, cancellationToken: cancellationTokenSource.Token));

            // Assert.
            //a manifest whose read is canceled is not one that can't be read, which the full import replaces
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            videoProviderMock.Verify(
                p => p.IsBetterQualityAvailableAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
            Assert.Empty(uploadCalls);
            Assert.Empty(reportedResults);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RunAsync_DoesNotImportAgainAVideoWhoseManifestMigrationEndsTheSession(bool failsReadingTheManifest)
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1", "New title");
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("source-1");
            SetupIndexedVideos(indexedVideo);
            await SetupMigrableManifestAsync();

            //the chunk store reports the end of the session as the cause of the chunks it didn't read
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            var readException = new SwarmChunksNotFoundException([], "chunks not found", sessionEndedException);
            if (failsReadingTheManifest)
                videoManifestServiceMock
                    .Setup(s => s.GetPublishedVideoManifestAsync(
                        ExistingManifestReference,
                        It.IsAny<IReadOnlyChunkStore>(),
                        It.IsAny<CancellationToken>()))
                    .ThrowsAsync(readException);
            else
                videoMappingServiceMock
                    .Setup(m => m.BuildVideoAsync(
                        It.IsAny<PublishedVideoManifest>(),
                        It.IsAny<IReadOnlyChunkStore>(),
                        It.IsAny<CancellationToken>()))
                    .ThrowsAsync(readException);
            var importer = BuildImporter();

            // Action.
            var exception = await Record.ExceptionAsync(() => RunAsync(importer));

            // Assert.
            //the import of the whole video couldn't succeed either
            Assert.Same(sessionEndedException, exception);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
            Assert.Empty(uploadCalls);
            Assert.IsType<VideoImportResultFailed>(Assert.Single(reportedResults));
        }

        [Fact]
        public async Task RunAsync_FailsAVideoWhoseDirectoryIsTakenByAnotherRun()
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            var projectDirectory = new WorkingDirectory(workingDirectoryPath).GetProjectDirectory(sourceMetadata, hasher);
            var importer = BuildImporter();

            // Action.
            using (projectDirectory.Lock())
            {
                await File.WriteAllTextAsync(
                    Path.Combine(projectDirectory.DirPath, "other-run-work"),
                    "content",
                    TestContext.Current.CancellationToken);
                await RunAsync(importer);
            }

            // Assert.
            //the directory and the work of the other run are left to it
            var result = Assert.IsType<VideoImportResultFailed>(Assert.Single(reportedResults));
            Assert.Equal(
                $"Unable to take the directory \"{projectDirectory.DirPath}\" of the video: another run may be importing it",
                result.Exception?.Message);
            Assert.Empty(uploadCalls);
            Assert.True(File.Exists(Path.Combine(projectDirectory.DirPath, "other-run-work")));
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string>(s => s.StartsWith("The work on the video is kept", StringComparison.Ordinal))),
                Times.Never);
        }

        // The upload of the first video ends the session while the second is encoded, the third waits for the
        // encoding, and the fourth for the download: they all stop, and fail with the end of the session, while the
        // fifth doesn't start.
        [Fact]
        public async Task RunAsync_FailsTheVideosInProgressAtTheEndOfTheSession()
        {
            // Setup.
            var sourceIds = new[] { "source-1", "source-2", "source-3", "source-4", "source-5" };
            SetupSourceVideos([.. sourceIds.Select(id => BuildSourceMetadata(id))]);
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            var firstUpload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SetupSteps((step, sourceId, cancellationToken) => (step, sourceId) switch
            {
                ("upload", "source-1") => firstUpload.Task,
                ("encode", "source-2") => Task.Delay(Timeout.Infinite, cancellationToken),
                _ => Task.CompletedTask
            });
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer, removeUnrecognizedVideos: true);
            await WaitUntilAsync(() => GetStepEvents().Contains("check source-4"));
            firstUpload.SetException(sessionEndedException);
            var exception = await Record.ExceptionAsync(() => WaitForRunAsync(run));

            // Assert.
            Assert.Same(sessionEndedException, exception);
            Assert.Equal(sourceIds[..4], reportedResults.Select(r => r.SourceMetadata.SourceId).Order());
            Assert.All(reportedResults, r => Assert.Same(sessionEndedException, Assert.IsType<VideoImportResultFailed>(r).Exception));
            Assert.DoesNotContain("check source-5", GetStepEvents());
            cleanerVideoServiceMock.VerifyNoOtherCalls();
            Assert.StartsWith("Import stopped.", GetSummary(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task RunAsync_FailsTheVideoWhenItsMetadataCanNotBeFetched()
        {
            // Setup.
            var sourceMetadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "source-1",
                fetchHandler: (_, _) => Task.FromResult(false));
            SetupSourceVideos(sourceMetadata);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            var result = Assert.IsType<VideoImportResultFailed>(Assert.Single(reportedResults));
            Assert.Equal("Can't fetch source metadata", result.Exception?.Message);
            Assert.Same(sourceMetadata, result.SourceMetadata);
            Assert.Equal(1, sourceMetadata.FetchCount);
            Assert.Empty(uploadCalls);
        }

        [Theory]
        [InlineData("A title longer than twenty chars", "description", "Error: Title too long, max length: 20")]
        [InlineData("title", "A description that is surely longer than the fifty chars allowed", "Error: Description too long, max length: 50")]
        public async Task RunAsync_FailsTheVideoWhenItsMetadataExceedTheIndexLimits(
            string title,
            string description,
            string expectedMessage)
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1", title, description));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            var result = Assert.IsType<VideoImportResultFailed>(Assert.Single(reportedResults));
            Assert.Equal(expectedMessage, result.Exception?.Message);
            Assert.Empty(uploadCalls);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Theory]
        [InlineData("A title longer than twenty chars", "description", "Error: Title too long, max length: 20")]
        [InlineData("title", "A description that is surely longer than the fifty chars allowed", "Error: Description too long, max length: 50")]
        public async Task RunAsync_FailsTheVideoWhenItsUpdatedMetadataExceedTheIndexLimits(
            string title,
            string description,
            string expectedMessage)
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1", title, description);
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("source-1");
            SetupIndexedVideos(indexedVideo);
            await SetupMigrableManifestAsync();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            var result = Assert.IsType<VideoImportResultFailed>(Assert.Single(reportedResults));
            Assert.Equal(expectedMessage, result.Exception?.Message);
            Assert.Empty(uploadCalls);
        }

        [Theory]
        [InlineData("0.3.11", "title", false)] //imported in full: published by an old version
        [InlineData("0.4.0.0", "title", true)] //imported in full: forced, while unchanged
        [InlineData("0.4.0.0", "New title", false)] //its manifest updated
        public async Task RunAsync_FetchesAllTheDataOfAnIndexedVideoThatIsNotSkipped(
            string clientVersion,
            string title,
            bool forceVideoUpload)
        {
            // Setup.
            //title and description are known, the duration has to be fetched
            var sourceMetadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "source-1",
                title,
                "description",
                fetchHandler: (metadata, _) =>
                {
                    metadata.SetFetchedData(title, "description", TimeSpan.FromSeconds(10));
                    return Task.FromResult(true);
                });
            SetupSourceVideos(sourceMetadata);
            SetupIndexedVideos(BuildIndexedVideo("source-1", clientVersion: clientVersion));
            await SetupMigrableManifestAsync();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, forceVideoUpload: forceVideoUpload);

            // Assert.
            Assert.Equal(1, sourceMetadata.FetchCount);
            Assert.True(Assert.Single(uploadCalls).Video.Metadata.IsDataFetched);
        }

        [Fact]
        public async Task RunAsync_FetchesTheMetadataNotFetchedYet()
        {
            // Setup.
            var sourceMetadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "source-1",
                fetchHandler: (metadata, _) =>
                {
                    metadata.SetFetchedData("title", "description", TimeSpan.FromSeconds(10));
                    return Task.FromResult(true);
                });
            var alreadyFetchedMetadata = BuildSourceMetadata("source-2");
            SetupSourceVideos(sourceMetadata, alreadyFetchedMetadata);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            Assert.Equal(1, sourceMetadata.FetchCount);
            Assert.Equal(0, alreadyFetchedMetadata.FetchCount);
            Assert.Equal(2, uploadCalls.Count);
            Assert.All(reportedResults, r => Assert.IsType<VideoImportResultSucceeded>(r));
        }

        [Fact]
        public async Task RunAsync_FetchesTheTextOfAnIndexedVideoBeforeComparingIt()
        {
            // Setup.
            var sourceMetadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "source-1",
                fetchHandler: (metadata, _) =>
                {
                    metadata.SetFetchedData("title", "description", TimeSpan.FromSeconds(10));
                    return Task.FromResult(true);
                });
            SetupSourceVideos(sourceMetadata);
            SetupIndexedVideos(BuildIndexedVideo("source-1"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the comparison reads the text, which is the one of the indexed video: the video is skipped
            Assert.Equal(1, sourceMetadata.FetchCount);
            Assert.Empty(uploadCalls);
            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.False(result.IsManifestUploaded);
        }

        [Fact]
        public async Task RunAsync_ReportsEveryResultAndPrintsTheSummary()
        {
            // Setup.
            SetupSourceVideos(
                BuildSourceMetadata("new-1"),
                BuildSourceMetadata("new-2"),
                BuildSourceMetadata("updated", "New title"),
                BuildSourceMetadata("skipped"),
                BuildSourceMetadata("failing", "A title longer than twenty chars"));
            SetupIndexedVideos(BuildIndexedVideo("updated"), BuildIndexedVideo("skipped"));
            await SetupMigrableManifestAsync();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the report starts before the first result, which is reported when its video completes
            Assert.Equal(["start", "new-1", "new-2", "updated", "skipped", "failing"], reportCalls);
            Assert.Equal(5, reportedResults.Count);
            resultReporterServiceMock.Verify(r => r.StartReportAsync(), Times.Once);

            var summary = GetSummary();
            Assert.Contains("Total video processed: 5", summary);
            Assert.Contains("Total video imported: 2", summary);
            Assert.Contains("Total video updated: 1", summary);
            Assert.Contains("Total video skipped (already present): 1", summary);
            Assert.Contains("Total video with errors: 1", summary);
        }

        [Fact]
        public async Task RunAsync_GoesOnWithTheNextVideoWhenAnImportFails()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("failing"), BuildSourceMetadata("working"));
            var exception = new InvalidOperationException("upload failed");
            videoUploaderServiceMock
                .Setup(u => u.UploadVideoAsync(
                    It.Is<SourceVideo>(v => v.Metadata.SourceId == "failing"),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<string>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<PostageBatchId?>()))
                .ThrowsAsync(exception);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            Assert.Equal(2, reportedResults.Count);
            var failedResult = Assert.IsType<VideoImportResultFailed>(reportedResults[0]);
            Assert.Same(exception, failedResult.Exception);
            Assert.Equal("failing", failedResult.SourceMetadata.SourceId);
            var succeededResult = Assert.IsType<VideoImportResultSucceeded>(reportedResults[1]);
            Assert.Equal("working", succeededResult.SourceMetadata.SourceId);
            ioServiceMock.Verify(io => io.WriteErrorLine("Exception importing video failing"), Times.Once);

            //the run completes, with a failed result
            Assert.True(importOutcome.HasFailedResults);
            Assert.False(importOutcome.IsReportIncomplete);
            Assert.False(importOutcome.IsStopped);
        }

        [Theory]
        [InlineData(null, new[] { "download", "encode", "complete encoding", "create chunks", "complete chunks", "upload" })]
        [InlineData("encoding", new[] { "create chunks", "complete chunks", "upload" })]
        [InlineData("chunks", new[] { "upload" })]
        public async Task RunAsync_GoesOnFromTheLastStepThatARunBeforeCompleted(
            string? completedStep,
            string[] expectedSteps)
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            string[] sourceState = ["the state of the source"];
            var keptVideo = await BuildVideoAsync(sourceMetadata);
            videoProviderMock.Setup(p => p.TryGetSourceState(sourceMetadata)).Returns(sourceState);
            if (completedStep == "encoding")
                receiptServiceMock
                    .Setup(r => r.TryGetEncodedVideoAsync(sourceMetadata, sourceState, It.IsAny<ProjectDirectory>()))
                    .ReturnsAsync(keptVideo);
            else if (completedStep == "chunks")
                receiptServiceMock
                    .Setup(r => r.TryGetVideoInChunksAsync(sourceMetadata, sourceState, It.IsAny<ProjectDirectory>()))
                    .ReturnsAsync(keptVideo);

            List<string> steps = [];
            videoProviderMock
                .Setup(p => p.DownloadVideoAsync(
                    sourceMetadata,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => steps.Add("download"))
                .Returns(Task.CompletedTask);
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    sourceMetadata,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => steps.Add("encode"))
                .ReturnsAsync(keptVideo);
            receiptServiceMock
                .Setup(r => r.CompleteEncodingAsync(keptVideo, sourceState, It.IsAny<ProjectDirectory>()))
                .Callback(() => steps.Add("complete encoding"))
                .Returns(Task.CompletedTask);
            videoUploaderServiceMock
                .Setup(u => u.CreateContentChunksAsync(
                    keptVideo,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => steps.Add("create chunks"))
                .Returns(Task.CompletedTask);
            receiptServiceMock
                .Setup(r => r.CompleteContentChunksAsync(keptVideo, sourceState, It.IsAny<ProjectDirectory>()))
                .Callback(() => steps.Add("complete chunks"))
                .Returns(Task.CompletedTask);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Equal(expectedSteps, steps.Append("upload"));
            Assert.Same(keptVideo, uploadCall.Video);
            Assert.False(uploadCall.IsContentUploaded);
            Assert.True(Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults)).IsContentUploaded);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAsync_DeletesTheWorkOfARunBeforeOnlyForABetterQuality(bool isBetterQualityAvailable)
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            var projectDirectory = new WorkingDirectory(workingDirectoryPath).GetProjectDirectory(sourceMetadata, hasher);
            projectDirectory.EncodedDirectory.CreateDirectory();
            videoProviderMock
                .Setup(p => p.IsBetterQualityAvailableAsync(
                    sourceMetadata,
                    It.Is<ProjectDirectory>(d => d.DirPath == projectDirectory.DirPath),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(isBetterQualityAvailable);
            bool? isWorkThere = null;
            receiptServiceMock
                .Setup(r => r.TryGetVideoInChunksAsync(
                    sourceMetadata,
                    It.IsAny<string[]?>(),
                    It.IsAny<ProjectDirectory>()))
                .Callback(() => isWorkThere = projectDirectory.EncodedDirectory.Exists())
                .ReturnsAsync((SourceVideo?)null);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //before the run looks for the steps that are completed
            Assert.Equal(!isBetterQualityAvailable, isWorkThere);
            Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
        }

        [Fact]
        public async Task RunAsync_GoesOnWhenAResultCanNotBeReported()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"), BuildSourceMetadata("source-2"));
            resultReporterServiceMock
                .Setup(r => r.ReportResultAsync(It.Is<VideoImportResultBase>(
                    result => result.SourceMetadata.SourceId == "source-1")))
                .ThrowsAsync(new IOException("disk full"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            Assert.Equal(2, uploadCalls.Count);
            Assert.Equal("source-2", Assert.Single(reportedResults).SourceMetadata.SourceId);
            ioServiceMock.Verify(io => io.WriteErrorLine("Unable to report etherna import result"), Times.Once);
            Assert.Contains("Total video processed: 2", GetSummary());

            //the results of the run are incomplete
            Assert.True(importOutcome.IsReportIncomplete);
            Assert.False(importOutcome.HasFailedResults);
        }

        [Fact]
        public async Task RunAsync_GoesOnWhenARemovalResultCanNotBeReported()
        {
            // Setup.
            var sourceListing = SetupSourceVideos(BuildSourceMetadata("source-1"));
            var indexedVideos = SetupIndexedVideos(BuildIndexedVideo("another-source-id"));
            cleanerVideoServiceMock
                .Setup(c => c.DeleteVideosRemovedFromSourceAsync(sourceListing, indexedVideos, false, TestContext.Current.CancellationToken))
                .Returns(BuildRemovalResults(VideoRemovalReason.Missing, "missing-1", "missing-2"));
            resultReporterServiceMock
                .Setup(r => r.ReportResultAsync(It.Is<VideoRemovalResult>(result => result.IndexId == "missing-1")))
                .ThrowsAsync(new IOException("disk full"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, removeMissingVideosFromSource: true);

            // Assert.
            Assert.Equal("missing-2", Assert.Single(reportedRemovals).IndexId);
            ioServiceMock.Verify(io => io.WriteErrorLine("Unable to report etherna removal result"), Times.Once);
            Assert.Contains("Total video deleted for missing in source: 2", GetSummary());
            Assert.True(importOutcome.IsReportIncomplete);
        }

        [Theory]
        [InlineData("0.3.11", "title", false)] //published by an old version
        [InlineData("0.4.0.0", "title", true)] //forced, while unchanged
        [InlineData("0.4.0.0", "New title", true)] //forced, while its manifest would be updated
        public async Task RunAsync_ImportsAgainAnIndexedVideoOnItsIndexId(
            string clientVersion,
            string title,
            bool forceVideoUpload)
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1", title);
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("source-1", clientVersion: clientVersion);
            SetupIndexedVideos(indexedVideo);
            SetupPublishedManifest();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, forceVideoUpload: forceVideoUpload);

            // Assert.
            //the new manifest starts from the source video id of the indexed one,
            //and keeps the creation date of the published manifest
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Null(uploadCall.BatchId);
            Assert.Equal(ExistingIndexId, uploadCall.Video.EthernaIndexId);
            Assert.Equal(ExistingManifestCreatedAt, uploadCall.Video.FirstCreatedAt);
            Assert.Same(indexedVideo.PersonalData, uploadCall.Video.IndexedPersonalData);

            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(ExistingIndexId, result.IndexId);
            Assert.True(result.IsContentUploaded);
            Assert.True(result.IsManifestUploaded);
            Assert.Equal(UploadedManifestReference, result.Reference);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(sourceMetadata, It.IsAny<ProjectDirectory>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Theory]
        [InlineData("0.1.0")]
        [InlineData("0.2.9")]
        [InlineData("0.3")]
        [InlineData("0.3.10")]
        [InlineData("0.3.11")]
        [InlineData("0.3.11.0")]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("not-a-version")]
        public async Task RunAsync_ImportsAgainInFullAnUnchangedVideoPublishedByAnOldOrUnknownVersion(string clientVersion)
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            SetupIndexedVideos(BuildIndexedVideo("source-1", clientVersion: clientVersion));
            SetupPublishedManifest();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Null(uploadCall.BatchId);
            Assert.Equal(ExistingIndexId, uploadCall.Video.EthernaIndexId);
            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.True(result.IsContentUploaded);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(sourceMetadata, It.IsAny<ProjectDirectory>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task RunAsync_KeepsTheNsfwMarkerOfThePublishedVideo(bool forceVideoUpload, bool isNsfw)
        {
            // Setup.
            //with the manifest alone updated, and with the video imported again
            SetupSourceVideos(BuildSourceMetadata("source-1", "New title"));
            SetupIndexedVideos(BuildIndexedVideo("source-1"));
            await SetupMigrableManifestAsync(isNsfw);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, forceVideoUpload: forceVideoUpload);

            // Assert.
            Assert.Equal(isNsfw, Assert.Single(uploadCalls).Video.IsNsfw);
            Assert.Equal(
                forceVideoUpload,
                Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults)).IsContentUploaded);
        }

        [Fact]
        public async Task RunAsync_ImportsANewVideo()
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, fundDownload: true, fundPinning: false);

            // Assert.
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Null(uploadCall.BatchId);
            Assert.True(uploadCall.FundDownload);
            Assert.False(uploadCall.FundPinning);
            Assert.Equal(UserEthAddress, uploadCall.OwnerEthAddress);
            Assert.Same(sourceMetadata, uploadCall.Video.Metadata);
            Assert.Null(uploadCall.Video.IndexedPersonalData);

            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(NewIndexId, result.IndexId);
            Assert.True(result.IsContentUploaded);
            Assert.True(result.IsManifestUploaded);
            Assert.Equal(UploadedManifestReference, result.Reference);
            Assert.Same(sourceMetadata, result.SourceMetadata);

            //the listing of the index stops with the run
            ethernaIndexClientMock.Verify(
                c => c.GetAllVideosByOwnerAsync(UserEthAddress, null, TestContext.Current.CancellationToken),
                Times.Once);

            //a run where everything succeeds records nothing
            Assert.Equal(ImportOutcome.SuccessExitCode, importOutcome.ExitCode);
        }

        [Fact]
        public async Task RunAsync_ImportsAsNewAVideoIndexedFromAnotherSource()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"));
            SetupIndexedVideos(BuildIndexedVideo("source-1", sourceProviderName: "another-source"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Equal(NewIndexId, uploadCall.Video.EthernaIndexId);
        }

        [Fact]
        public async Task RunAsync_ImportsEverythingAgainWhenTheManifestCanNotBeMigrated()
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1", "New title");
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("source-1");
            SetupIndexedVideos(indexedVideo);
            videoManifestServiceMock
                .Setup(s => s.GetPublishedVideoManifestAsync(
                    ExistingManifestReference,
                    It.IsAny<IReadOnlyChunkStore>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new KeyNotFoundException("chunk not found"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the creation date is lost with the manifest: the index is not its source
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Null(uploadCall.BatchId);
            Assert.Equal(ExistingIndexId, uploadCall.Video.EthernaIndexId);
            Assert.Null(uploadCall.Video.FirstCreatedAt);

            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.True(result.IsContentUploaded);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(sourceMetadata, It.IsAny<ProjectDirectory>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }

        // The first video is encoded: the second, downloaded, keeps the download until the encoding takes it, so the
        // third, checked, waits for the download keeping the check, and the fourth doesn't start.
        [Fact]
        public async Task RunAsync_KeepsAVideoInItsStepUntilTheNextStepTakesIt()
        {
            // Setup.
            SetupSourceVideos(
                BuildSourceMetadata("source-1"),
                BuildSourceMetadata("source-2"),
                BuildSourceMetadata("source-3"),
                BuildSourceMetadata("source-4"));
            var firstEncoding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SetupSteps((step, sourceId, _) =>
                (step, sourceId) == ("encode", "source-1") ? firstEncoding.Task : Task.CompletedTask);
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer);
            await WaitUntilAsync(() => GetStepEvents().Contains("check source-3"));
            //the third video would take the download meanwhile, and the fourth the check, if they were free
            await Task.Delay(300, TestContext.Current.CancellationToken);
            var stepsWhileEncoding = GetStepEvents();
            firstEncoding.SetResult();
            await WaitForRunAsync(run);

            // Assert.
            Assert.Contains("download source-2 end", stepsWhileEncoding);
            Assert.DoesNotContain("download source-3 start", stepsWhileEncoding);
            Assert.DoesNotContain("check source-4", stepsWhileEncoding);
            Assert.Equal(4, reportedResults.OfType<VideoImportResultSucceeded>().Count());
        }

        [Fact]
        public async Task RunAsync_KeepsTheWorkOnlyOfTheVideosNotImported()
        {
            // Setup.
            var importedMetadata = BuildSourceMetadata("imported");
            var failedMetadata = BuildSourceMetadata("failed");
            var refusedMetadata = BuildSourceMetadata("refused", "A title longer than twenty chars");
            SetupSourceVideos(importedMetadata, failedMetadata, refusedMetadata);
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    failedMetadata,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns((VideoMetadataBase _, ProjectDirectory projectDirectory, CancellationToken _) =>
                {
                    File.WriteAllText(Path.Combine(projectDirectory.DirPath, "partial-download"), "content");
                    return Task.FromException<SourceVideo>(new InvalidOperationException("download failed"));
                });
            var workingDirectory = new WorkingDirectory(workingDirectoryPath);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //every video is imported in its own directory
            var uploadCall = Assert.Single(uploadCalls);
            Assert.True(uploadCall.ProjectDirectoryExisted);
            Assert.Equal(
                workingDirectory.GetProjectDirectory(importedMetadata, hasher).DirPath,
                uploadCall.ProjectDirectory.DirPath);

            //the work on a video that is not imported is kept, when it did something
            var failedDirectory = workingDirectory.GetProjectDirectory(failedMetadata, hasher);
            Assert.Equal([failedDirectory.DirPath], workingDirectory.GetAllProjectDirectories().Select(d => d.DirPath));
            Assert.True(File.Exists(Path.Combine(failedDirectory.DirPath, "partial-download")));
            ioServiceMock.Verify(
                io => io.WriteLine($"The work on the video is kept for the next run, in \"{failedDirectory.DirPath}\""),
                Times.Once);
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string>(s => s.StartsWith("The work on the video is kept", StringComparison.Ordinal))),
                Times.Once);
        }

        [Fact]
        public async Task RunAsync_PrefixesTheLinesOfEachStepWithItsVideo()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"), BuildSourceMetadata("source-2"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the services write as they do, and the io service starts each line with the prefix of its step
            foreach (var step in new[] { "check", "download", "encode", "chunks", "upload" })
            foreach (var videoNumber in new[] { 1, 2 })
                ioServiceMock.Verify(io => io.BeginPrefix($"{step} #{videoNumber}"), Times.AtLeastOnce);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RunAsync_PinsAgainASkippedVideoOnlyWhenRequired(bool fundPinning)
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"));
            SetupIndexedVideos(BuildIndexedVideo("source-1"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, fundPinning: fundPinning);

            // Assert.
            //its pin can be missing, while the video stays as it is
            videoUploaderServiceMock.Verify(
                u => u.FundPinningAsync(ExistingManifestReference, It.IsAny<CancellationToken>()),
                fundPinning ? Times.Once : Times.Never);
            Assert.Empty(uploadCalls);
            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.False(result.IsManifestUploaded);
            Assert.Equal(ExistingManifestReference, result.Reference);
        }

        [Fact]
        public async Task RunAsync_PropagatesASignInFailure()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"));
            ethernaSignInServiceMock
                .Setup(s => s.SignInAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Invalid credentials"));
            var importer = BuildImporter();

            // Assert.
            await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(importer));
            ioServiceMock.Verify(io => io.WriteErrorLine("Error during authentication"), Times.Once);
            Assert.Empty(uploadCalls);
        }

        [Fact]
        public async Task RunAsync_RecognizesAnIndexedVideoByAnOldSourceId()
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1", sourceOldIds: ["old-source-1"]);
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("old-source-1");
            SetupIndexedVideos(indexedVideo);
            await SetupMigrableManifestAsync();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the video is not published again: its manifest is updated, since a new one gives the source video id
            //of its current id
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Equal(ExistingBatchId, uploadCall.BatchId);
            Assert.Equal(ExistingIndexId, uploadCall.Video.EthernaIndexId);
            Assert.Same(indexedVideo.PersonalData, uploadCall.Video.IndexedPersonalData);
            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(ExistingIndexId, result.IndexId);
            Assert.False(result.IsContentUploaded);
        }

        [Fact]
        public async Task RunAsync_RecognizesTheIndexedVideoOfWhichTheMetadataIsTheSource()
        {
            // Setup.
            //a source can recognize its videos by something else than the hash of their ids
            var sourceMetadata = new TestVideoMetadata(
                videoProviderMock.Object,
                "source-1",
                "title",
                "description",
                TimeSpan.FromSeconds(10),
                buildPublishedSourceIdsHandler: _ => new PublishedSourceIds("clear:source-1"),
                isSourceOfHandler: personalData => personalData.SourceVideoId == "clear:source-1");
            SetupSourceVideos(sourceMetadata);
            SetupIndexedVideos(BuildIndexedVideo("source-1"), BuildIndexedVideo("source-1", sourceVideoId: "clear:source-1"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //compared with the other indexed video, the source video id would differ, and its manifest be updated
            Assert.Empty(uploadCalls);
            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(ExistingIndexId, result.IndexId);
            Assert.False(result.IsManifestUploaded);
        }

        [Fact]
        public async Task RunAsync_FailsBeforeTheSignInWhenTheReportCanNotStart()
        {
            // Setup.
            //like a file of the results in a folder that doesn't exist
            SetupSourceVideos(BuildSourceMetadata("source-1"));
            var exception = new DirectoryNotFoundException("missing folder");
            resultReporterServiceMock.Setup(r => r.StartReportAsync()).ThrowsAsync(exception);
            var importer = BuildImporter();

            // Action.
            var runException = await Record.ExceptionAsync(() => RunAsync(importer));

            // Assert.
            Assert.Same(exception, runException);
            ethernaSignInServiceMock.VerifyNoOtherCalls();
            Assert.Empty(uploadCalls);
        }

        [Fact]
        public async Task RunAsync_RemovesNothingFromTheIndexWhenCanceled()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            SetupIndexedVideos(BuildIndexedVideo("another-source-id"));
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    sourceMetadata,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (VideoMetadataBase metadata, ProjectDirectory _, CancellationToken _) =>
                {
                    await cancellationTokenSource.CancelAsync();
                    return await BuildVideoAsync(metadata);
                });
            var importer = BuildImporter();

            // Action.
            //canceled during the last video
            var exception = await Record.ExceptionAsync(() => RunAsync(
                importer,
                removeUnrecognizedVideos: true,
                removeMissingVideosFromSource: true,
                cancellationToken: cancellationTokenSource.Token));

            // Assert.
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            cleanerVideoServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_RenewsTheLifetimeOfTheDirectoryOfAVideoItTakes()
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1");
            SetupSourceVideos(sourceMetadata);
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    sourceMetadata,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("download failed"));
            var projectDirectory = new WorkingDirectory(workingDirectoryPath).GetProjectDirectory(sourceMetadata, hasher);

            //the work of a run stopped 6 days ago, with its lock: a run taking the directory again writes nothing in it
            projectDirectory.CreateDirectory();
            await File.WriteAllTextAsync(
                Path.Combine(projectDirectory.DirPath, "previous-work"),
                "content",
                TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(
                Path.Combine(projectDirectory.DirPath, ProjectDirectory.LockFileName),
                "",
                TestContext.Current.CancellationToken);
            Directory.SetLastWriteTimeUtc(projectDirectory.DirPath, timeProvider.GetUtcNow().UtcDateTime.AddDays(-6));

            // Action.
            //the second run comes after the lifetime of the work, but not of the take of the first run
            await RunAsync(BuildImporter());
            timeProvider.Advance(TimeSpan.FromDays(2));
            await RunAsync(BuildImporter());

            // Assert.
            Assert.True(File.Exists(Path.Combine(projectDirectory.DirPath, "previous-work")));
        }

        [Fact]
        public async Task RunAsync_ReportsTheResultsOneAtATime()
        {
            // Setup.
            //both videos are skipped: the second one ends at the check while the result of the first is reported
            SetupSourceVideos(BuildSourceMetadata("source-1"), BuildSourceMetadata("source-2"));
            SetupIndexedVideos(BuildIndexedVideo("source-1"), BuildIndexedVideo("source-2"));
            var firstReport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            resultReporterServiceMock
                .Setup(r => r.ReportResultAsync(It.IsAny<VideoImportResultBase>()))
                .Returns(async (VideoImportResultBase result) =>
                {
                    var sourceId = result.SourceMetadata.SourceId;
                    RecordStepEvent($"report {sourceId} start");
                    if (sourceId == "source-1")
                        await firstReport.Task;
                    RecordStepEvent($"report {sourceId} end");
                });
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer);
            await WaitUntilAsync(() => GetStepEvents().Contains("report source-1 start"));
            //the second video would report its result meanwhile, if the reports weren't one at a time
            await Task.Delay(300, TestContext.Current.CancellationToken);
            var eventsWhileReporting = GetStepEvents();
            firstReport.SetResult();
            await WaitForRunAsync(run);

            // Assert.
            Assert.DoesNotContain("report source-2 start", eventsWhileReporting);
            Assert.Equal(
                ["report source-1 start", "report source-1 end", "report source-2 start", "report source-2 end"],
                GetStepEvents());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("my-api-key")]
        public async Task RunAsync_SignsInWithTheFlowOfTheOptions(string? apiKey)
        {
            // Setup.
            SetupSourceVideos();
            var importer = BuildImporter(apiKey);

            // Action.
            await RunAsync(importer);

            // Assert.
            ethernaSignInServiceMock.Verify(s => s.SignInAsync(It.IsAny<CancellationToken>()), apiKey is null ? Times.Once : Times.Never);
            ethernaSignInServiceMock.Verify(
                s => s.SignInAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                apiKey is null ? Times.Never : Times.Once);
            if (apiKey is not null)
                ethernaSignInServiceMock.Verify(s => s.SignInAsync(apiKey, It.IsAny<CancellationToken>()), Times.Once);
            ioServiceMock.Verify(io => io.WriteLine("User tester authenticated"), Times.Once);
        }

        [Theory]
        [InlineData("0.4")]
        [InlineData("0.4.0")]
        [InlineData("0.4.0.0")]
        [InlineData("1.0")]
        public async Task RunAsync_SkipsAnIndexedVideoWithUnchangedMetadata(string clientVersion)
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"));
            SetupIndexedVideos(BuildIndexedVideo("source-1", clientVersion: clientVersion));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the published manifest stays, and is not read
            Assert.Empty(uploadCalls);
            videoManifestServiceMock.VerifyNoOtherCalls();
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);

            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(ExistingIndexId, result.IndexId);
            Assert.False(result.IsContentUploaded);
            Assert.False(result.IsManifestUploaded);
            Assert.Equal(ExistingManifestReference, result.Reference);
        }

        [Fact]
        public async Task RunAsync_SkipsAnIndexedVideoWithoutFetchingTheDataItDoesNotNeed()
        {
            // Setup.
            //title and description are enough to find that the video hasn't changed
            var sourceMetadata = new TestVideoMetadata(videoProviderMock.Object, "source-1", "title", "description");
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("source-1");
            SetupIndexedVideos(indexedVideo);
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            Assert.Equal(0, sourceMetadata.FetchCount);
            Assert.False(sourceMetadata.IsDataFetched);
            Assert.Empty(uploadCalls);

            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(ExistingIndexId, result.IndexId);
            Assert.False(result.IsManifestUploaded);
        }

        [Fact]
        public async Task RunAsync_StartsNoVideoOnceCanceled()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"), BuildSourceMetadata("source-2"));
            using var cancellation = new CancellationTokenSource();
            var firstCheck = new TaskCompletionSource();
            videoProviderMock
                .Setup(p => p.IsBetterQualityAvailableAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (VideoMetadataBase metadata, ProjectDirectory _, CancellationToken cancellationToken) =>
                {
                    RecordStepEvent($"check {metadata.SourceId}");
                    await firstCheck.Task;

                    //the first video stops in the cancellation, leaving the place of the check while the second one
                    //still waits for it: the callbacks of a token run from the last one registered
                    var stop = new TaskCompletionSource<bool>();
                    await using var registration = cancellationToken.Register(() => stop.TrySetCanceled(cancellationToken));
                    RecordStepEvent($"check {metadata.SourceId} stoppable");
                    return await stop.Task;
                });
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer, cancellationToken: cancellation.Token);
            await WaitUntilAsync(() => GetStepEvents().Contains("check source-1"));
            firstCheck.SetResult();
            await WaitUntilAsync(() => GetStepEvents().Contains("check source-1 stoppable"));
            await cancellation.CancelAsync();
            var exception = await Record.ExceptionAsync(() => WaitForRunAsync(run));

            // Assert.
            Assert.IsAssignableFrom<OperationCanceledException>(exception);
            Assert.DoesNotContain(
                ioServiceMock.Invocations,
                i => i.Arguments.FirstOrDefault() is string line &&
                     line.StartsWith("Processing video #2", StringComparison.Ordinal));
        }

        [Fact]
        public async Task RunAsync_StopsAtTheEndOfTheSession()
        {
            // Setup.
            var firstMetadata = BuildSourceMetadata("source-1");
            var secondMetadata = BuildSourceMetadata("source-2");
            SetupSourceVideos(firstMetadata, secondMetadata);
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            videoUploaderServiceMock
                .Setup(u => u.UploadVideoAsync(
                    It.Is<SourceVideo>(v => v.Metadata == firstMetadata),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<string>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<PostageBatchId?>()))
                .ThrowsAsync(sessionEndedException);
            var importer = BuildImporter();

            // Action.
            var exception = await Record.ExceptionAsync(() => RunAsync(
                importer,
                removeUnrecognizedVideos: true,
                removeMissingVideosFromSource: true));

            // Assert.
            //no request of the user can succeed: the run stops, keeping the results of what it did
            Assert.Same(sessionEndedException, exception);
            var result = Assert.IsType<VideoImportResultFailed>(Assert.Single(reportedResults));
            Assert.Same(firstMetadata, result.SourceMetadata);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(secondMetadata, It.IsAny<ProjectDirectory>(), It.IsAny<CancellationToken>()),
                Times.Never);
            cleanerVideoServiceMock.VerifyNoOtherCalls();
            Assert.StartsWith("Import stopped.", GetSummary(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task RunAsync_StopsAtTheVideoInProgressWhenCanceled()
        {
            // Setup.
            //the run is canceled while the first video is encoded, which stops as the real encoding does
            using var cancellationTokenSource = new CancellationTokenSource();
            var firstMetadata = BuildSourceMetadata("source-1");
            var secondMetadata = BuildSourceMetadata("source-2");
            SetupSourceVideos(firstMetadata, secondMetadata);
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    firstMetadata,
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (VideoMetadataBase metadata, ProjectDirectory projectDirectory, CancellationToken cancellationToken) =>
                {
                    File.WriteAllText(Path.Combine(projectDirectory.DirPath, "partial-encoding"), "content");
                    await cancellationTokenSource.CancelAsync();
                    cancellationToken.ThrowIfCancellationRequested();
                    return await BuildVideoAsync(metadata);
                });
            var importer = BuildImporter();

            // Action.
            var exception = await Record.ExceptionAsync(
                () => RunAsync(importer, cancellationToken: cancellationTokenSource.Token));

            // Assert.
            //the canceled video is not a failed one, its work is kept for the next run, and no other video starts
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Empty(reportedResults);
            var firstDirectory = new WorkingDirectory(workingDirectoryPath).GetProjectDirectory(firstMetadata, hasher);
            Assert.True(File.Exists(Path.Combine(firstDirectory.DirPath, "partial-encoding")));
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(secondMetadata, It.IsAny<ProjectDirectory>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        // The run is canceled while the first video is uploaded and the second is encoded: both stop, and no other
        // video starts.
        [Fact]
        public async Task RunAsync_StopsEveryStepWhenCanceled()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            SetupSourceVideos(
                BuildSourceMetadata("source-1"),
                BuildSourceMetadata("source-2"),
                BuildSourceMetadata("source-3"));
            SetupSteps((step, sourceId, cancellationToken) => (step, sourceId) switch
            {
                ("upload", "source-1") or ("encode", "source-2") => Task.Delay(Timeout.Infinite, cancellationToken),
                _ => Task.CompletedTask
            });
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer, removeUnrecognizedVideos: true, cancellationToken: cancellationTokenSource.Token);
            await WaitUntilAsync(() => GetStepEvents().Contains("encode source-2 start"));
            await cancellationTokenSource.CancelAsync();
            var exception = await Record.ExceptionAsync(() => WaitForRunAsync(run));

            // Assert.
            //a canceled video is not a failed one: its work is kept for the next run
            Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
            Assert.Empty(reportedResults);
            Assert.DoesNotContain("upload source-2 start", GetStepEvents());
            cleanerVideoServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_StopsTheRemovalsAtTheEndOfTheSession()
        {
            // Setup.
            var sourceListing = SetupSourceVideos(BuildSourceMetadata("source-1"));
            var indexedVideos = SetupIndexedVideos(BuildIndexedVideo("another-source-id"));
            var sessionEndedException = new EthernaSessionEndedException("The session is over, sign in again");
            var failedRemoval = VideoRemovalResult.Failed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("missing-1"),
                sessionEndedException);
            cleanerVideoServiceMock
                .Setup(c => c.DeleteVideosRemovedFromSourceAsync(sourceListing, indexedVideos, false, TestContext.Current.CancellationToken))
                .Returns(ThrowAfterAsync(sessionEndedException, failedRemoval));
            var importer = BuildImporter();

            // Action.
            var exception = await Record.ExceptionAsync(() => RunAsync(
                importer,
                removeUnrecognizedVideos: true,
                removeMissingVideosFromSource: true));

            // Assert.
            //the removal the session ended is reported, then the run stops
            Assert.Same(sessionEndedException, exception);
            Assert.Same(failedRemoval, Assert.Single(reportedRemovals));
            cleanerVideoServiceMock.Verify(
                c => c.DeleteExogenousVideosAsync(It.IsAny<IEnumerable<IndexedVideo>>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Never);
            ioServiceMock.Verify(
                io => io.WriteErrorLine("The session is over: the removal stops, sign in again to go on"),
                Times.Once);
            Assert.StartsWith("Import stopped.", GetSummary(), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAsync_KeepsTheTextOfAPublishedVideoWhoseSourceHasOnlyADefaultOne(bool forceVideoUpload)
        {
            // Setup.
            SetupSourceVideos(new TestVideoMetadata(
                videoProviderMock.Object, "source-1", "my-file", "", TimeSpan.FromSeconds(10), hasDefaultText: true));
            SetupIndexedVideos(BuildIndexedVideo("source-1"));
            SetupPublishedManifest();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, forceVideoUpload: forceVideoUpload);

            // Assert.
            //nothing to update without uploading the video again, whose new manifest has the text of the published one
            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(forceVideoUpload, result.IsManifestUploaded);
            Assert.Equal(
                forceVideoUpload ? [("title", "description")] : [],
                uploadCalls.Select(c => (c.Video.Title, c.Video.Description)));
        }

        [Fact]
        public async Task RunAsync_UpdatesOnlyTheManifestOfAnIndexedVideoWithChangedMetadata()
        {
            // Setup.
            var sourceMetadata = BuildSourceMetadata("source-1", "New title");
            SetupSourceVideos(sourceMetadata);
            var indexedVideo = BuildIndexedVideo("source-1");
            SetupIndexedVideos(indexedVideo);
            var (subtitle, thumbnail, videoEncoding) = await SetupMigrableManifestAsync();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer, fundDownload: true, fundPinning: true);

            // Assert.
            //the files already on swarm are reused, with the postage batch of the indexed video,
            //and the new manifest keeps the creation date of the one it updates
            var uploadCall = Assert.Single(uploadCalls);
            Assert.Equal(ExistingBatchId, uploadCall.BatchId);
            Assert.True(uploadCall.IsContentUploaded);
            Assert.True(uploadCall.FundDownload);
            Assert.True(uploadCall.FundPinning);
            Assert.Equal(UserEthAddress, uploadCall.OwnerEthAddress);
            Assert.Equal(ExistingIndexId, uploadCall.Video.EthernaIndexId);
            Assert.Equal(ExistingManifestCreatedAt, uploadCall.Video.FirstCreatedAt);
            Assert.Same(indexedVideo.PersonalData, uploadCall.Video.IndexedPersonalData);
            Assert.Same(sourceMetadata, uploadCall.Video.Metadata);
            Assert.Equal([subtitle], uploadCall.Video.SubtitleFiles);
            Assert.Equal([thumbnail], uploadCall.Video.ThumbnailFiles);
            Assert.Same(videoEncoding, uploadCall.Video.VideoEncoding);
            videoProviderMock.Verify(
                p => p.EncodeVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);

            var result = Assert.IsType<VideoImportResultSucceeded>(Assert.Single(reportedResults));
            Assert.Equal(ExistingIndexId, result.IndexId);
            Assert.False(result.IsContentUploaded);
            Assert.True(result.IsManifestUploaded);
            Assert.Equal(UploadedManifestReference, result.Reference);
        }

        [Fact]
        public async Task RunAsync_UsesTheCustomWorkingDirectory()
        {
            // Setup.
            SetupSourceVideos();
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            Assert.True(Directory.Exists(workingDirectoryPath));
        }

        // The upload of the first video waits: the second, with its chunks, waits for it in the waiting place, so
        // the chunks of the third are created meanwhile, and the fourth, encoded, waits for them.
        [Fact]
        public async Task RunAsync_WaitsForTheUploadWithTheChunksOfAVideo()
        {
            // Setup.
            SetupSourceVideos(
                BuildSourceMetadata("source-1"),
                BuildSourceMetadata("source-2"),
                BuildSourceMetadata("source-3"),
                BuildSourceMetadata("source-4"));
            var firstUpload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SetupSteps((step, sourceId, _) =>
                (step, sourceId) == ("upload", "source-1") ? firstUpload.Task : Task.CompletedTask);
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer);
            await WaitUntilAsync(() => GetStepEvents().Contains("encode source-4 end"));
            await Task.Delay(300, TestContext.Current.CancellationToken);
            var stepsWhileUploading = GetStepEvents();
            firstUpload.SetResult();
            await WaitForRunAsync(run);

            // Assert.
            Assert.Contains("chunks source-3 end", stepsWhileUploading);
            Assert.DoesNotContain("chunks source-4 start", stepsWhileUploading);
            Assert.DoesNotContain("upload source-2 start", stepsWhileUploading);
            Assert.Equal(4, reportedResults.OfType<VideoImportResultSucceeded>().Count());
        }

        // The encoding of the first video waits: the download of the second goes on meanwhile.
        [Fact]
        public async Task RunAsync_WorksOnEveryStepAtOnceEachOnAVideo()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1"), BuildSourceMetadata("source-2"));
            var firstEncoding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SetupSteps((step, sourceId, _) =>
                (step, sourceId) == ("encode", "source-1") ? firstEncoding.Task : Task.CompletedTask);
            var importer = BuildImporter();

            // Action.
            var run = RunAsync(importer);
            await WaitUntilAsync(() => GetStepEvents().Contains("download source-2 end"));
            firstEncoding.SetResult();
            await WaitForRunAsync(run);

            // Assert.
            var steps = GetStepEvents();
            Assert.True(
                Array.IndexOf(steps, "download source-2 end") < Array.IndexOf(steps, "encode source-1 end"),
                string.Join(", ", steps));
            Assert.Equal(2, reportedResults.OfType<VideoImportResultSucceeded>().Count());
        }

        [Fact]
        public async Task RunAsync_WritesTheTitleOfAVideoWithoutTheTimeStamp()
        {
            // Setup.
            SetupSourceVideos(BuildSourceMetadata("source-1", "My title"));
            var importer = BuildImporter();

            // Action.
            await RunAsync(importer);

            // Assert.
            //the io service stamps the lines of the log by default, this one refuses it
            ioServiceMock.Verify(io => io.WriteLine("Title: My title", false), Times.Once);
            ioServiceMock.Verify(io => io.WriteLine("Processing video #1 of #1. Source Id: source-1"), Times.Once);
        }

        // Helpers.
        //the steps are the real ones, over the mocked services
        private VideoImporterService BuildImporter(string? apiKey = null)
        {
            options.ApiKey = apiKey;
            return new(
                cleanerVideoServiceMock.Object,
                ethernaIndexClientMock.Object,
                ethernaSignInServiceMock.Object,
                importOutcome,
                new ImportPipeline(
                    new CheckStep(
                        hasher,
                        ioServiceMock.Object,
                        receiptServiceMock.Object,
                        Mock.Of<ISwarmClient>(),
                        timeProvider,
                        videoManifestServiceMock.Object,
                        videoMappingServiceMock.Object,
                        videoUploaderServiceMock.Object),
                    new ContentChunksStep(receiptServiceMock.Object, videoUploaderServiceMock.Object),
                    new DownloadStep(),
                    new EncodingStep(receiptServiceMock.Object),
                    ioServiceMock.Object,
                    new UploadStep(videoUploaderServiceMock.Object),
                    new UploadWaitingStep()),
                ioServiceMock.Object,
                options,
                resultReporterServiceMock.Object,
                timeProvider);
        }

        private IndexedVideo BuildIndexedVideo(
            string sourceId,
            string sourceProviderName = SourceName,
            string? sourceVideoId = null,
            string clientVersion = "0.4.0.0") =>
            TestData.BuildIndexedVideo(
                ExistingIndexId,
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    clientVersion,
                    sourceProviderName,
                    sourceVideoId ?? hasher.ComputeHash(sourceId).ToHex(),
                    null,
                    null),
                "title",
                "description",
                ExistingManifestReference,
                ExistingBatchId);

        private static IAsyncEnumerable<VideoRemovalResult> BuildRemovalResults(
            VideoRemovalReason reason,
            params string[] removedIndexIds) =>
            removedIndexIds
                .Select(id => VideoRemovalResult.Removed(reason, TestData.BuildIndexedVideo(id)))
                .ToAsyncEnumerable();

        private TestVideoMetadata BuildSourceMetadata(
            string sourceId,
            string title = "title",
            string description = "description",
            IEnumerable<string>? sourceOldIds = null) =>
            new(videoProviderMock.Object, sourceId, title, description, TimeSpan.FromSeconds(10), sourceOldIds);

        private async Task<SourceVideo> BuildVideoAsync(VideoMetadataBase metadata)
        {
            var directoryPath = tempDirectory.GetPath("videos", Guid.NewGuid().ToString());
            Directory.CreateDirectory(directoryPath);

            return new SourceVideo(
                metadata,
                [],
                [await TestData.CreateThumbnailFileAsync(uFileProvider, Path.Combine(directoryPath, "thumb.jpg"), 64, 36)],
                TestData.BuildMp4VideoEncoding(uFileProvider, Path.Combine(directoryPath, "video"), [(720, 1280)]));
        }

        /// <summary>
        /// Create the directory of a video holding some work, taken by a run the last time at the given time
        /// </summary>
        private static ProjectDirectory CreateProjectDirectory(
            WorkingDirectory workingDirectory,
            string dirName,
            DateTime lastUseTimeUtc)
        {
            var projectDirectory = workingDirectory.GetProjectDirectory(dirName);
            projectDirectory.EncodedDirectory.CreateDirectory();
            Directory.SetLastWriteTimeUtc(projectDirectory.DirPath, lastUseTimeUtc);
            return projectDirectory;
        }

        private string[] GetStepEvents()
        {
            lock (stepEvents)
                return [.. stepEvents];
        }

        private string GetSummary() =>
            ioServiceMock.Invocations
                .Where(i => i.Method.Name == nameof(IIoService.WriteSuccessLine))
                .Select(i => (string)i.Arguments[0]!)
                .Single(s => s.Contains("Total video processed:", StringComparison.Ordinal));

        /// <summary>
        /// Run the import, canceled by the token of the test unless the test gives one
        /// </summary>
        private Task RunAsync(
            VideoImporterService importer,
            bool removeUnrecognizedVideos = false,
            bool removeMissingVideosFromSource = false,
            bool forceVideoUpload = false,
            bool fundDownload = false,
            bool fundPinning = false,
            bool unpinRemovedVideos = false,
            CancellationToken? cancellationToken = null)
        {
            options.ForceVideoUpload = forceVideoUpload;
            options.FundDownload = fundDownload;
            options.FundPinning = fundPinning;
            options.RemoveMissingVideosFromSource = removeMissingVideosFromSource;
            options.RemoveUnrecognizedVideos = removeUnrecognizedVideos;
            options.UnpinRemovedVideos = unpinRemovedVideos;
            return importer.RunAsync(
                videoProviderMock.Object,
                SourceUri,
                cancellationToken ?? TestContext.Current.CancellationToken);
        }

        private void RecordStepEvent(string stepEvent)
        {
            lock (stepEvents)
                stepEvents.Add(stepEvent);
        }

        /// <summary>
        /// Give the results, then throw, as the removals do at the end of the session
        /// </summary>
        private static async IAsyncEnumerable<VideoRemovalResult> ThrowAfterAsync(
            Exception exception,
            params VideoRemovalResult[] results)
        {
            foreach (var result in results)
                yield return result;

            await Task.CompletedTask;
            throw exception;
        }

        /// <summary>
        /// Record the steps of every video as they start and end, waiting in each one for what the test gives: the
        /// check, the download, the encoding, the chunks and the upload
        /// </summary>
        private void SetupSteps(Func<string, string, CancellationToken, Task> waitInStep)
        {
            async Task RunStepAsync(string step, VideoMetadataBase metadata, CancellationToken cancellationToken)
            {
                RecordStepEvent($"{step} {metadata.SourceId} start");
                await waitInStep(step, metadata.SourceId, cancellationToken);
                RecordStepEvent($"{step} {metadata.SourceId} end");
            }

            videoProviderMock
                .Setup(p => p.IsBetterQualityAvailableAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns((VideoMetadataBase metadata, ProjectDirectory _, CancellationToken _) =>
                {
                    RecordStepEvent($"check {metadata.SourceId}");
                    return Task.FromResult(false);
                });
            videoProviderMock
                .Setup(p => p.DownloadVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns((VideoMetadataBase metadata, ProjectDirectory _, CancellationToken cancellationToken) =>
                    RunStepAsync("download", metadata, cancellationToken));
            videoProviderMock
                .Setup(p => p.EncodeVideoAsync(
                    It.IsAny<VideoMetadataBase>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (VideoMetadataBase metadata, ProjectDirectory _, CancellationToken cancellationToken) =>
                {
                    await RunStepAsync("encode", metadata, cancellationToken);
                    return await BuildVideoAsync(metadata);
                });
            videoUploaderServiceMock
                .Setup(u => u.CreateContentChunksAsync(
                    It.IsAny<SourceVideo>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>()))
                .Returns((SourceVideo video, ProjectDirectory _, CancellationToken cancellationToken) =>
                    RunStepAsync("chunks", video.Metadata, cancellationToken));
            videoUploaderServiceMock
                .Setup(u => u.UploadVideoAsync(
                    It.IsAny<SourceVideo>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<bool>(),
                    It.IsAny<string>(),
                    It.IsAny<ProjectDirectory>(),
                    It.IsAny<CancellationToken>(),
                    It.IsAny<PostageBatchId?>()))
                .Returns(async (
                    SourceVideo video,
                    bool _,
                    bool _,
                    bool _,
                    string _,
                    ProjectDirectory _,
                    CancellationToken cancellationToken,
                    PostageBatchId? _) =>
                {
                    await RunStepAsync("upload", video.Metadata, cancellationToken);
                    video.EthernaIndexId ??= NewIndexId;
                    video.EthernaPermalinkReference = UploadedManifestReference;
                });
        }

        private IndexedVideo[] SetupIndexedVideos(params IndexedVideo[] indexedVideos)
        {
            ethernaIndexClientMock
                .Setup(c => c.GetAllVideosByOwnerAsync(UserEthAddress, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(indexedVideos);
            return indexedVideos;
        }

        private async Task<(SubtitleFile Subtitle, ThumbnailFile Thumbnail, VideoEncodingBase VideoEncoding)>
            SetupMigrableManifestAsync(bool isNsfw = false)
        {
            var directoryPath = tempDirectory.GetPath("migrated");
            Directory.CreateDirectory(directoryPath);
            var subtitleFilePath = Path.Combine(directoryPath, "0.vtt");
            await File.WriteAllTextAsync(subtitleFilePath, "WEBVTT\n\n00:00.000 --> 00:02.000\nHello\n");
            var subtitle = await SubtitleFile.BuildNewAsync(
                uFileProvider.BuildNewUFile(new BasicUUri(subtitleFilePath, UUriKind.LocalAbsolute)),
                "English",
                "en",
                TestData.BuildReference(11));
            var thumbnail = await TestData.CreateThumbnailFileAsync(
                uFileProvider,
                Path.Combine(directoryPath, "thumb.jpg"),
                64,
                36);
            VideoEncodingBase videoEncoding = TestData.BuildMp4VideoEncoding(
                uFileProvider,
                Path.Combine(directoryPath, "video"),
                [(720, 1280)]);

            var captionSource = new VideoManifestCaptionSource("English", "en", "0.vtt", TestData.BuildReference(11));
            var manifest = SetupPublishedManifest(
                new VideoManifestImage(
                    16f / 9,
                    thumbnail.Blurhash,
                    [new VideoManifestImageSource("thumb.jpg", ImageType.Jpeg, 64, TestData.BuildReference(10))]),
                isNsfw,
                captionSource);
            videoMappingServiceMock
                .Setup(m => m.BuildVideoAsync(
                    It.Is<PublishedVideoManifest>(p => p.Manifest == manifest),
                    It.IsAny<IReadOnlyChunkStore>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Video(
                    manifest.Title,
                    manifest.Description,
                    manifest.IsNsfw,
                    [subtitle],
                    [thumbnail],
                    videoEncoding));

            return (subtitle, thumbnail, videoEncoding);
        }

        /// <summary>
        /// Publish the manifest of the indexed video, created on a date that is not the one the index gives it
        /// </summary>
        private VideoManifest SetupPublishedManifest(
            VideoManifestImage? thumbnail = null,
            bool isNsfw = false,
            params VideoManifestCaptionSource[] captionSources)
        {
            var manifest = VideoManifest.BuildManifestV3(
                16f / 9,
                ExistingManifestCreatedAt,
                "description",
                TimeSpan.FromSeconds(10),
                isNsfw,
                "title",
                TestData.OwnerAddress,
                null,
                [new VideoManifestVideoSource("720.mp4", VideoType.Mp4, "720p", 100, [], [], [], TestData.BuildReference(12))],
                thumbnail,
                captionSources);
            videoManifestServiceMock
                .Setup(s => s.GetPublishedVideoManifestAsync(
                    ExistingManifestReference,
                    It.IsAny<IReadOnlyChunkStore>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PublishedVideoManifest(ExistingManifestReference, manifest, []));
            return manifest;
        }

        private SourceListing SetupSourceVideos(params VideoMetadataBase[] sourceVideosMetadata)
        {
            var sourceListing = new SourceListing(videoProviderMock.Object, sourceVideosMetadata);
            videoProviderMock
                .Setup(p => p.GetVideosMetadataAsync(SourceUri, It.IsAny<CancellationToken>()))
                .ReturnsAsync(sourceListing);
            return sourceListing;
        }

        /// <summary>
        /// Wait for a run the test let go on, failing the test when the run doesn't end
        /// </summary>
        private static Task WaitForRunAsync(Task run) =>
            run.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        /// <summary>
        /// Wait for the steps the test waits for, failing it when they don't come
        /// </summary>
        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (!condition())
            {
                if (DateTime.UtcNow > timeout)
                    throw new TimeoutException("The steps waited for didn't come");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }
    }
}
