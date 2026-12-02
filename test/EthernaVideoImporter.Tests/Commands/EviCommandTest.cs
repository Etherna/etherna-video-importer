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
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IIoService = Etherna.CliHelper.Services.IIoService;

namespace Etherna.VideoImporter.Commands
{
    public class EviCommandTest
    {
        // Fields.
        private readonly Mock<IEthernaVideoImporter> importerMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();

        // Tests.
        [Fact]
        public void Description_DescribesTheProgram()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object);

            // Assert.
            Assert.Equal("evi", command.Name);
            Assert.True(command.IsRootCommand);
            Assert.StartsWith(
                "Tool to import videos on Etherna from different sources.",
                command.Description,
                StringComparison.Ordinal);
            Assert.Contains("https://github.com/Etherna/etherna-video-importer", command.Description);
        }

        [Theory]
        [InlineData(1, "--dry", "json", "list.json")]
        [InlineData(1, "json", "--dry", "list.json")]
        [InlineData(0, "json", "list.json")]
        public async Task RunAsync_PrintsThatTheRunIsDryOnlyInDryMode(int expectedPrints, params string[] args)
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object);

            // Action.
            await command.RunAsync(args);

            // Assert.
            ioServiceMock.Verify(io => io.WriteLine("Dry Run"), Times.Exactly(expectedPrints));
        }

        [Theory]
        [InlineData]
        [InlineData("-h")]
        [InlineData("--help")]
        [InlineData("-i", "--help")]
        public async Task RunAsync_PrintsTheHelpWithItsCommandsAndOptions(params string[] args)
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object);

            // Action.
            await command.RunAsync(args);

            // Assert.
            ioServiceMock.Verify(
                io => io.Write(It.Is<string?>(help =>
                    help != null &&
                    help.Contains("Usage:  evi [OPTIONS] COMMAND") &&
                    help.Contains("  json       Import from json video list") &&
                    help.Contains("  youtube    Import from multiple YouTube links.") &&
                    help.Contains("  -k, --api-key string ") &&
                    help.Contains("      --dry ") &&
                    help.Contains("  -t, --ttl int32 ") &&
                    help.Contains("--ttl has min value 2.") &&
                    help.Contains("Run 'evi COMMAND -h' or 'evi COMMAND --help' for more information on a command."))),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(typeof(JsonListVideoProvider), "json", "list.json")]
        [InlineData(typeof(JsonListVideoProvider), "--force", "-m", "json", "list.json")]
        [InlineData(typeof(JsonListVideoProvider), "json", "--force", "-m", "list.json")]
        [InlineData(typeof(YouTubeVideoProvider), "youtube", "https://youtu.be/dQw4w9WgXcQ")]
        public async Task RunAsync_RunsTheSubCommand(Type expectedVideoProviderType, params string[] args)
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importerMock.Object);

            // Action.
            await command.RunAsync(args);

            // Assert.
            importerMock.Verify(
                i => i.RunAsync(
                    It.Is<IVideoProvider>(p => p.GetType() == expectedVideoProviderType),
                    It.IsAny<IEnumerable<string>>(),
                    It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(),
                    It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }
}
