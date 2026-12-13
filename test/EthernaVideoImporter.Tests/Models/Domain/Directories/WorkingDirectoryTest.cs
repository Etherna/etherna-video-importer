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

using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Services;
using Moq;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Etherna.VideoImporter.Models.Domain.Directories
{
    public class WorkingDirectoryTest
    {
        // Tests.
        [Theory]
        [InlineData("/xdg/cache", "/xdg/cache")]
        [InlineData("xdg/cache", null)] //not absolute: ignored
        [InlineData("", null)]
        [InlineData(null, null)]
        public void BuildDefaultDirPath_IsInTheXdgCacheDirectoryOnLinux(
            string? xdgCacheHome,
            string? expectedCacheDirPath)
        {
            Assert.SkipUnless(OperatingSystem.IsLinux(), "The XDG base directories are the ones of Linux");

            // Action.
            var dirPath = WorkingDirectory.BuildDefaultDirPath(
                name => name == "XDG_CACHE_HOME" ? xdgCacheHome : null);

            // Assert.
            //without its own cache directory, the user has the one in the home
            Assert.Equal(
                Path.Combine(
                    expectedCacheDirPath ?? Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".cache"),
                    "etherna-video"),
                dirPath);
        }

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
        public void GetAllProjectDirectories_GivesNoneWithoutTheDirectoryOfTheVideos()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var workingDirectory = new WorkingDirectory(tempDirectory.GetPath("missing"));

            // Assert.
            Assert.Empty(workingDirectory.GetAllProjectDirectories());
        }

        [Fact]
        public void GetAllProjectDirectories_GivesTheDirectoriesOfTheVideos()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var workingDirectory = new WorkingDirectory(tempDirectory.DirPath);
            workingDirectory.GetProjectDirectory("video-1").CreateDirectory();
            workingDirectory.GetProjectDirectory("video-2").CreateDirectory();
            Directory.CreateDirectory(Path.Combine(tempDirectory.DirPath, "not-a-video"));

            // Action.
            var projectDirectories = workingDirectory.GetAllProjectDirectories();

            // Assert.
            Assert.Equal(
                ["video-1", "video-2"],
                projectDirectories.Select(d => Path.GetFileName(d.DirPath)).Order());
        }

        [Fact]
        public void GetProjectDirectory_GivesTheSameDirectoryOfAVideoAtEveryRun()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var workingDirectory = new WorkingDirectory(tempDirectory.DirPath);
            var hasher = new Hasher();
            var youTubeProvider = Mock.Of<IVideoProvider>(p => p.SourceName == "youtube");
            var jsonProvider = Mock.Of<IVideoProvider>(p => p.SourceName == "json");

            // Action.
            var projectDirectory = workingDirectory.GetProjectDirectory(
                new TestVideoMetadata(youTubeProvider, "id/1"), hasher);

            // Assert.
            //under the directory of the videos, named after the source of the video and the hash of its id
            Assert.Equal(Path.Combine(tempDirectory.DirPath, "videos"), Path.GetDirectoryName(projectDirectory.DirPath));
            Assert.Equal(
                $"youtube-{hasher.ComputeHash("id/1").ToHex()}",
                Path.GetFileName(projectDirectory.DirPath));
            Assert.Equal(
                projectDirectory.DirPath,
                workingDirectory.GetProjectDirectory(new TestVideoMetadata(youTubeProvider, "id/1"), hasher).DirPath);
            Assert.NotEqual(
                projectDirectory.DirPath,
                workingDirectory.GetProjectDirectory(new TestVideoMetadata(youTubeProvider, "id/2"), hasher).DirPath);
            Assert.NotEqual(
                projectDirectory.DirPath,
                workingDirectory.GetProjectDirectory(new TestVideoMetadata(jsonProvider, "id/1"), hasher).DirPath);
        }
    }
}
