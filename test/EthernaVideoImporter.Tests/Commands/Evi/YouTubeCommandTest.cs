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
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands.Evi
{
    public class YouTubeCommandTest
    {
        // Consts.
        private const string VideoUrl = "https://youtu.be/dQw4w9WgXcQ";

        // Fields.
        private readonly Mock<IEthernaVideoImporter> importerMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly YouTubeVideoProvider videoProvider = EviCommandFactory.BuildYouTubeVideoProvider();

        // Tests.
        [Fact]
        public async Task RunAsync_AppliesAnOptionAmongTheSources()
        {
            // Setup.
            var command = EviCommandFactory.Create(
                ioServiceMock.Object, importerMock.Object, youTubeVideoProvider: videoProvider);

            // Action.
            await command.RunAsync(
                ["youtube", VideoUrl, "-m", "https://www.youtube.com/@etherna"],
                TestContext.Current.CancellationToken);

            // Assert.
            //an option is never taken as a source
            importerMock.Verify(
                i => i.RunAsync(
                    videoProvider,
                    It.Is<IEnumerable<string>>(uris => uris.SequenceEqual(new[] { VideoUrl, "https://www.youtube.com/@etherna" })),
                    false, true, false, false, false, false, false,
                    It.IsAny<CancellationToken>()),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RunAsync_GivesTheCancellationTokenOfTheRunToTheImporter()
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = EviCommandFactory.Create(
                ioServiceMock.Object, importerMock.Object, youTubeVideoProvider: videoProvider);

            // Action.
            await command.RunAsync(["youtube", VideoUrl], cancellationTokenSource.Token);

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
        public async Task RunAsync_ImportsTheVideosOfEverySource()
        {
            // Setup.
            var command = EviCommandFactory.Create(
                ioServiceMock.Object, importerMock.Object, youTubeVideoProvider: videoProvider);

            // Action.
            await command.RunAsync(["youtube", "--force", VideoUrl, "https://www.youtube.com/@etherna"], TestContext.Current.CancellationToken);

            // Assert.
            importerMock.Verify(
                i => i.RunAsync(
                    videoProvider,
                    It.Is<IEnumerable<string>>(uris => uris.SequenceEqual(new[] { VideoUrl, "https://www.youtube.com/@etherna" })),
                    false, false, true, false, false, false, false,
                    It.IsAny<CancellationToken>()),
                Times.Once);
            importerMock.VerifyNoOtherCalls();
        }
    }
}
