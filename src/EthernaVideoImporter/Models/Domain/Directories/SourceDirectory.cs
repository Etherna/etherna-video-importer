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

namespace Etherna.VideoImporter.Models.Domain.Directories
{
    /// <summary>
    /// What the importer writes to encode a video: the files it downloads, and the frame it extracts for the
    /// thumbnail. A file of the user is never here
    /// </summary>
    internal class SourceDirectory(string parentDirPath)
        : DirectoryBase(parentDirPath, DirName)
    {
        public const string DirName = "source";
    }
}
