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
using Etherna.VideoImporter.Commands.Evi;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands
{
    public class EviCommandTest
    {
        // Fields.
        private readonly Mock<IAppVersionService> appVersionServiceMock = new();
        private readonly Mock<IImportLauncherService> importLauncherServiceMock = new();
        private readonly ImportOutcome importOutcome = new();
        private readonly Mock<IIoService> ioServiceMock = new();

        // Tests.
        [Fact]
        public void Description_DescribesTheProgram()
        {
            // Setup.
            var command = BuildCommand();

            // Assert.
            Assert.Equal("evi", command.Name);
            Assert.True(command.IsRootCommand);
            //the description is one line, the line of the program in its help
            Assert.Equal("Tool to import videos on Etherna from different sources", command.Description);
        }

        [Fact]
        public async Task RunAsync_ChecksTheNewVersionsOnceWithTheTokenOfTheRun()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = BuildCommand();

            // Action.
            await command.RunAsync(["import", "json", "list.json"], cancellationTokenSource.Token);

            // Assert.
            appVersionServiceMock.Verify(v => v.CheckNewVersionAsync(cancellationTokenSource.Token), Times.Once);
            Assert.False(importOutcome.IsStopped);
            VerifyImports(Times.Once());
        }

        [Theory]
        [InlineData("-i", "import", "json", "list.json")]
        [InlineData("--ignore-update", "import", "json", "list.json")]
        [InlineData("import", "json", "-i", "list.json")]
        public async Task RunAsync_DoesNotCheckTheNewVersionsWhenUpdatesAreIgnored(params string[] args)
        {
            // Setup.
            appVersionServiceMock.Setup(v => v.CheckNewVersionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var command = BuildCommand();

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            appVersionServiceMock.Verify(v => v.CheckNewVersionAsync(It.IsAny<CancellationToken>()), Times.Never);
            Assert.False(importOutcome.IsStopped);
            VerifyImports(Times.Once());
        }

        [Theory]
        [InlineData(1, "--dry", "import", "json", "list.json")]
        [InlineData(1, "import", "json", "--dry", "list.json")]
        [InlineData(0, "import", "json", "list.json")]
        public async Task RunAsync_PrintsThatTheRunIsDryOnlyInDryMode(int expectedPrints, params string[] args)
        {
            // Setup.
            var command = BuildCommand();

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            //a notice before the log, without the time stamp of its lines
            ioServiceMock.Verify(io => io.WriteLine("Dry Run", false), Times.Exactly(expectedPrints));
            ioServiceMock.Verify(io => io.WriteLine("Dry Run"), Times.Never);
        }

        [Theory]
        [InlineData]
        [InlineData("-h")]
        [InlineData("--help")]
        [InlineData("-i", "--help")]
        public async Task RunAsync_PrintsTheHelpWithItsCommandsAndOptions(params string[] args)
        {
            // Setup.
            var command = BuildCommand();

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            var help = ioServiceMock.GetWrittenData();
            Assert.Contains("Usage:  evi [OPTIONS] COMMAND", help);
            Assert.Contains("  import    Import videos on Etherna from a source", help);
            Assert.Contains("  -k, --api-key string ", help);
            Assert.Contains("      --dry ", help);
            Assert.Contains("Run 'evi COMMAND -h' or 'evi COMMAND --help' for more information on a command.", help);
            Assert.Contains("Program distributed under AGPLv3 license. Copyright since 2022 by Etherna SA.", help);
            Assert.Contains("You can find source code at: https://github.com/Etherna/etherna-video-importer", help);
            appVersionServiceMock.VerifyNoOtherCalls();
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_StopsOnANewRelease()
        {
            // Setup.
            appVersionServiceMock.Setup(v => v.CheckNewVersionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var command = BuildCommand();

            // Action.
            await command.RunAsync(["import", "json", "list.json"], TestContext.Current.CancellationToken);

            // Assert.
            //a script must not take the run for an import that completed
            Assert.True(importOutcome.IsStopped);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData("import", "json", "list.json")]
        [InlineData("-i", "import", "json", "list.json")]
        public async Task RunAsync_WritesTheRunningVersionWithoutTheTimeStamp(params string[] args)
        {
            // Setup.
            appVersionServiceMock.SetupGet(v => v.CurrentVersion).Returns(new Version(1, 2, 3, 4));
            var command = BuildCommand();

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            ioServiceMock.Verify(io => io.WriteLine("Etherna Video Importer (v1.2.3.4)", false), Times.Once);
        }

        // Helpers.
        private EviCommand BuildCommand() => EviCommandFactory.Create(
            ioServiceMock.Object,
            importLauncherServiceMock.Object,
            appVersionServiceMock.Object,
            importOutcome);

        private void VerifyImports(Times times) =>
            importLauncherServiceMock.Verify(
                s => s.LaunchAsync<JsonListVideoProvider, string>(
                    "list.json",
                    It.IsAny<EviCommandOptions>(),
                    It.IsAny<ImportCommandOptions>(),
                    It.IsAny<CancellationToken>()),
                times);
    }
}
