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

using Etherna.VideoImporter.Core.Services;
using Moq;
using System.Text.Json;
using Xunit;

namespace Etherna.VideoImporter.Devcon.Models.Domain
{
    public sealed class DevconUnreadableFileVideoMetadataTest
    {
        // Tests.
        [Theory]
        [InlineData("devcon-1/track/talk.json")]
        [InlineData("devcon-1\\track\\talk.json")]
        public void Constructor_IdentifiesTheVideoByThePathOfItsFile(string devconFileRelativePath)
        {
            // Action.
            var metadata = new DevconUnreadableFileVideoMetadata(
                devconFileRelativePath,
                new JsonException(),
                Mock.Of<IVideoProvider>());

            // Assert.
            //the video published from the file is still recognized, by its current id and by the old one
            Assert.Equal("devcon-1/track/talk.json", metadata.SourceId);
            Assert.Equal(["devcon-1\\track\\talk.json"], metadata.SourceOldIds);
        }
    }
}
