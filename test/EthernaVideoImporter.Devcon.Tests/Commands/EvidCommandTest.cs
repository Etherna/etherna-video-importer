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

using Etherna.CliHelper;
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Core.Utilities;
using Etherna.VideoImporter.Devcon.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IIoService = Etherna.CliHelper.Services.IIoService;

namespace Etherna.VideoImporter.Devcon.Commands
{
    public sealed class EvidCommandTest : IDisposable
    {
        // Fields.
        private readonly Mock<IEthernaVideoImporter> importerMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly TempDirectory tempDirectory = new();
        private readonly DevconVideoProvider videoProvider = new(
            Mock.Of<Core.Services.IIoService>(),
            Mock.Of<IYoutubeDownloader>());

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void Description_DescribesTheProgram()
        {
            // Setup.
            var command = BuildCommand();

            // Assert.
            Assert.Equal("evid", command.Name);
            Assert.True(command.IsRootCommand);
            Assert.StartsWith(
                "Tool to import videos on Etherna from Devcon archive.",
                command.Description,
                StringComparison.Ordinal);
            Assert.Contains("https://github.com/Etherna/etherna-video-importer", command.Description);
        }

        [Theory]
        [InlineData("--remove-unrecognized", true, false, false, false, false, false, false)]
        [InlineData("--remove-missing", false, true, false, false, false, false, false)]
        [InlineData("--force", false, false, true, false, false, false, false)]
        [InlineData("--offer", false, false, false, true, false, false, false)]
        [InlineData("--pin", false, false, false, false, true, false, false)]
        [InlineData("--unpin", false, false, false, false, false, true, false)]
        [InlineData("--ignore-update", false, false, false, false, false, false, true)]
        public async Task RunAsync_GivesTheOptionsOfTheRunToTheImporter(
            string option,
            bool removeUnrecognizedVideos,
            bool removeMissingVideosFromSource,
            bool forceVideoUpload,
            bool fundDownload,
            bool fundPinning,
            bool unpinRemovedVideos,
            bool ignoreAppUpdates)
        {
            // Setup.
            var command = BuildCommand();

            // Action.
            await command.RunAsync([option, tempDirectory.DirPath]);

            // Assert.
            importerMock.Verify(
                i => i.RunAsync(
                    videoProvider,
                    It.IsAny<IEnumerable<string>>(),
                    removeUnrecognizedVideos,
                    removeMissingVideosFromSource,
                    forceVideoUpload,
                    fundDownload,
                    fundPinning,
                    unpinRemovedVideos,
                    ignoreAppUpdates,
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task RunAsync_GivesTheCancellationTokenOfTheRunToTheImporter()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = BuildCommand();

            // Action.
            await command.RunAsync([tempDirectory.DirPath], cancellationTokenSource.Token);

            // Assert.
            importerMock.Verify(
                i => i.RunAsync(
                    videoProvider,
                    It.IsAny<IEnumerable<string>>(),
                    It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(),
                    It.IsAny<bool>(), It.IsAny<bool>(),
                    cancellationTokenSource.Token),
                Times.Once);
        }

        [Fact]
        public async Task RunAsync_ImportsTheVideosOfTheFolder()
        {
            // Setup.
            var command = BuildCommand();

            // Action.
            await command.RunAsync([tempDirectory.DirPath]);

            // Assert.
            //nothing is asked by default, not even the pin
            importerMock.Verify(
                i => i.RunAsync(
                    videoProvider,
                    It.Is<IEnumerable<string>>(uris => uris.SequenceEqual(new[] { tempDirectory.DirPath })),
                    false, false, false, false, false, false, false,
                    It.IsAny<CancellationToken>()),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
            ioServiceMock.Verify(io => io.WriteLine("Dry Run"), Times.Never);
        }

        [Fact]
        public async Task RunAsync_PrintsThatTheRunIsDryInDryMode()
        {
            // Setup.
            var command = BuildCommand();

            // Action.
            await command.RunAsync(["--dry", tempDirectory.DirPath]);

            // Assert.
            ioServiceMock.Verify(io => io.WriteLine("Dry Run"), Times.Once);
        }

        [Theory]
        [InlineData]
        [InlineData("-h")]
        [InlineData("--help")]
        public async Task RunAsync_PrintsTheHelpWithItsArgumentAndOptions(params string[] args)
        {
            // Setup.
            var command = BuildCommand();

            // Action.
            await command.RunAsync(args);

            // Assert.
            ioServiceMock.Verify(
                io => io.Write(It.Is<string?>(help =>
                    help != null &&
                    help.Contains("Usage:  evid [OPTIONS] VIDEO_FOLDER") &&
                    help.Contains("  VIDEO_FOLDER string ") &&
                    help.Contains("  -k, --api-key string ") &&
                    help.Contains("      --dry ") &&
                    help.Contains("--ttl has min value 2."))),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_ThrowsWithAnOptionAfterTheFolder()
        {
            // Setup.
            var command = BuildCommand();

            // Assert.
            //the option would not be applied
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => command.RunAsync([tempDirectory.DirPath, "--dry"]));
            Assert.Equal("evid: unexpected argument '--dry'.", exception.Message);
            importerMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_ThrowsWhenTheFolderDoesNotExist()
        {
            // Setup.
            var missingFolderPath = tempDirectory.GetPath("missing");
            var command = BuildCommand();

            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => command.RunAsync([missingFolderPath]));
            Assert.Equal($"evid: Not found Json directory path {missingFolderPath}", exception.Message);
            importerMock.VerifyNoOtherCalls();
        }

        // Helpers.
        /// <summary>
        /// Build the command as the program registers it, with the importer of the test and the provider built on
        /// mocks
        /// </summary>
        private EvidCommand BuildCommand()
        {
            var services = new ServiceCollection();
            services.AddSingleton(importerMock.Object);
            services.AddSingleton(videoProvider);
            services.AddCliHelper<ConsoleIoService>()
                .AddCommand<EvidCommand>();
            services.AddSingleton(ioServiceMock.Object); //replaces the console io service

            return services.BuildServiceProvider().GetRequiredService<EvidCommand>();
        }
    }
}
