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
using Etherna.VideoImporter.Core.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    /// <summary>
    /// The videos listed by the sources of a run, and the published videos those sources own
    /// </summary>
    public class SourceListing(
        IVideoProvider videoProvider,
        IEnumerable<VideoMetadataBase> videosMetadata)
    {
        // Properties.
        public IReadOnlyList<VideoMetadataBase> VideosMetadata { get; } = videosMetadata.ToArray();

        // Methods.
        /// <summary>
        /// True when the published video belongs to the sources of the run, so that it is removed from the index
        /// when they don't list it anymore. By default a source owns the published videos with a source name of its
        /// provider and a source video id: only by its id a source can tell whether it still lists a video
        /// </summary>
        public virtual bool Owns(VideoManifestPersonalData personalData)
        {
            ArgumentNullException.ThrowIfNull(personalData);

            return !string.IsNullOrEmpty(personalData.SourceVideoId) &&
                   videoProvider.HasSourceName(personalData.SourceProviderName);
        }
    }
}
