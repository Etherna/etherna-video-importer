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

using Etherna.CliHelper.Commands.Models;
using System;

namespace Etherna.VideoImporter.Commands.Evi
{
    internal sealed class YouTubeCommandArguments : CommandArgumentsBase
    {
        // Arguments.
        public CommandConvertedArgument<string> SourceUris { get; } = new("SOURCE_URI", "Url of a YouTube video, channel or playlist", ConvertSourceUri, isVariadic: true);

        // Helpers.
        /// <summary>
        /// What follows the first source is a source too, never an option: without this check a misplaced option
        /// would not be applied, and its name would be searched on YouTube
        /// </summary>
        private static string ConvertSourceUri(string value) =>
            value.StartsWith('-')
                ? throw new ArgumentException($"'{value}' is not a source uri: the options go before the sources.")
                : value;
    }
}
