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
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// A source metadata whose data can be set at construction, or fetched later by a handler. Its published source
    /// ids are the hash of its source id, unless handlers give others
    /// </summary>
    internal sealed class TestVideoMetadata : VideoMetadataBase
    {
        // Fields.
        private readonly Func<VideoManifestPersonalData?, PublishedSourceIds>? buildPublishedSourceIdsHandler;
        private readonly Func<TestVideoMetadata, IIoService, Task<bool>>? fetchHandler;
        private readonly Func<VideoManifestPersonalData, bool>? isSourceOfHandler;

        // Constructor.
        public TestVideoMetadata(
            IVideoProvider videoProvider,
            string sourceId,
            string? title = null,
            string? description = null,
            TimeSpan? duration = null,
            IEnumerable<string>? sourceOldIds = null,
            Func<TestVideoMetadata, IIoService, Task<bool>>? fetchHandler = null,
            Func<VideoManifestPersonalData?, PublishedSourceIds>? buildPublishedSourceIdsHandler = null,
            Func<VideoManifestPersonalData, bool>? isSourceOfHandler = null,
            bool hasDefaultText = false)
            : base(videoProvider, hasDefaultText: hasDefaultText)
        {
            this.buildPublishedSourceIdsHandler = buildPublishedSourceIdsHandler;
            this.fetchHandler = fetchHandler;
            this.isSourceOfHandler = isSourceOfHandler;
            SourceId = sourceId;
            SourceOldIds = sourceOldIds ?? [];

            if (description is not null)
                Description = description;
            if (duration is not null)
                Duration = duration.Value;
            if (title is not null)
                Title = title;
        }

        // Properties.
        public int FetchCount { get; private set; }
        public override string SourceId { get; }
        public override IEnumerable<string> SourceOldIds { get; }

        // Methods.
        public override PublishedSourceIds BuildPublishedSourceIds(
            Hasher hasher,
            VideoManifestPersonalData? indexedPersonalData) =>
            buildPublishedSourceIdsHandler is null ?
                base.BuildPublishedSourceIds(hasher, indexedPersonalData) :
                buildPublishedSourceIdsHandler(indexedPersonalData);

        public override bool IsSourceOf(VideoManifestPersonalData personalData, Hasher hasher) =>
            isSourceOfHandler is null ?
                base.IsSourceOf(personalData, hasher) :
                isSourceOfHandler(personalData);

        public void SetFetchedData(string title, string description, TimeSpan duration)
        {
            Description = description;
            Duration = duration;
            Title = title;
        }

        public override Task<bool> TryFetchMetadataAsync(IIoService ioService, CancellationToken cancellationToken)
        {
            FetchCount++;
            return fetchHandler is null ?
                base.TryFetchMetadataAsync(ioService, cancellationToken) :
                fetchHandler(this, ioService);
        }
    }
}
