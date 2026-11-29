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
using Xunit;

namespace Etherna.VideoImporter.Core
{
    public class CommonConstsTest
    {
        // Tests.
        [Fact]
        public void DefaultFFmpegFolder_IsUnderTheApplicationDirectory()
        {
            // Assert.
            Assert.Equal(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FFmpeg"),
                CommonConsts.DefaultFFmpegFolder);
        }

        [Fact]
        public void FFmpegBinaryName_HasTheExecutableExtensionOnlyOnWindows()
        {
            // Assert.
            Assert.Equal(
                OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg",
                CommonConsts.FFmpegBinaryName);
        }

        [Fact]
        public void FFprobeBinaryName_HasTheExecutableExtensionOnlyOnWindows()
        {
            // Assert.
            Assert.Equal(
                OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe",
                CommonConsts.FFprobeBinaryName);
        }

        [Fact]
        public void ImporterIdentifier_IsTheNameWrittenInManifestsPersonalData()
        {
            // Assert.
            //changing it makes the videos of the previous versions unrecognizable
            Assert.Equal("EthernaImporter", CommonConsts.ImporterIdentifier);
        }
    }
}
