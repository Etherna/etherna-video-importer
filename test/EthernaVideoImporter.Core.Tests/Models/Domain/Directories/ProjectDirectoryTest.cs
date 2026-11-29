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

using System;
using System.IO;
using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain.Directories
{
    public class ProjectDirectoryTest
    {
        // Tests.
        [Fact]
        public void Constructor_BuildsTheProjectDirectoryTree()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var projectDirectory = new ProjectDirectory(tempDirectory.DirPath);

            // Assert.
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "chunks"),
                projectDirectory.ChunksDirectory.DirPath);
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "encoded"),
                projectDirectory.EncodedDirectory.DirPath);
        }

        [Fact]
        public void Constructor_NamesTheDirectoryWithANewGuidUnderTheParent()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var projectDirectory = new ProjectDirectory(tempDirectory.DirPath);

            // Assert.
            Assert.Equal(tempDirectory.DirPath, Path.GetDirectoryName(projectDirectory.DirPath));
            Assert.True(Guid.TryParse(Path.GetFileName(projectDirectory.DirPath), out _));
            Assert.False(projectDirectory.Exists());
        }

        [Fact]
        public void Constructor_UsesADifferentDirectoryForEveryProject()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var firstProjectDirectory = new ProjectDirectory(tempDirectory.DirPath);
            var secondProjectDirectory = new ProjectDirectory(tempDirectory.DirPath);

            // Assert.
            Assert.NotEqual(firstProjectDirectory.DirPath, secondProjectDirectory.DirPath);
        }
    }
}
