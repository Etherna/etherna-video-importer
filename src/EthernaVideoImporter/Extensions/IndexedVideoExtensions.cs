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

using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Models.Domain;
using System;

namespace Etherna.VideoImporter.Extensions
{
    internal static class IndexedVideoExtensions
    {
        public static bool HasEqualMetadata(this IndexedVideo indexedVideo, VideoMetadataBase metadata, Hasher hasher)
        {
            ArgumentNullException.ThrowIfNull(hasher);
            ArgumentNullException.ThrowIfNull(indexedVideo);
            ArgumentNullException.ThrowIfNull(metadata);
            
            //the ids of the source are up to date when a new manifest would give the same, as the text that replaces
            //the published one: a default text doesn't
            if (indexedVideo.PersonalData is not { } personalData)
                return false;
            var sourceIds = metadata.BuildPublishedSourceIds(hasher, personalData);
            return personalData.SourceVideoId == sourceIds.VideoId &&
                   personalData.SourceChannelId == sourceIds.ChannelId &&
                   personalData.SourcePlaylistId == sourceIds.PlaylistId &&
                   (metadata.HasDefaultText ||
                    (indexedVideo.Title == metadata.Title &&
                     indexedVideo.Description == metadata.Description));
        }
    }
}