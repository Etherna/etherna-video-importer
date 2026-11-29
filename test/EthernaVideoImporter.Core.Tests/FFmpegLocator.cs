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

namespace Etherna.VideoImporter.Core
{
    /// <summary>
    /// Finds the FFmpeg binaries where the importer looks for them: its FFmpeg folder, then the global install
    /// </summary>
    public static class FFmpegLocator
    {
        // Consts.
        public const string UnavailableMessage = "FFmpeg and FFprobe are not installed";

        // Properties.
        public static string? FFmpegPath { get; } = TryFindBinaryPath(CommonConsts.FFmpegBinaryName);
        public static string? FFprobePath { get; } = TryFindBinaryPath(CommonConsts.FFprobeBinaryName);
        public static bool IsAvailable => FFmpegPath is not null && FFprobePath is not null;

        // Helpers.
        private static string? TryFindBinaryPath(string binaryName) =>
            (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(CommonConsts.DefaultFFmpegFolder)
            .Select(directory => Path.Combine(directory, binaryName))
            .FirstOrDefault(File.Exists);
    }
}
