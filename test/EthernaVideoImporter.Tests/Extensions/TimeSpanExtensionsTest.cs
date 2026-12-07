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
using Xunit;

namespace Etherna.VideoImporter.Extensions
{
    public class TimeSpanExtensionsTest
    {
        // Tests.
        [Theory]
        [InlineData(0, 0, 0, 0, "00:00:00")]
        [InlineData(0, 2, 3, 4, "02:03:04")]
        [InlineData(0, 23, 59, 59, "23:59:59")]
        public void ToDurationString_WritesOnlyTheTimeOfLessThanADay(
            int days,
            int hours,
            int minutes,
            int seconds,
            string expected)
        {
            // Action.
            var result = new TimeSpan(days, hours, minutes, seconds).ToDurationString();

            // Assert.
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(1, 0, 0, 0, "1d 00:00:00")]
        [InlineData(1, 2, 3, 4, "1d 02:03:04")]
        [InlineData(12, 23, 59, 59, "12d 23:59:59")]
        public void ToDurationString_WritesTheDaysOfADayOrMore(
            int days,
            int hours,
            int minutes,
            int seconds,
            string expected)
        {
            // Action.
            var result = new TimeSpan(days, hours, minutes, seconds).ToDurationString();

            // Assert.
            Assert.Equal(expected, result);
        }
    }
}
