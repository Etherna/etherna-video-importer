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
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Core.Utilities;
using System;

namespace Etherna.VideoImporter.Models.Domain
{
    internal sealed class YouTubeVideoMetadata : YouTubeVideoMetadataBase
    {
        // Constructors.
        internal YouTubeVideoMetadata(
            IYoutubeDownloader youtubeDownloader,
            string youtubeUrl,
            string? playlistId,
            string? playlistName,
            IVideoProvider videoProvider)
            : base(youtubeDownloader, youtubeUrl, playlistName, videoProvider)
        {
            PlaylistId = playlistId;
        }

        // Properties.
        /// <summary>
        /// The id of the playlist the video is imported from, null when it is imported from its channel or alone
        /// </summary>
        public string? PlaylistId { get; }
        public override string SourceId => YoutubeId;

        // Methods.
        /// <summary>
        /// The ids of the video, of its channel, and of the playlist it is imported from. A video already on the
        /// index keeps the playlist it was published from: another collection listing it doesn't take it
        /// </summary>
        public override string BuildSourceVideoId(Hasher hasher, string? indexedSourceVideoId)
        {
            var playlistId = YouTubeSourceVideoId.TryParse(indexedSourceVideoId, out var indexedId) &&
                             indexedId.VideoId == YoutubeId ?
                indexedId.PlaylistId :
                PlaylistId;

            return new YouTubeSourceVideoId(
                YoutubeId,
                ChannelId ?? throw new InvalidOperationException("Channel is not fetched"),
                playlistId).ToString();
        }

        /// <summary>
        /// True when the personal data are of this YouTube video, whatever collection it was published from
        /// </summary>
        public override bool IsSourceOf(VideoManifestPersonalData personalData, Hasher hasher)
        {
            ArgumentNullException.ThrowIfNull(personalData);

            return personalData.SourceProviderName == SourceName &&
                   YouTubeSourceVideoId.TryParse(personalData.SourceVideoId, out var sourceVideoId) &&
                   sourceVideoId.VideoId == YoutubeId;
        }
    }
}
