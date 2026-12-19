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
using System.Threading.Tasks;
using System.Threading;

namespace Etherna.VideoImporter.Services
{
    internal interface IVideoProvider
    {
        // Properties.
        /// <summary>
        /// The source name that the personal data of its published videos give. Only a provider with a logic of its
        /// own gives one: a video without a source name is of no specific provider
        /// </summary>
        string? PublishedSourceName { get; }
        string SourceName { get; }

        // Methods.
        /// <summary>
        /// Download what the encoding of a video needs, when its source is not a file that FFmpeg can read. What a
        /// run before downloaded is taken as it is
        /// </summary>
        Task DownloadVideoAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken);

        /// <summary>
        /// Encode a video with its thumbnails and its subtitles, once it is downloaded
        /// </summary>
        Task<SourceVideo> EncodeVideoAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken);

        /// <summary>
        /// True when a published video with this source name is of the provider, to be recognized and owned by its
        /// sources. A source name is needed only to tell apart the providers with a logic of their own. A published
        /// video without a source name is of no specific provider
        /// </summary>
        bool HasSourceName(string? sourceProviderName);

        /// <summary>
        /// True when the source gives a video in a better quality than the one that a run before took from it. When
        /// the source can't be asked it is false: the run goes on with the work there is
        /// </summary>
        Task<bool> IsBetterQualityAvailableAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken);

        /// <summary>
        /// What the encoding of a video depends on, beside its own settings: the source of the video, and how it is
        /// imported. A run takes the work that a run before left on a video only while it is the same. Null when the
        /// source can change with no sign of it, as an online file
        /// </summary>
        string[]? TryGetSourceState(VideoMetadataBase videoMetadata);
    }

    /// <summary>
    /// A provider of the videos of a source
    /// </summary>
    /// <typeparam name="TSource">What tells the source: the uri of a list, or a file with the texts of its video
    /// </typeparam>
    internal interface IVideoProvider<in TSource> : IVideoProvider
    {
        // Methods.
        /// <summary>
        /// List the videos of the source, and say which published videos the source owns
        /// </summary>
        Task<SourceListing> GetVideosMetadataAsync(
            TSource source,
            CancellationToken cancellationToken);
    }
}
