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
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.VideoImporter.Services;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// A video file, local or online
    /// </summary>
    internal sealed class FileVideoMetadata(
        string sourceId,
        string title,
        string description,
        IEnumerable<string>? oldIds,
        BasicUUri videoUri,
        BasicUUri? thumbnailUri,
        IFFmpegService ffMpegService,
        IVideoProvider videoProvider)
        : VideoMetadataBase(videoProvider, description, title)
    {
        // Fields.
        private VideoEncodingBase? _videoEncoding;

        // Properties.
        public override string SourceId { get; } = sourceId;
        public override IEnumerable<string> SourceOldIds { get; } = oldIds ?? [];
        public BasicUUri? ThumbnailUri { get; } = thumbnailUri;
        public VideoEncodingBase VideoEncoding =>
            _videoEncoding ?? throw new InvalidOperationException("Video encoding is not fetched");

        // Methods.
        public override async Task<bool> TryFetchMetadataAsync(
            IIoService ioService,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(ioService);

            _videoEncoding = await ffMpegService.DecodeVideoEncodingFromUUriAsync(videoUri, cancellationToken);
            Duration = _videoEncoding.Duration;

            ioService.WriteLine($"Loaded metadata for {Title}");

            return true;
        }
    }
}
