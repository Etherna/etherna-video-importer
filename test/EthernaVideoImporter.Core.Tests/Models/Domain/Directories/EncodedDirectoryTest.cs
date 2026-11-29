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

using System.IO;
using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain.Directories
{
    public class EncodedDirectoryTest
    {
        // Tests.
        [Fact]
        public void Constructor_BuildsTheEncodedDirectoryTree()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var encodedDirectory = new EncodedDirectory(tempDirectory.DirPath);

            // Assert.
            var encodedPath = Path.Combine(tempDirectory.DirPath, "encoded");
            Assert.Equal(encodedPath, encodedDirectory.DirPath);
            Assert.Equal(Path.Combine(encodedPath, "subs"), encodedDirectory.SubtitlesDir.DirPath);
            Assert.Equal(Path.Combine(encodedPath, "thumb"), encodedDirectory.ThumbnailDir.DirPath);
            Assert.Equal(Path.Combine(encodedPath, "video"), encodedDirectory.VideoDir.DirPath);
        }

        [Fact]
        public void Constructor_DoesNotCreateAnyDirectory()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var encodedDirectory = new EncodedDirectory(tempDirectory.DirPath);

            // Assert.
            Assert.False(encodedDirectory.Exists());
            Assert.False(encodedDirectory.SubtitlesDir.Exists());
            Assert.False(encodedDirectory.ThumbnailDir.Exists());
            Assert.False(encodedDirectory.VideoDir.Exists());
        }
    }
}
