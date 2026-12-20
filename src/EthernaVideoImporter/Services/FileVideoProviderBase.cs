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

using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// Base of the providers of the video files. The id of a video is the uri of its file, the absolute path of a
    /// local one, so it is the same video whether its file is imported alone or with its directory
    /// </summary>
    internal abstract class FileVideoProviderBase(
        IEncodingService encodingService,
        SwarmHlsService swarmHlsService)
        : IVideoProvider
    {
        // Consts.
        public const string Name = "file";

        // Properties.
        public string PublishedSourceName => Name;
        public string SourceName => Name;

        // Methods.
        public Task DownloadVideoAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken) =>
            ToFileVideoMetadata(videoMetadata).DownloadVideoAsync(
                swarmHlsService,
                projectDirectory,
                cancellationToken);

        public Task<SourceVideo> EncodeVideoAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken) =>
            ToFileVideoMetadata(videoMetadata).EncodeVideoAsync(
                encodingService,
                projectDirectory,
                cancellationToken);

        public bool HasSourceName(string? sourceProviderName) => sourceProviderName == SourceName;

        /// <summary>
        /// A file has one quality only
        /// </summary>
        public Task<bool> IsBetterQualityAvailableAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public string[]? TryGetSourceState(VideoMetadataBase videoMetadata) =>
            ToFileVideoMetadata(videoMetadata).TryGetSourceState();

        // Helpers.
        private static FileVideoMetadata ToFileVideoMetadata(VideoMetadataBase videoMetadata) =>
            videoMetadata as FileVideoMetadata ??
            throw new ArgumentException($"Metadata must be of type {nameof(FileVideoMetadata)}", nameof(videoMetadata));
    }
}
