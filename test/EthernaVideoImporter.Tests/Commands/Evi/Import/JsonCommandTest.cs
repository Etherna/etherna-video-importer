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
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    public class JsonCommandTest
    {
        // Fields.
        private readonly Mock<IImportLauncherService> importLauncherServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();

        // Tests.
        [Theory]
        [InlineData("--api-key", "id.secret", "import", "--force", "json", "list.json")]
        [InlineData("import", "--force", "--api-key", "id.secret", "json", "list.json")]
        [InlineData("import", "json", "--force", "list.json", "--api-key", "id.secret")]
        public async Task RunAsync_GivesTheOptionsOfItsParentsToTheImportWhereverTheyAreGiven(params string[] args)
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            importLauncherServiceMock.Verify(
                s => s.LaunchAsync<JsonListVideoProvider, string>(
                    "list.json",
                    It.Is<EviCommandOptions>(o => o.ApiKey.Value == "id.secret" && !o.IsDryRun.IsFound),
                    It.Is<ImportCommandOptions>(o => o.ForceVideoUpload.IsFound && !o.Pin.IsFound),
                    It.IsAny<CancellationToken>()),
                Times.Once);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_ImportsTheVideosOfTheList()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(["import", "json", "path/to/list.json"], cancellationTokenSource.Token);

            // Assert.
            importLauncherServiceMock.Verify(
                s => s.LaunchAsync<JsonListVideoProvider, string>(
                    "path/to/list.json",
                    It.IsNotNull<EviCommandOptions>(),
                    It.IsNotNull<ImportCommandOptions>(),
                    cancellationTokenSource.Token),
                Times.Once);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_PrintsTheFormatOfTheListInTheHelp()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(["import", "json", "--help"], TestContext.Current.CancellationToken);

            // Assert.
            //the format follows the argument of the list, before the options
            var help = ioServiceMock.GetWrittenData();
            Assert.Contains("Usage:  evi import json [OPTIONS] LIST_URI", help);
            Assert.Contains("\"Source\": \"https://www.youtube.com/watch?v=xxxxxxxxxxx\"", help);
            Assert.Contains("Title and Description are mandatory with a video file.", help);
            Assert.True(help.IndexOf("LIST_URI string", StringComparison.Ordinal) < help.IndexOf("Json list format:", StringComparison.Ordinal));
            Assert.True(help.IndexOf("Json list format:", StringComparison.Ordinal) < help.IndexOf("Options of evi import:", StringComparison.Ordinal));
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_ThrowsWithMoreThanOneList()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(
                () => command.RunAsync(["import", "json", "first.json", "second.json"], TestContext.Current.CancellationToken));
            Assert.Equal("evi import json: unexpected argument 'second.json'.", exception.Message);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }
    }
}
