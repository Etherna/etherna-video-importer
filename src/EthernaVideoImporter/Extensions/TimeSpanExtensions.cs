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
using System.Globalization;

namespace Etherna.VideoImporter.Extensions
{
    internal static class TimeSpanExtensions
    {
        /// <summary>
        /// Write a duration with its hours, minutes and seconds, after its days when it lasts a day or more:
        /// "02:03:04", "1d 02:03:04"
        /// </summary>
        /// <param name="duration">The duration</param>
        /// <returns>The written duration</returns>
        public static string ToDurationString(this TimeSpan duration) =>
            duration.ToString(
                duration.Days == 0 ? @"hh\:mm\:ss" : @"d'd 'hh\:mm\:ss",
                CultureInfo.InvariantCulture);
    }
}
