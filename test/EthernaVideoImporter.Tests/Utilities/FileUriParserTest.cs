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
using Etherna.VideoImporter.Extensions;
using System.IO;
using Xunit;

namespace Etherna.VideoImporter.Utilities
{
    public class FileUriParserTest
    {
        // Consts.
        private const string Reference = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        // Tests.
        [Theory]
        [InlineData("bzz://" + Reference, "bzz://" + Reference + "/")]
        [InlineData("bzz://" + Reference + "/", "bzz://" + Reference + "/")]
        [InlineData("BZZ://" + Reference + "/videos/my video.mp4", "bzz://" + Reference + "/videos/my video.mp4")]
        [InlineData("bzz://" + Reference + Reference + "/video.mp4", "bzz://" + Reference + Reference + "/video.mp4")]
        public void TryParse_ReadsAnAddressOnSwarm(string fileUri, string expectedUri)
        {
            // Action.
            //also from a base directory: the address is absolute
            var uris = new[] { FileUriParser.TryParse(fileUri), FileUriParser.TryParse(fileUri, "https://example.com/") };

            // Assert.
            //the two ways to write the root of a reference are the same file
            Assert.All(uris, uri => Assert.Equal(expectedUri, Assert.IsType<SwarmUUri>(uri).ToUserString()));
        }

        [Theory]
        [InlineData("https://example.com/video.mp4", null, "https://example.com/video.mp4")]
        [InlineData("video.mp4", "https://example.com/videos/", "https://example.com/videos/video.mp4")]
        public void TryParse_ReadsAUrl(string fileUri, string? baseDirectory, string expectedUri)
        {
            // Action.
            var uri = FileUriParser.TryParse(fileUri, baseDirectory);

            // Assert.
            Assert.Equal(expectedUri, Assert.IsType<BasicUUri>(uri).ToUserString());
            Assert.Equal(UUriKind.OnlineAbsolute, uri.UriKind);
        }

        [Fact]
        public void TryParse_ResolvesAPathAgainstTheBaseDirectoryOrElseTheCurrentOne()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var absolutePath = tempDirectory.GetPath("video.mp4");

            // Assert.
            Assert.Equal(absolutePath, FileUriParser.TryParse("video.mp4", tempDirectory.DirPath)?.OriginalUri);
            Assert.Equal(absolutePath, FileUriParser.TryParse(absolutePath)?.OriginalUri);
            Assert.Equal(Path.GetFullPath("video.mp4"), FileUriParser.TryParse("video.mp4")?.OriginalUri);
            Assert.Equal(Path.GetFullPath("video.mp4"), FileUriParser.TryParse("./videos/../video.mp4")?.OriginalUri);
        }

        [Theory]
        [InlineData("bzz://")]
        [InlineData("bzz://video.mp4")]
        [InlineData("bzz://0123/video.mp4")]
        public void TryParse_ReturnsNullWithAnAddressOnSwarmThatIsNotValid(string fileUri) =>
            Assert.Null(FileUriParser.TryParse(fileUri));
    }
}
