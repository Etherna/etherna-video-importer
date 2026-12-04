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
using Etherna.SwarmSdk.Models;
using System;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    /// <summary>
    /// The result of the removal of a video from the index: removed, or failed with the exception the index gave
    /// </summary>
    public sealed class VideoRemovalResult
    {
        // Constructor.
        private VideoRemovalResult(
            VideoRemovalReason reason,
            IndexedVideo indexedVideo,
            Exception? exception)
        {
            ArgumentNullException.ThrowIfNull(indexedVideo);

            Exception = exception;
            IndexId = indexedVideo.Id;
            Reason = reason;
            Reference = indexedVideo.LastValidManifestReference;
        }

        // Static builders.
        public static VideoRemovalResult Failed(
            VideoRemovalReason reason,
            IndexedVideo indexedVideo,
            Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            return new(reason, indexedVideo, exception);
        }

        /// <summary>
        /// A video out of the index, also when its unpin failed after the removal
        /// </summary>
        public static VideoRemovalResult Removed(
            VideoRemovalReason reason,
            IndexedVideo indexedVideo) =>
            new(reason, indexedVideo, null);

        // Properties.
        public DateTime CompletedDateTime { get; } = DateTime.UtcNow;
        public Exception? Exception { get; }
        public string IndexId { get; }
        public bool IsRemoved => Exception is null;
        public VideoRemovalReason Reason { get; }

        /// <summary>
        /// The last valid manifest of the video, null when it had none
        /// </summary>
        public SwarmReference? Reference { get; }
    }
}
