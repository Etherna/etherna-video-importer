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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using Moq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    public class FileCommandTest
    {
        // Fields.
        private readonly Mock<IImportLauncherService> importLauncherServiceMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();

        // Tests.
        [Theory]
        [InlineData("import", "file", "--title", "My title", "--description", "My description", "--thumbnail", "thumbnail.jpg", "path/to/video.mp4")]
        [InlineData("import", "file", "path/to/video.mp4", "--title", "My title", "--description", "My description", "--thumbnail", "thumbnail.jpg")]
        public async Task RunAsync_ImportsTheFileWithItsOptionsWhereverTheyAreGiven(params string[] args)
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(args, TestContext.Current.CancellationToken);

            // Assert.
            VerifyImport(
                new FileVideoSource("path/to/video.mp4", "My title", "My description", "thumbnail.jpg"),
                TestContext.Current.CancellationToken);
        }

        [Fact]
        public async Task RunAsync_ImportsTheFileWithoutOptions()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(["import", "file", "path/to/video.mp4"], cancellationTokenSource.Token);

            // Assert.
            VerifyImport(new FileVideoSource("path/to/video.mp4"), cancellationTokenSource.Token);
        }

        [Fact]
        public async Task RunAsync_ThrowsWithMoreThanOneFile()
        {
            // Setup.
            var command = EviCommandFactory.Create(ioServiceMock.Object, importLauncherServiceMock.Object);

            // Assert.
            var exception = await Assert.ThrowsAsync<CommandLineException>(
                () => command.RunAsync(["import", "file", "first.mp4", "second.mp4"], TestContext.Current.CancellationToken));
            Assert.Equal("evi import file: unexpected argument 'second.mp4'.", exception.Message);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }

        // Helpers.
        private void VerifyImport(FileVideoSource expectedSource, CancellationToken expectedCancellationToken)
        {
            importLauncherServiceMock.Verify(
                s => s.LaunchAsync<FileVideoProvider, FileVideoSource>(
                    expectedSource,
                    It.IsNotNull<EviCommandOptions>(),
                    It.IsNotNull<ImportCommandOptions>(),
                    expectedCancellationToken),
                Times.Once);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }
    }
}
