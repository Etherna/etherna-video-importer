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
using Etherna.SwarmSdk.Models;
using System;
using System.Globalization;

namespace Etherna.VideoImporter.Utilities
{
    /// <summary>
    /// Reads the uri of a file as the user writes it: a path, a url, or an address on Swarm
    /// (<c>bzz://REFERENCE[/PATH]</c>)
    /// </summary>
    internal static class FileUriParser
    {
        // Consts.
        public const string SwarmScheme = "bzz://";

        // Methods.
        /// <summary>
        /// Read the uri of a file
        /// </summary>
        /// <param name="fileUri">The uri, as the user writes it</param>
        /// <param name="baseDirectory">The directory, local or online, that a relative uri starts from. The current one
        /// when it is null</param>
        /// <returns>The absolute uri, null when it is on Swarm with an address that is not valid</returns>
        public static UUri? TryParse(string fileUri, string? baseDirectory = null)
        {
            ArgumentNullException.ThrowIfNull(fileUri);

            if (fileUri.StartsWith(SwarmScheme, StringComparison.OrdinalIgnoreCase))
                return SwarmAddress.TryParse(
                    fileUri[SwarmScheme.Length..],
                    CultureInfo.InvariantCulture,
                    out var swarmAddress) ?
                    new SwarmUUri(swarmAddress) :
                    null;

            //only with a base directory a relative uri can be online
            return new BasicUUri(fileUri).ToAbsoluteUri(
                baseDirectory is null ? UUriKind.Local | UUriKind.OnlineAbsolute : UUriKind.All,
                baseDirectory);
        }
    }
}
