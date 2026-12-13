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
using System.Collections.Generic;
using System.Threading.Tasks;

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
        Task<SourceVideo> BuildVideoFromMetadataAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory);
        
        /// <summary>
        /// List the videos of the sources, and say which published videos the sources own
        /// </summary>
        Task<SourceListing> GetVideosMetadataAsync(
            IEnumerable<string> sourceUris,
            WorkingDirectory workingDirectory);

        /// <summary>
        /// True when a published video with this source name is of the provider, to be recognized and owned by its
        /// sources. A source name is needed only to tell apart the providers with a logic of their own. A published
        /// video without a source name is of no specific provider
        /// </summary>
        bool HasSourceName(string? sourceProviderName);
    }
}
