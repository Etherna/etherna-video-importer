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
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Services;
using Etherna.VideoImporter.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// A video file, local, online or on Swarm: of a json list, or alone
    /// </summary>
    /// <param name="sourceId">The id of the video</param>
    /// <param name="title">The title of the video</param>
    /// <param name="description">The description of the video</param>
    /// <param name="oldIds">The ids the video had before</param>
    /// <param name="videoUri">The absolute uri of the file</param>
    /// <param name="thumbnailUri">The absolute uri of the thumbnail, null to take a frame of the video</param>
    /// <param name="ffMpegService">The service reading the file</param>
    /// <param name="swarmFileDownloader">The downloader of the files on Swarm</param>
    /// <param name="videoProvider">The provider of the video</param>
    internal sealed class FileVideoMetadata(
        string sourceId,
        string title,
        string description,
        IEnumerable<string>? oldIds,
        UUri videoUri,
        UUri? thumbnailUri,
        IFFmpegService ffMpegService,
        SwarmFileDownloader swarmFileDownloader,
        IVideoProvider videoProvider)
        : VideoMetadataBase(videoProvider, description, title)
    {
        // Fields.
        private VideoEncodingBase? _videoEncoding;

        // Properties.
        public override string SourceId { get; } = sourceId;
        public override IEnumerable<string> SourceOldIds { get; } = oldIds ?? [];
        public UUri? ThumbnailUri { get; } = thumbnailUri;
        public VideoEncodingBase VideoEncoding =>
            _videoEncoding ?? throw new InvalidOperationException("Video encoding is not fetched");

        // Methods.
        /// <summary>
        /// Download the video and its thumbnail when they are on Swarm: FFmpeg reads the other ones where they are
        /// </summary>
        public async Task DownloadVideoAsync(
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);

            //a video on Swarm is read only now
            if (videoUri is SwarmUUri)
            {
                await swarmFileDownloader.DownloadAsync(videoUri, projectDirectory.SourceDirectory, cancellationToken);
                await ReadVideoAsync(
                    swarmFileDownloader.GetReadableUri(videoUri, projectDirectory.SourceDirectory),
                    cancellationToken);
            }

            if (ThumbnailUri is not null)
                await swarmFileDownloader.DownloadAsync(ThumbnailUri, projectDirectory.SourceDirectory, cancellationToken);
        }

        /// <summary>
        /// Encode the video with its thumbnail: the one the user gives, or else a frame extracted from the video
        /// </summary>
        public async Task<SourceVideo> EncodeVideoAsync(
            IEncodingService encodingService,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(encodingService);
            ArgumentNullException.ThrowIfNull(projectDirectory);

            // Transcode video resolutions.
            var encodedVideoFiles = await encodingService.EncodeVideoAsync(
                VideoEncoding,
                projectDirectory.EncodedDirectory,
                cancellationToken);

            // Transcode thumbnail resolutions.
            var thumbnailFiles = await encodingService.EncodeThumbnailsAsync(
                ThumbnailUri is not null ?
                    swarmFileDownloader.GetReadableUri(ThumbnailUri, projectDirectory.SourceDirectory) :
                    new BasicUUri(
                        await ffMpegService.ExtractThumbnailAsync(
                            VideoEncoding.BestVariant,
                            projectDirectory.SourceDirectory,
                            cancellationToken),
                        UUriKind.LocalAbsolute),
                projectDirectory.EncodedDirectory,
                cancellationToken);

            return new SourceVideo(
                this,
                [],
                thumbnailFiles.ToArray(),
                encodedVideoFiles);
        }

        public override async Task<bool> TryFetchMetadataAsync(
            IIoService ioService,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(ioService);

            //FFprobe can't read a file on Swarm, which is read once it is downloaded
            if (videoUri is BasicUUri readableUri)
                await ReadVideoAsync(readableUri, cancellationToken);

            ioService.WriteLine($"Loaded metadata for {Title}");

            return true;
        }

        /// <summary>
        /// The state of the file and of its thumbnail. Null for an online file, which can change with no sign of it
        /// </summary>
        public string[]? TryGetSourceState()
        {
            var sourceVideoUri = videoUri is BasicUUri ? VideoEncoding.BestVariant.EntryFile.UUri : videoUri;
            return sourceVideoUri is SwarmUUri || sourceVideoUri.ToAbsoluteUri().UriKind == UUriKind.LocalAbsolute ?
                [
                    $"video: {sourceVideoUri.ToFileState()}",
                    $"thumbnail: {ThumbnailUri?.ToFileState() ?? "from the video"}"
                ] :
                null;
        }

        // Helpers.
        private async Task ReadVideoAsync(BasicUUri readableUri, CancellationToken cancellationToken)
        {
            _videoEncoding = await ffMpegService.DecodeVideoEncodingFromUUriAsync(readableUri, cancellationToken);
            Duration = _videoEncoding.Duration;
        }
    }
}
