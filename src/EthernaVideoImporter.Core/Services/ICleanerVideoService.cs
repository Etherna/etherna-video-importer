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
using Etherna.VideoImporter.Core.Models.Domain;
using System.Collections.Generic;
using System.Threading;

namespace Etherna.VideoImporter.Core.Services
{
    /// <summary>
    /// Removes videos from the index, giving the result of each removal as soon as it completes. At the end of the
    /// session the removals stop: the result of the video being removed is given, then the enumeration throws the
    /// exception of the end of the session. A canceled token stops them too, before the next video.
    /// </summary>
    public interface ICleanerVideoService
    {
        IAsyncEnumerable<VideoRemovalResult> DeleteExogenousVideosAsync(
            IEnumerable<IndexedVideo> indexedVideos,
            bool unpinRemovedVideos,
            CancellationToken cancellationToken = default);

        IAsyncEnumerable<VideoRemovalResult> DeleteVideosRemovedFromSourceAsync(
            SourceListing sourceListing,
            IEnumerable<IndexedVideo> indexedVideos,
            bool unpinRemovedVideos,
            CancellationToken cancellationToken = default);
    }
}
