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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Etherna.VideoImporter.Models.Domain.Directories
{
    internal class WorkingDirectory(string dirPath)
        : DirectoryBase(dirPath)
    {
        // Consts.
        /// <summary>
        /// The name of the default working directory, in the cache directory of the user
        /// </summary>
        public const string DefaultDirName = "etherna-video";

        /// <summary>
        /// How long the directory of a video is kept since a run took it the last time
        /// </summary>
        public static readonly TimeSpan ProjectDirectoryLifetime = TimeSpan.FromDays(7);

        public const string VideosDirName = "videos";

        // Properties.
        /// <summary>
        /// The directory holding the directory of every video
        /// </summary>
        public string VideosDirPath => Path.Combine(DirPath, VideosDirName);

        // Static methods.
        /// <summary>
        /// Build the path of the default working directory, in the cache directory of the user: on Linux the one of
        /// the XDG base directories, on macOS the one of the user's library, on Windows the local application data.
        /// A user without that directory works in the temporary one
        /// </summary>
        /// <param name="getEnvironmentVariable">Reads a variable of the environment, null when it isn't set</param>
        public static string BuildDefaultDirPath(Func<string, string?> getEnvironmentVariable)
        {
            ArgumentNullException.ThrowIfNull(getEnvironmentVariable);

            string cacheDirPath;
            if (OperatingSystem.IsWindows())
                cacheDirPath = Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolderOption.DoNotVerify);
            else
            {
                var homeDirPath = Environment.GetFolderPath(
                    Environment.SpecialFolder.UserProfile,
                    Environment.SpecialFolderOption.DoNotVerify);

                //the XDG base directories ignore a path that is not absolute
                var xdgCacheHome = getEnvironmentVariable("XDG_CACHE_HOME");
                cacheDirPath = OperatingSystem.IsMacOS() ? Path.Combine(homeDirPath, "Library", "Caches") :
                    xdgCacheHome is not null && Path.IsPathFullyQualified(xdgCacheHome) ? xdgCacheHome :
                    Path.Combine(homeDirPath, ".cache");
            }

            //without a home or a local application data directory, the path would be relative to the current one
            if (!Path.IsPathFullyQualified(cacheDirPath))
                cacheDirPath = Path.GetTempPath();

            return Path.Combine(cacheDirPath, DefaultDirName);
        }

        // Methods.
        /// <summary>
        /// The directories of the videos that a run left
        /// </summary>
        public IEnumerable<ProjectDirectory> GetAllProjectDirectories() =>
            Directory.Exists(VideosDirPath) ?
                Directory.EnumerateDirectories(VideosDirPath).Select(path => GetProjectDirectory(Path.GetFileName(path))) :
                [];

        public ProjectDirectory GetProjectDirectory(string dirName) => new(VideosDirPath, dirName);

        /// <summary>
        /// The directory of a video, the same at every run
        /// </summary>
        public ProjectDirectory GetProjectDirectory(VideoMetadataBase videoMetadata, Hasher hasher)
        {
            ArgumentNullException.ThrowIfNull(hasher);
            ArgumentNullException.ThrowIfNull(videoMetadata);

            return GetProjectDirectory($"{videoMetadata.SourceName}-{hasher.ComputeHash(videoMetadata.SourceId).ToHex()}");
        }
    }
}
