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
using System;
using System.IO;
using Xunit;

namespace Etherna.VideoImporter.Extensions
{
    public class UUriExtensionsTest
    {
        // Tests.
        [Fact]
        public void ToFileState_IsTheUrlOfAnOnlineFile()
        {
            // Assert.
            Assert.Equal(
                "https://example.com/thumbnail.png",
                new BasicUUri("https://example.com/thumbnail.png", UUriKind.OnlineAbsolute).ToFileState());
        }

        [Fact]
        public void ToFileState_HoldsThePathTheSizeAndTheLastWriteTimeOfALocalFile()
        {
            // Setup.
            using var tempDirectory = new TempDirectory();
            var filePath = tempDirectory.GetPath("video.mp4");
            File.WriteAllText(filePath, "content");
            File.SetLastWriteTimeUtc(filePath, new DateTime(2026, 12, 14, 10, 30, 0, DateTimeKind.Utc));

            // Assert.
            Assert.Equal(
                $"{filePath}, 7 byte, 2026-12-14T10:30:00.0000000Z",
                new BasicUUri(filePath, UUriKind.LocalAbsolute).ToFileState());
        }

        [Fact]
        public void ToFileState_IsTheAddressOfAFileOnSwarm()
        {
            // Assert.
            var reference = TestData.BuildReference(1);
            Assert.Equal($"bzz://{reference}/video.mp4", new SwarmUUri($"{reference}/video.mp4").ToFileState());
        }
    }
}
