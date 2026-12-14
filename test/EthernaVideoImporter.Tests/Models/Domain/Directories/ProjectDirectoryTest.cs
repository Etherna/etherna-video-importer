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
using System.Linq;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain.Directories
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
            var projectDirectory = new ProjectDirectory(tempDirectory.DirPath, "video");

            // Assert.
            Assert.Equal(Path.Combine(tempDirectory.DirPath, "video"), projectDirectory.DirPath);
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "chunks"),
                projectDirectory.ChunksDirectory.DirPath);
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "chunks", "content"),
                projectDirectory.ChunksDirectory.ContentDir.DirPath);
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "chunks", "manifest"),
                projectDirectory.ChunksDirectory.ManifestDir.DirPath);
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "encoded"),
                projectDirectory.EncodedDirectory.DirPath);
            Assert.Equal(
                Path.Combine(projectDirectory.DirPath, "source"),
                projectDirectory.SourceDirectory.DirPath);
            Assert.False(projectDirectory.Exists());
        }

        [Fact]
        public void DeleteWork_LeavesOnlyTheLock()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var projectDirectory = new ProjectDirectory(tempDirectory.DirPath, "video");
            using var directoryLock = projectDirectory.Lock();
            projectDirectory.DeleteWork(); //with nothing to delete
            projectDirectory.SourceDirectory.CreateDirectory();
            projectDirectory.EncodedDirectory.VideoDir.CreateDirectory();
            projectDirectory.ChunksDirectory.ContentDir.CreateDirectory();
            File.WriteAllText(projectDirectory.DownloadReceiptPath, "receipt");

            // Action.
            projectDirectory.DeleteWork();

            // Assert.
            Assert.Equal(
                [ProjectDirectory.LockFileName],
                Directory.EnumerateFileSystemEntries(projectDirectory.DirPath).Select(path => Path.GetFileName(path)));
        }

        [Fact]
        public void HoldsWork_IsTrueOnlyWithSomethingBesideTheLock()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var projectDirectory = new ProjectDirectory(tempDirectory.DirPath, "video");

            // Assert.
            Assert.False(projectDirectory.HoldsWork());
            using (projectDirectory.Lock())
                Assert.False(projectDirectory.HoldsWork());
            projectDirectory.EncodedDirectory.CreateDirectory();
            Assert.True(projectDirectory.HoldsWork());
        }

        [Fact]
        public void Lock_TakesTheDirectoryForOneRunAtATime()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var projectDirectory = new ProjectDirectory(tempDirectory.DirPath, "video");

            // Action.
            var projectDirectoryLock = projectDirectory.Lock();

            // Assert.
            //the directory is created, and taken until its lock is disposed
            Assert.True(projectDirectory.Exists());
            Assert.Throws<IOException>(() => new ProjectDirectory(tempDirectory.DirPath, "video").Lock());
            projectDirectoryLock.Dispose();
            projectDirectory.Lock().Dispose();
        }
    }
}
