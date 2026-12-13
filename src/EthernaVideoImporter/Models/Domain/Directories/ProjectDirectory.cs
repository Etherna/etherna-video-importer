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
using System.Linq;

namespace Etherna.VideoImporter.Models.Domain.Directories
{
    /// <summary>
    /// The directory of the work on a video: it is the same at every run, which reuses what a run before left in it
    /// </summary>
    internal class ProjectDirectory : DirectoryBase
    {
        // Consts.
        public const string LockFileName = ".lock";

        // Constructor.
        public ProjectDirectory(string parentDirPath, string dirName)
            : base(parentDirPath, dirName)
        {
            ChunksDirectory = new(DirPath);
            EncodedDirectory = new(DirPath);
        }

        // Properties.
        public ChunksDirectory ChunksDirectory { get; }
        public EncodedDirectory EncodedDirectory { get; }

        // Methods.
        /// <summary>
        /// Whether the directory holds some work, beside its lock
        /// </summary>
        public bool HoldsWork() =>
            Exists() &&
            Directory.EnumerateFileSystemEntries(DirPath).Any(path => Path.GetFileName(path) != LockFileName);

        /// <summary>
        /// Take the directory for a run, creating it when it doesn't exist: no other run can take it until the lock
        /// is disposed
        /// </summary>
        /// <returns>The lock of the directory</returns>
        /// <exception cref="IOException">The directory is taken by another run</exception>
        public IDisposable Lock()
        {
            CreateDirectory();
            return new FileStream(
                Path.Combine(DirPath, LockFileName),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
        }
    }
}
