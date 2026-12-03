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

using Etherna.Sdk.Tools.Video.Models;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using System.Collections.Generic;

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// The videos listed by YouTube channels, playlists and videos. A channel owns every published video of it,
    /// also when published from a playlist; a playlist owns the videos published from it; a video alone is not a
    /// collection, and owns nothing
    /// </summary>
    internal sealed class YouTubeSourceListing(
        IVideoProvider videoProvider,
        IEnumerable<VideoMetadataBase> videosMetadata,
        IEnumerable<string> channelIds,
        IEnumerable<string> playlistIds)
        : SourceListing(videoProvider, videosMetadata)
    {
        // Fields.
        private readonly HashSet<string> channelIds = [.. channelIds];
        private readonly HashSet<string> playlistIds = [.. playlistIds];

        // Methods.
        public override bool Owns(VideoManifestPersonalData personalData) =>
            base.Owns(personalData) &&
            YouTubeSourceVideoId.TryParse(personalData.SourceVideoId, out var sourceVideoId) &&
            (channelIds.Contains(sourceVideoId.ChannelId) ||
             (sourceVideoId.PlaylistId is not null && playlistIds.Contains(sourceVideoId.PlaylistId)));
    }
}
