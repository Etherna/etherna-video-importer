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

using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// An HLS video on Swarm. Its files have the reference they have there
    /// </summary>
    /// <param name="Encoding">The encoding that its master playlist tells, null for a stream alone</param>
    /// <param name="Streams">The streams of the playlists that its master playlist lists, each once: its variants, then
    /// its variants with the audio alone, its renditions and its i-frame playlists</param>
    internal sealed record SwarmHlsVideo(
        HlsVideoEncoding? Encoding,
        IReadOnlyList<SwarmHlsStream> Streams)
    {
        // Properties.
        public SwarmHlsStream BestStream => Encoding is null ?
            Streams.Single() :
            GetStream(Encoding.BestVariant.EntryFile);
        public TimeSpan Duration => Encoding?.Duration ?? BestStream.Playlist.Duration;

        // Methods.
        public SwarmHlsStream GetStream(FileBase playlistFile) =>
            Streams.Single(s => s.PlaylistFile.UUri.Equals(playlistFile.UUri));
    }
}
