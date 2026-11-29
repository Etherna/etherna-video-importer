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

using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Core
{
    /// <summary>
    /// A source metadata whose data can be set at construction, or fetched later by a handler
    /// </summary>
    public sealed class TestVideoMetadata : VideoMetadataBase
    {
        // Fields.
        private readonly Func<TestVideoMetadata, IIoService, Task<bool>>? fetchHandler;

        // Constructor.
        public TestVideoMetadata(
            IVideoProvider videoProvider,
            string sourceId,
            string? title = null,
            string? description = null,
            TimeSpan? duration = null,
            IEnumerable<string>? sourceOldIds = null,
            Func<TestVideoMetadata, IIoService, Task<bool>>? fetchHandler = null)
            : base(videoProvider)
        {
            this.fetchHandler = fetchHandler;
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
        public void SetFetchedData(string title, string description, TimeSpan duration)
        {
            Description = description;
            Duration = duration;
            Title = title;
        }

        public override Task<bool> TryFetchMetadataAsync(IIoService ioService)
        {
            FetchCount++;
            return fetchHandler is null ?
                base.TryFetchMetadataAsync(ioService) :
                fetchHandler(this, ioService);
        }
    }
}
