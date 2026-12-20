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

using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Services;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Models.Domain
{
    internal abstract class VideoMetadataBase(
        IVideoProvider videoProvider,
        string? description = null,
        string? title = null,
        bool hasDefaultText = false)
    {
        // Fields.
        private string? _description = description;
        private TimeSpan? _duration;
        private string? _title = title;

        // Properties.
        public IEnumerable<string> AllSourceIds => SourceOldIds.Prepend(SourceId);
        /// <summary>
        /// True when title and description are only a default, that the importer gives to a video whose source has no
        /// text: they are of a new video, while a published one keeps its own
        /// </summary>
        public bool HasDefaultText { get; private set; } = hasDefaultText;
        public bool IsDataFetched => IsTextFetched &&
                                     _duration is not null;
        /// <summary>
        /// True when the manifest of the video marks it as not safe for work. No source tells it: it is the marker of the
        /// published video, when there is one
        /// </summary>
        public bool IsNsfw { get; set; }
        /// <summary>
        /// True when title and description are known. They are enough to compare the video with an uploaded one
        /// </summary>
        public bool IsTextFetched => _description is not null &&
                                     _title is not null;
        public string Description
        {
            get => _description ?? throw new InvalidOperationException("Description is not fetched");
            protected set => _description = value;
        }
        public TimeSpan Duration
        {
            get => _duration ?? throw new InvalidOperationException("Duration is not fetched");
            protected set => _duration = value;
        }
        public string? PublishedSourceName => videoProvider.PublishedSourceName;
        public abstract string SourceId { get; }
        public string SourceName => videoProvider.SourceName;
        public abstract IEnumerable<string> SourceOldIds { get; }
        public string Title
        {
            get => _title ?? throw new InvalidOperationException("Title is not fetched");
            protected set => _title = value;
        }

        // Methods.
        /// <summary>
        /// The ids of the source that the personal data of a new manifest of the video give. By default the source
        /// video id is the hash of the source id, with no channel and no playlist
        /// </summary>
        /// <param name="hasher">The hasher of the source ids</param>
        /// <param name="indexedPersonalData">The personal data of the video already on the index, if any</param>
        public virtual PublishedSourceIds BuildPublishedSourceIds(
            Hasher hasher,
            VideoManifestPersonalData? indexedPersonalData)
        {
            ArgumentNullException.ThrowIfNull(hasher);

            return new(hasher.ComputeHash(SourceId).ToHex());
        }

        /// <summary>
        /// True when the personal data are of a manifest of this source video. By default they are when they have
        /// a source name of its provider, and the hash of one of its ids
        /// </summary>
        public virtual bool IsSourceOf(VideoManifestPersonalData personalData, Hasher hasher)
        {
            ArgumentNullException.ThrowIfNull(hasher);
            ArgumentNullException.ThrowIfNull(personalData);

            return videoProvider.HasSourceName(personalData.SourceProviderName) &&
                   AllSourceIds.Any(id => hasher.ComputeHash(id).ToHex() == personalData.SourceVideoId);
        }

        /// <summary>
        /// Take the text of the published video in place of the default one
        /// </summary>
        public void KeepPublishedText(string title, string description)
        {
            if (!HasDefaultText)
                throw new InvalidOperationException("The text of the source replaces the published one");

            _description = description;
            _title = title;
            HasDefaultText = false;
        }

        public virtual Task<bool> TryFetchMetadataAsync(IIoService ioService, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
