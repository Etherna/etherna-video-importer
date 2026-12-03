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

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// The source video id of a video imported from YouTube, in the personal data of its manifest: the id of the
    /// video, of its channel, and of the playlist it is imported from, as "{id:&lt;video&gt;,c:&lt;channel&gt;}" or
    /// "{id:&lt;video&gt;,c:&lt;channel&gt;,p:&lt;playlist&gt;}"
    /// </summary>
    internal sealed record YouTubeSourceVideoId(
        string VideoId,
        string ChannelId,
        string? PlaylistId)
    {
        // Methods.
        public override string ToString() =>
            PlaylistId is null ?
                $"{{id:{VideoId},c:{ChannelId}}}" :
                $"{{id:{VideoId},c:{ChannelId},p:{PlaylistId}}}";

        /// <summary>
        /// Parse a source video id written by <see cref="ToString"/>. A field it doesn't know is ignored
        /// </summary>
        public static bool TryParse(
            string? value,
            [NotNullWhen(true)] out YouTubeSourceVideoId? sourceVideoId)
        {
            sourceVideoId = null;
            if (value is null ||
                !value.StartsWith('{') ||
                !value.EndsWith('}'))
                return false;

            string? videoId = null;
            string? channelId = null;
            string? playlistId = null;
            foreach (var field in value[1..^1].Split(','))
            {
                var separatorIndex = field.IndexOf(':', StringComparison.Ordinal);
                if (separatorIndex < 0)
                    return false;

                var fieldValue = field[(separatorIndex + 1)..];
                switch (field[..separatorIndex])
                {
                    case "c": channelId = fieldValue; break;
                    case "id": videoId = fieldValue; break;
                    case "p": playlistId = fieldValue; break;
                }
            }

            if (string.IsNullOrEmpty(videoId) || string.IsNullOrEmpty(channelId))
                return false;

            sourceVideoId = new YouTubeSourceVideoId(
                videoId,
                channelId,
                string.IsNullOrEmpty(playlistId) ? null : playlistId);
            return true;
        }
    }
}
