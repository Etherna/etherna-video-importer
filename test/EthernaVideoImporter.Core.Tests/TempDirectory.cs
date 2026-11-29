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

namespace Etherna.VideoImporter.Core
{
    /// <summary>
    /// A directory created under the system temp path, deleted with its content when disposed
    /// </summary>
    public sealed class TempDirectory : IDisposable
    {
        // Constructor.
        public TempDirectory()
        {
            DirPath = Path.Combine(Path.GetTempPath(), "etherna-importer-tests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(DirPath);
        }

        // Properties.
        public string DirPath { get; }

        // Methods.
        public void Dispose()
        {
            if (Directory.Exists(DirPath))
                Directory.Delete(DirPath, true);
        }

        public string GetPath(params string[] relativePathSegments) =>
            Path.Combine([DirPath, .. relativePathSegments]);
    }
}
