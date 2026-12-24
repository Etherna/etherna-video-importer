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
using System.Diagnostics.CodeAnalysis;

namespace Etherna.VideoImporter.Models.FFmpeg
{
    /// <summary>
    /// A video encoding that FFmpeg completed, written in its output directory: an encoding of the same command, with
    /// its inputs unchanged, takes the files there
    /// </summary>
    internal sealed class EncodingCompletionDto
    {
        // Properties.
        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required string[] Args { get; init; }
        public required TimeSpan Duration { get; init; }

        /// <summary>
        /// The state of each input, a local file: its path, its size and the time it was last written
        /// </summary>
        [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "A DTO")]
        public required string[] InputStates { get; init; }
    }
}
