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

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    internal sealed class FileCommandOptions : CommandOptionsBase
    {
        // Options.
        public CommandOption<string> Title { get; } = new(null, "--title", "Title of the video (asked when not given)");
        public CommandOption<string> Description { get; } = new(null, "--description", "Description of the video (asked when not given)");
        public CommandOption<string> ThumbnailUri { get; } = new(null, "--thumbnail", "Path, url or Swarm address of the thumbnail image (default: a frame of the video)");
    }
}
