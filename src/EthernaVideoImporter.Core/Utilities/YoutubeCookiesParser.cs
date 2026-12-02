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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;

namespace Etherna.VideoImporter.Core.Utilities
{
    /// <summary>
    /// Reads the cookies to send with the YouTube requests, written as "name=value" and divided by ';'
    /// </summary>
    public static class YoutubeCookiesParser
    {
        // Methods.
        /// <exception cref="ArgumentException">A cookie has no value. The message is meant for the user</exception>
        public static IReadOnlyList<Cookie> Parse(string cookies)
        {
            ArgumentNullException.ThrowIfNull(cookies);

            return cookies.Split(';').Select(c =>
            {
                var cStr = c.Trim();
                var eqIndex = cStr.IndexOf('=', StringComparison.Ordinal);
                if (eqIndex < 0)
                    throw new ArgumentException($"Invalid cookie {cStr}");

                return new Cookie(cStr[..eqIndex], cStr[(eqIndex + 1)..])
                {
                    Domain = "youtube.com"
                };
            }).ToArray();
        }

        /// <exception cref="ArgumentException">The file doesn't exist, or one of its cookies has no value.
        /// The message is meant for the user</exception>
        public static IReadOnlyList<Cookie> ParseFile(string cookiesFilePath)
        {
            if (!File.Exists(cookiesFilePath))
                throw new ArgumentException($"Not found the YouTube cookies file {cookiesFilePath}");

            return Parse(File.ReadAllText(cookiesFilePath));
        }
    }
}
