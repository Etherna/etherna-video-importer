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

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// The file of a video imported alone, with what is known of the video beside it
    /// </summary>
    /// <param name="VideoUri">The path, the url or the Swarm address of the file</param>
    /// <param name="Title">The title of the video, null to ask it to the user</param>
    /// <param name="Description">The description of the video, null to ask it to the user</param>
    /// <param name="ThumbnailUri">The path, the url or the Swarm address of the thumbnail, null to take it from the
    /// video</param>
    internal sealed record FileVideoSource(
        string VideoUri,
        string? Title = null,
        string? Description = null,
        string? ThumbnailUri = null);
}
