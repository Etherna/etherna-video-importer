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

using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.VideoImporter.Utilities;
using System;
using System.Globalization;
using System.IO;

namespace Etherna.VideoImporter.Extensions
{
    internal static class UUriExtensions
    {
        // Methods.
        /// <summary>
        /// The state of a file, the same while the file is: the path, the size and the time it was last written of a
        /// local one. An online file says nothing more than its url, and a file on Swarm never changes at its address
        /// </summary>
        public static string ToFileState(this UUri fileUri)
        {
            ArgumentNullException.ThrowIfNull(fileUri);

            var absoluteUri = fileUri.ToAbsoluteUri();
            if (absoluteUri.UriKind != UUriKind.LocalAbsolute)
                return absoluteUri.ToUserString();

            var fileInfo = new FileInfo(absoluteUri.OriginalUri);
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{absoluteUri.OriginalUri}, {fileInfo.Length} byte, {fileInfo.LastWriteTimeUtc:O}");
        }

        /// <summary>
        /// The uri as the user writes it, which <see cref="FileUriParser"/> reads
        /// </summary>
        public static string ToUserString(this UUri fileUri)
        {
            ArgumentNullException.ThrowIfNull(fileUri);

            return fileUri is SwarmUUri ?
                FileUriParser.SwarmScheme + fileUri.OriginalUri :
                fileUri.OriginalUri;
        }
    }
}
