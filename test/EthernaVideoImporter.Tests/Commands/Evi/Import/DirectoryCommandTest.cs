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
using Etherna.VideoImporter.Services;
using Moq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    public class DirectoryCommandTest
    {
        // Fields.
        private readonly Mock<IImportLauncherService> importLauncherServiceMock = new();

        // Tests.
        [Fact]
        public async Task RunAsync_ImportsTheDirectory()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = EviCommandFactory.Create(Mock.Of<IIoService>(), importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(
                ["--dry", "import", "directory", "path/to/videos", "-m"],
                cancellationTokenSource.Token);

            // Assert.
            importLauncherServiceMock.Verify(
                s => s.LaunchAsync<DirectoryVideoProvider, string>(
                    "path/to/videos",
                    It.Is<EviCommandOptions>(o => o.IsDryRun.IsFound),
                    It.Is<ImportCommandOptions>(o => o.RemoveMissingVideosFromSource.IsFound),
                    cancellationTokenSource.Token),
                Times.Once);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }
    }
}
