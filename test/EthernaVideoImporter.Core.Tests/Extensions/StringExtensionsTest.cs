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

using System.IO;
using System.Linq;
using Xunit;

namespace Etherna.VideoImporter.Core.Extensions
{
    public class StringExtensionsTest
    {
        // Tests.
        [Fact]
        public void ToSafeFileName_KeepsAValidFileName()
        {
            // Action.
            var result = "My video - part 1 (2024).mp4".ToSafeFileName();

            // Assert.
            Assert.Equal("My video - part 1 (2024).mp4", result);
        }

        [Fact]
        public void ToSafeFileName_ReplacesEveryInvalidCharWithAnUnderscore()
        {
            // Setup.
            var invalidChars = Path.GetInvalidFileNameChars();
            var value = "a" + string.Concat(invalidChars.Select(c => $"{c}b"));

            // Action.
            var result = value.ToSafeFileName();

            // Assert.
            Assert.Equal("a" + string.Concat(invalidChars.Select(_ => "_b")), result);
            Assert.DoesNotContain(result, c => invalidChars.Contains(c));
        }

        [Fact]
        public void ToSafeFileName_ReplacesThePathSeparator()
        {
            // Action.
            var result = "season 1/episode 2".ToSafeFileName();

            // Assert.
            Assert.Equal("season 1_episode 2", result);
        }

        [Fact]
        public void ToSafeFileName_ReturnsAnEmptyStringFromAnEmptyOne()
        {
            // Action.
            var result = "".ToSafeFileName();

            // Assert.
            Assert.Equal("", result);
        }
    }
}
