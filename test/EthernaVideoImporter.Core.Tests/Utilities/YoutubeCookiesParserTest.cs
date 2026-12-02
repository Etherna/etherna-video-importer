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
using Xunit;

namespace Etherna.VideoImporter.Core.Utilities
{
    public sealed class YoutubeCookiesParserTest : IDisposable
    {
        // Fields.
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void Parse_ReadsTheCookiesDividedBySemicolons()
        {
            // Action.
            var cookies = YoutubeCookiesParser.Parse("first=1; second=a=b");

            // Assert.
            //the value of a cookie can have an equal sign of its own
            Assert.Equal(["first", "second"], cookies.Select(c => c.Name));
            Assert.Equal(["1", "a=b"], cookies.Select(c => c.Value));
            Assert.All(cookies, c => Assert.Equal("youtube.com", c.Domain));
        }

        [Theory]
        [InlineData("without-value", "without-value")]
        [InlineData("first=1; without-value", "without-value")]
        [InlineData("first=1;", "")]
        public void Parse_ThrowsWithACookieWithoutValue(string cookies, string invalidCookie)
        {
            // Assert.
            var exception = Assert.Throws<ArgumentException>(() => YoutubeCookiesParser.Parse(cookies));
            Assert.Equal($"Invalid cookie {invalidCookie}", exception.Message);
        }

        [Fact]
        public void ParseFile_ReadsTheCookiesOfTheFile()
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("cookies.txt");
            File.WriteAllText(cookiesFilePath, "first=1; second=2\n");

            // Action.
            var cookies = YoutubeCookiesParser.ParseFile(cookiesFilePath);

            // Assert.
            Assert.Equal(["first", "second"], cookies.Select(c => c.Name));
            Assert.Equal(["1", "2"], cookies.Select(c => c.Value));
        }

        [Fact]
        public void ParseFile_ThrowsWhenTheFileDoesNotExist()
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("missing.txt");

            // Assert.
            var exception = Assert.Throws<ArgumentException>(() => YoutubeCookiesParser.ParseFile(cookiesFilePath));
            Assert.Equal($"Not found the YouTube cookies file {cookiesFilePath}", exception.Message);
        }
    }
}
