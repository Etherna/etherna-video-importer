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

using Etherna.Authentication.Native;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.UniversalFiles.Extensions;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Models.Domain.Directories;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Utilities
{
    public sealed class SwarmFileDownloaderTest : IDisposable
    {
        // Classes.
        /// <summary>
        /// The content of a response whose connection closes before its end
        /// </summary>
        private sealed class InterruptedStream(byte[] content) : MemoryStream(content)
        {
            public override async ValueTask<int> ReadAsync(
                Memory<byte> buffer,
                CancellationToken cancellationToken = default) =>
                await base.ReadAsync(buffer, cancellationToken) is var readByteSize and > 0 ?
                    readByteSize :
                    throw new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
        }

        // Fields.
        private readonly byte[] content = [.. Enumerable.Range(0, 3_000_000).Select(i => (byte)(i % 251))];
        private readonly FakeSwarm fakeSwarm = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly SourceDirectory sourceDirectory;
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public SwarmFileDownloaderTest()
        {
            sourceDirectory = new SourceDirectory(tempDirectory.DirPath);
        }

        public void Dispose()
        {
            fakeSwarm.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Fact]
        public async Task DownloadAsync_CopiesAFileOnSwarm()
        {
            // Setup.
            var fileUri = await AddFileAsync();
            var downloader = BuildDownloader();

            // Action.
            await downloader.DownloadAsync(fileUri, sourceDirectory, TestContext.Current.CancellationToken);

            // Assert.
            var copyUri = downloader.GetReadableUri(fileUri, sourceDirectory);
            Assert.Equal(UUriKind.LocalAbsolute, copyUri.UriKind);
            Assert.Equal(content, await File.ReadAllBytesAsync(copyUri.OriginalUri, TestContext.Current.CancellationToken));
            Assert.Equal([copyUri.OriginalUri], Directory.GetFiles(sourceDirectory.DirPath));
            ioServiceMock.Verify(
                io => io.WriteProgress(It.Is<string>(m => m.Contains("(100.00%) 2.86MB of 2.86MB.", StringComparison.Ordinal))),
                Times.Once);
        }

        [Fact]
        public async Task DownloadAsync_CopiesTheFilesOfAVideoWithOneProgress()
        {
            // Setup.
            //one of them is already there
            var uFileProvider = fakeSwarm.BuildUFileProvider();
            List<FileBase> files = [];
            for (var i = 0; i < 3; i++)
                files.Add(await uFileProvider.BuildSwarmFileAsync(
                    new SwarmAddress(await fakeSwarm.AddFileAsync([.. content[..100], (byte)i], $"{i}.ts")),
                    fakeSwarm.ChunkStore,
                    TestContext.Current.CancellationToken));
            var downloader = BuildDownloader();
            await downloader.DownloadAsync([files[0]], "First", sourceDirectory, TestContext.Current.CancellationToken);

            // Action.
            await downloader.DownloadAsync(files, "Others", sourceDirectory, TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(3, Directory.GetFiles(sourceDirectory.DirPath).Length);
            Assert.Equal(
                ["First (100.00%)", "Others (50.00%)", "Others (100.00%)"],
                ioServiceMock.Invocations
                    .Where(i => i.Method.Name == nameof(IIoService.WriteProgress))
                    .Select(i => string.Join(' ', ((string)i.Arguments[0]!).Split(' ')[..2])));
        }

        [Theory]
        [InlineData("/videos/video.mp4")]
        [InlineData("https://example.com/video.mp4")]
        public async Task DownloadAsync_LeavesTheOtherFilesWhereTheyAre(string uri)
        {
            // Setup.
            var fileUri = new BasicUUri(uri);
            var downloader = BuildDownloader();

            // Action.
            await downloader.DownloadAsync(fileUri, sourceDirectory, TestContext.Current.CancellationToken);

            // Assert.
            Assert.Same(fileUri, downloader.GetReadableUri(fileUri, sourceDirectory));
            Assert.False(sourceDirectory.Exists());
        }

        [Fact]
        public async Task DownloadAsync_LeavesNothingOfADownloadThatIsCanceled()
        {
            // Setup.
            //the run is canceled at the first progress, with a part of the file written
            var fileUri = await AddFileAsync();
            using var cancellation = new CancellationTokenSource();
            ioServiceMock.Setup(io => io.WriteProgress(It.IsAny<string>())).Callback(cancellation.Cancel);

            // Assert.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => BuildDownloader().DownloadAsync(fileUri, sourceDirectory, cancellation.Token));
            Assert.Empty(Directory.GetFiles(sourceDirectory.DirPath));
            ioServiceMock.Verify(io => io.WriteException(It.IsAny<Exception>()), Times.Never);
        }

        [Fact]
        public async Task DownloadAsync_StopsAtTheEndOfTheSession()
        {
            // Setup.
            //no retry can succeed until a new sign in
            SetupFileHeadersFailure(int.MaxValue, new EthernaSessionEndedException("The session is over"));

            // Assert.
            await Assert.ThrowsAsync<EthernaSessionEndedException>(
                () => BuildDownloader().DownloadAsync(
                    new SwarmUUri(TestData.BuildReference(1).ToString()),
                    sourceDirectory,
                    TestContext.Current.CancellationToken));
            VerifyFileHeadersRequests(1);
        }

        [Fact]
        public async Task DownloadAsync_TakesTheCopyOfARunBeforeAsItIs()
        {
            // Setup.
            var fileUri = await AddFileAsync();
            await BuildDownloader().DownloadAsync(fileUri, sourceDirectory, TestContext.Current.CancellationToken);
            VerifyFileHeadersRequests(1);

            // Action.
            await BuildDownloader().DownloadAsync(fileUri, sourceDirectory, TestContext.Current.CancellationToken);

            // Assert.
            VerifyFileHeadersRequests(1);
        }

        [Fact]
        public async Task DownloadAsync_TriesAgainAfterAFailure()
        {
            // Setup.
            var fileUri = await AddFileAsync();
            var downloader = BuildDownloader();
            SetupFileHeadersFailure(1, new IOException("the gateway is temporarily unreachable"));

            // Action.
            await downloader.DownloadAsync(fileUri, sourceDirectory, TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(
                content.Length,
                new FileInfo(downloader.GetReadableUri(fileUri, sourceDirectory).OriginalUri).Length);
            ioServiceMock.Verify(io => io.WriteException(It.IsAny<IOException>()), Times.Once);
        }

        [Fact]
        public async Task DownloadAsync_TriesAgainAfterAnIncompleteDownload()
        {
            // Setup.
            //a connection that closes early fails the read of the content
            await using var interruptedContent = new InterruptedStream(content[..1000]);
            var fileUri = await AddFileAsync();
            var downloader = BuildDownloader();
            var requestsCount = 0;
            fakeSwarm.ClientMock
                .When(() => requestsCount++ == 0)
                .Setup(c => c.GetFileAsync(
                    It.IsAny<SwarmAddress>(),
                    It.IsAny<bool?>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<RedundancyStrategy?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<string?>(),
                    It.IsAny<int?>(),
                    It.IsAny<long?>(),
                    It.IsAny<string?>(),
                    It.IsAny<string?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new FileResponse(new SwarmResponseHeaders([]), interruptedContent));

            // Action.
            await downloader.DownloadAsync(fileUri, sourceDirectory, TestContext.Current.CancellationToken);

            // Assert.
            Assert.Equal(
                content,
                await File.ReadAllBytesAsync(
                    downloader.GetReadableUri(fileUri, sourceDirectory).OriginalUri,
                    TestContext.Current.CancellationToken));
            Assert.Single(Directory.GetFiles(sourceDirectory.DirPath));
            ioServiceMock.Verify(io => io.WriteException(It.IsAny<HttpIOException>()), Times.Once);
        }

        [Fact]
        public async Task GetReadableUri_IsAnotherCopyForEachAddress()
        {
            // Setup.
            //the list of a json file can change the source of a video, which keeps its directory
            var reference = await fakeSwarm.AddFileAsync(content, "video.mp4");
            var downloader = BuildDownloader();

            // Assert.
            Assert.NotEqual(
                downloader.GetReadableUri(new SwarmUUri($"{reference}/first.mp4"), sourceDirectory),
                downloader.GetReadableUri(new SwarmUUri($"{reference}/second.mp4"), sourceDirectory));
        }

        // Helpers.
        private async Task<SwarmUUri> AddFileAsync() =>
            new(new SwarmAddress(await fakeSwarm.AddFileAsync(content, "video.mp4")));

        private SwarmFileDownloader BuildDownloader() =>
            TestData.BuildSwarmFileDownloader(fakeSwarm.BuildUFileProvider(), ioServiceMock.Object);

        /// <summary>
        /// Make the first requests of the headers of a file fail, before the node answers
        /// </summary>
        private void SetupFileHeadersFailure(int failuresCount, Exception exception)
        {
            var requestsCount = 0;
            fakeSwarm.ClientMock
                .When(() => requestsCount++ < failuresCount)
                .Setup(c => c.TryGetFileHeadersAsync(
                    It.IsAny<SwarmAddress>(),
                    It.IsAny<long?>(),
                    It.IsAny<string?>(),
                    It.IsAny<string?>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<RedundancyStrategy?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<string?>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(exception);
        }

        private void VerifyFileHeadersRequests(int requestsCount) =>
            Assert.Equal(
                requestsCount,
                fakeSwarm.ClientMock.Invocations.Count(i => i.Method.Name == "TryGetFileHeadersAsync"));
    }
}
