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

using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IIoService = Etherna.CliHelper.Services.IIoService;

namespace Etherna.VideoImporter.Commands.Evi
{
    public class JsonCommandTest
    {
        // Fields.
        private readonly Mock<IEthernaVideoImporter> importerMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly JsonListVideoProvider videoProvider = EviCommandFactory.BuildJsonListVideoProvider();

        // Tests.
        [Theory]
        [InlineData("--remove-unrecognized", true, false, false, false, false, false, false)]
        [InlineData("--remove-missing", false, true, false, false, false, false, false)]
        [InlineData("--force", false, false, true, false, false, false, false)]
        [InlineData("--offer", false, false, false, true, false, false, false)]
        [InlineData("--pin", false, false, false, false, true, false, false)]
        [InlineData("--unpin", false, false, false, false, false, true, false)]
        [InlineData("--ignore-update", false, false, false, false, false, false, true)]
        public async Task RunAsync_GivesTheOptionsOfTheRunToTheImporterWhereverTheyAreGiven(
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
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object, videoProvider);

            // Action.
            //an option of evi is accepted before its command and after it
            await command.RunAsync([option, "json", "list.json"]);
            await command.RunAsync(["json", option, "list.json"]);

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
                Times.Exactly(2));
        }

        [Fact]
        public async Task RunAsync_GivesTheCancellationTokenOfTheRunToTheImporter()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object, videoProvider);

            // Action.
            await command.RunAsync(["json", "list.json"], cancellationTokenSource.Token);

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
        public async Task RunAsync_ImportsTheVideosOfTheList()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object, videoProvider);

            // Action.
            await command.RunAsync(["json", "path/to/list.json"]);

            // Assert.
            //nothing is asked by default, not even the pin
            importerMock.Verify(
                i => i.RunAsync(
                    videoProvider,
                    It.Is<IEnumerable<string>>(uris => uris.SequenceEqual(new[] { "path/to/list.json" })),
                    false, false, false, false, false, false, false,
                    It.IsAny<CancellationToken>()),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_PrintsTheFormatOfTheListInTheHelp()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object, videoProvider);

            // Action.
            await command.RunAsync(["json", "--help"]);

            // Assert.
            //the format follows the argument of the list, before the options
            ioServiceMock.Verify(
                io => io.Write(It.Is<string?>(help =>
                    help != null &&
                    help.Contains("Usage:  evi json [OPTIONS] LIST_URI") &&
                    help.Contains("\"Source\": \"https://www.youtube.com/watch?v=xxxxxxxxxxx\"") &&
                    help.Contains("Title and Description are mandatory with a video file.") &&
                    help.IndexOf("LIST_URI string", StringComparison.Ordinal) < help.IndexOf("Json list format:", StringComparison.Ordinal) &&
                    help.IndexOf("Json list format:", StringComparison.Ordinal) < help.IndexOf("Options of evi:", StringComparison.Ordinal))),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_ThrowsWithMoreThanOneList()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object, videoProvider);

            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => command.RunAsync(["json", "first.json", "second.json"]));
            Assert.Equal("evi json: unexpected argument 'second.json'.", exception.Message);
            importerMock.VerifyNoOtherCalls();
        }
    }
}
