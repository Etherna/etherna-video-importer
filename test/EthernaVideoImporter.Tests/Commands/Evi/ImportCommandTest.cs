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
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands.Evi
{
    public class ImportCommandTest
    {
        // Fields.
        private readonly Mock<IImportLauncherService> importLauncherServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();

        // Tests.
        [Theory]
        [InlineData("import")]
        [InlineData("import", "--help")]
        public async Task RunAsync_PrintsTheHelpWithItsSourcesAndOptions(params string[] args)
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            var help = ioServiceMock.GetWrittenData();
            Assert.Contains("Usage:  evi import [OPTIONS] COMMAND", help);
            Assert.Contains("  directory    Import every video file of a local directory", help);
            Assert.Contains("  file         Import a video file", help);
            Assert.Contains("  json         Import from json video list", help);
            Assert.Contains("  youtube      Import from multiple YouTube links.", help);
            Assert.Contains("  -t, --ttl int32 ", help);
            Assert.Contains("--ttl has min value 2.", help);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_RefusesItsOptionsBeforeIt()
        {
            // Setup.
            //they are of the import alone: another command doesn't take them
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(
                () => command.RunAsync(["--force", "import", "json", "list.json"], TestContext.Current.CancellationToken));
            Assert.Equal("evi: '--force' is not a valid option.", exception.Message);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }
    }
}
