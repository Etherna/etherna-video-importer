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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    public class YouTubeCommandTest
    {
        // Consts.
        private const string ChannelUrl = "https://www.youtube.com/@etherna";
        private const string VideoUrl = "https://youtu.be/dQw4w9WgXcQ";

        // Fields.
        private readonly Mock<IImportLauncherService> importLauncherServiceMock = new();

        // Tests.
        [Theory]
        [InlineData(false, "import", "youtube", VideoUrl, ChannelUrl)]
        [InlineData(true, "import", "youtube", "-m", VideoUrl, ChannelUrl)]
        [InlineData(true, "import", "youtube", VideoUrl, "-m", ChannelUrl)] //an option is never taken as a source
        public async Task RunAsync_ImportsTheVideosOfEverySource(bool expectedRemoveMissing, params string[] args)
        {
            // Setup.
            using var cancellationTokenSource = new CancellationTokenSource();
            var command = EviCommandFactory.Create(Mock.Of<IIoService>(), importLauncherServiceMock.Object);

            // Action.
            await command.RunAsync(args, cancellationTokenSource.Token);

            // Assert.
            importLauncherServiceMock.Verify(
                s => s.LaunchAsync<YouTubeVideoProvider, IEnumerable<string>>(
                    It.Is<IEnumerable<string>>(urls => urls.SequenceEqual(new[] { VideoUrl, ChannelUrl })),
                    It.IsNotNull<EviCommandOptions>(),
                    It.Is<ImportCommandOptions>(o => o.RemoveMissingVideosFromSource.IsFound == expectedRemoveMissing),
                    cancellationTokenSource.Token),
                Times.Once);
            importLauncherServiceMock.VerifyNoOtherCalls();
        }
    }
}
