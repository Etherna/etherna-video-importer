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

namespace Etherna.VideoImporter.Models.Domain.Directories
{
    public class DirectoryBaseTest
    {
        // Classes.
        private sealed class TestDirectory : DirectoryBase
        {
            public TestDirectory(string dirPath)
                : base(dirPath)
            { }

            public TestDirectory(string parentDirPath, string dirName)
                : base(parentDirPath, dirName)
            { }
        }

        // Tests.
        [Fact]
        public void Constructor_CombinesTheParentPathWithTheDirectoryName()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var directory = new TestDirectory(tempDirectory.DirPath, "child");

            // Assert.
            Assert.Equal(Path.Combine(tempDirectory.DirPath, "child"), directory.DirPath);
        }

        [Fact]
        public void Constructor_DoesNotCreateTheDirectory()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();

            // Action.
            var directory = new TestDirectory(tempDirectory.GetPath("child"));

            // Assert.
            Assert.False(directory.Exists());
            Assert.False(Directory.Exists(directory.DirPath));
        }

        [Fact]
        public void CreateDirectory_CreatesTheDirectoryWithItsMissingParents()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var directory = new TestDirectory(tempDirectory.GetPath("parent", "child"));

            // Action.
            var directoryInfo = directory.CreateDirectory();

            // Assert.
            Assert.True(directory.Exists());
            Assert.True(Directory.Exists(directory.DirPath));
            Assert.Equal(directory.DirPath, directoryInfo.FullName);
        }

        [Fact]
        public void CreateDirectory_KeepsTheContentOfAnExistingDirectory()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var directory = new TestDirectory(tempDirectory.GetPath("child"));
            directory.CreateDirectory();
            var filePath = Path.Combine(directory.DirPath, "file.txt");
            File.WriteAllText(filePath, "content");

            // Action.
            directory.CreateDirectory();

            // Assert.
            Assert.Equal("content", File.ReadAllText(filePath));
        }

        [Fact]
        public void CreateEmptyDirectory_CreatesTheDirectoryWithoutWhatItHeld()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var directory = new TestDirectory(tempDirectory.GetPath("child"));
            directory.CreateDirectory();
            Directory.CreateDirectory(Path.Combine(directory.DirPath, "nested"));
            File.WriteAllText(Path.Combine(directory.DirPath, "file.txt"), "content");
            var missingDirectory = new TestDirectory(tempDirectory.GetPath("missing"));

            // Action.
            directory.CreateEmptyDirectory();
            missingDirectory.CreateEmptyDirectory();

            // Assert.
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory.DirPath));
            Assert.True(missingDirectory.Exists());
        }

        [Fact]
        public void Delete_RemovesTheDirectoryWithItsContent()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var directory = new TestDirectory(tempDirectory.GetPath("child"));
            directory.CreateDirectory();
            Directory.CreateDirectory(Path.Combine(directory.DirPath, "nested"));
            File.WriteAllText(Path.Combine(directory.DirPath, "nested", "file.txt"), "content");

            // Action.
            directory.Delete();

            // Assert.
            Assert.False(directory.Exists());
            Assert.False(Directory.Exists(directory.DirPath));
        }

        [Fact]
        public void Delete_ThrowsWhenTheDirectoryDoesNotExist()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var directory = new TestDirectory(tempDirectory.GetPath("missing"));

            // Assert.
            Assert.Throws<DirectoryNotFoundException>(directory.Delete);
        }
    }
}
