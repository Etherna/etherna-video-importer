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
using System.Runtime.CompilerServices;
using Xunit;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// A theory that runs the FFmpeg binaries: it is skipped where they are not installed
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class FFmpegTheoryAttribute : TheoryAttribute
    {
        public FFmpegTheoryAttribute(
            [CallerFilePath] string? sourceFilePath = null,
            [CallerLineNumber] int sourceLineNumber = -1)
            : base(sourceFilePath, sourceLineNumber)
        {
            if (!FFmpegLocator.IsAvailable)
                Skip = FFmpegLocator.UnavailableMessage;
        }
    }
}
