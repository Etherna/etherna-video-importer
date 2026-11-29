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
    public class WorkingDirectoryTest
    {
        // Tests.
        [Fact]
        public void Constructor_UsesTheGivenPath()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var workingDirectory = new WorkingDirectory(tempDirectory.DirPath);

            // Assert.
            Assert.Equal(tempDirectory.DirPath, workingDirectory.DirPath);
        }

        [Fact]
        public void NewProjectDirectory_ReturnsANewDirectoryUnderTheWorkingOneAtEveryCall()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var workingDirectory = new WorkingDirectory(tempDirectory.DirPath);

            // Action.
            var firstProjectDirectory = workingDirectory.NewProjectDirectory();
            var secondProjectDirectory = workingDirectory.NewProjectDirectory();

            // Assert.
            Assert.Equal(tempDirectory.DirPath, Path.GetDirectoryName(firstProjectDirectory.DirPath));
            Assert.Equal(tempDirectory.DirPath, Path.GetDirectoryName(secondProjectDirectory.DirPath));
            Assert.NotEqual(firstProjectDirectory.DirPath, secondProjectDirectory.DirPath);
        }
    }
}
