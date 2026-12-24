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
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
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
    /// A video file, local, online or on Swarm: of a json list, of a directory, or alone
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
    /// <param name="directoryPath">The directory that the published video tells it is of, null for none</param>
    /// <param name="hasDefaultText">Whether title and description are only a default: see
    /// <see cref="VideoMetadataBase.HasDefaultText"/></param>
    internal sealed class FileVideoMetadata(
        string sourceId,
        string title,
        string description,
        IEnumerable<string>? oldIds,
        UUri videoUri,
        UUri? thumbnailUri,
        IFFmpegService ffMpegService,
        SwarmFileDownloader swarmFileDownloader,
        IVideoProvider videoProvider,
        string? directoryPath = null,
        bool hasDefaultText = false)
        : VideoMetadataBase(videoProvider, description, title, hasDefaultText)
    {
        // Consts.
        /// <summary>
        /// The id of a directory is cut to 16 bytes: the index takes up to 200 chars of personal data, where two whole
        /// hashes don't fit
        /// </summary>
        private const int DirectoryIdLength = 32;

        // Fields.
        private HlsVideoEncoding? referencedEncoding; //of a video published as it is on Swarm
        private VideoEncodingBase? _videoEncoding;

        // Properties.
        public override string SourceId { get; } = sourceId;
        public override IEnumerable<string> SourceOldIds { get; } = oldIds ?? [];
        public UUri? ThumbnailUri { get; } = thumbnailUri;

        /// <summary>
        /// What FFmpeg reads of the video: its file, or a sample of a video published by reference
        /// </summary>
        public VideoEncodingBase VideoEncoding =>
            _videoEncoding ?? throw new InvalidOperationException("Video encoding is not fetched");

        // Static methods.
        /// <summary>
        /// The id of a directory in the personal data of its videos
        /// </summary>
        public static string BuildDirectoryId(string directoryPath, Hasher hasher)
        {
            ArgumentNullException.ThrowIfNull(hasher);

            return hasher.ComputeHash(directoryPath).ToHex()[..DirectoryIdLength];
        }

        // Methods.
        public override PublishedSourceIds BuildPublishedSourceIds(
            Hasher hasher,
            VideoManifestPersonalData? indexedPersonalData) =>
            base.BuildPublishedSourceIds(hasher, indexedPersonalData) with
            {
                ChannelId = directoryPath is null ? null : BuildDirectoryId(directoryPath, hasher)
            };

        /// <summary>
        /// Download the video and its thumbnail when they are on Swarm: FFmpeg reads the other ones where they are. An
        /// HLS video on Swarm that can be published as it is stays there
        /// </summary>
        public async Task DownloadVideoAsync(
            SwarmHlsService swarmHlsService,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(swarmHlsService);

            //a video on Swarm is read only now
            if (videoUri is SwarmUUri swarmVideoUri)
            {
                var hlsVideo = await swarmHlsService.TryReadAsync(swarmVideoUri, cancellationToken);
                if (hlsVideo is not null)
                {
                    (_videoEncoding, referencedEncoding) = await swarmHlsService.DownloadAsync(
                        hlsVideo,
                        projectDirectory.SourceDirectory,
                        cancellationToken);
                    Duration = hlsVideo.Duration;
                }
                else
                {
                    await swarmFileDownloader.DownloadAsync(videoUri, projectDirectory.SourceDirectory, cancellationToken);
                    await ReadVideoAsync(
                        swarmFileDownloader.GetReadableUri(videoUri, projectDirectory.SourceDirectory),
                        cancellationToken);
                }
            }

            if (ThumbnailUri is not null)
                await swarmFileDownloader.DownloadAsync(ThumbnailUri, projectDirectory.SourceDirectory, cancellationToken);
        }

        /// <summary>
        /// Encode the video with its thumbnail: the one the user gives, or else a frame extracted from the video. The
        /// streams of a video published by reference are already encoded
        /// </summary>
        public async Task<SourceVideo> EncodeVideoAsync(
            IEncodingService encodingService,
            ProjectDirectory projectDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(encodingService);
            ArgumentNullException.ThrowIfNull(projectDirectory);

            // Transcode video resolutions.
            var encodedVideoFiles = referencedEncoding ?? await encodingService.EncodeVideoAsync(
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
            //of a file that is not on Swarm, the files that FFmpeg reads: its best stream, and the audio rendition
            //that an HLS one plays with
            var bestVariant = videoUri is BasicUUri ? VideoEncoding.BestVariant : null;
            (string Name, UUri Uri)[] sourceFiles = bestVariant is HlsVideoVariant { AudioRendition: { } audioRendition } ?
                [("video", bestVariant.EntryFile.UUri), ("audio", audioRendition.PlaylistFile.UUri)] :
                [("video", bestVariant?.EntryFile.UUri ?? videoUri)];
            return sourceFiles.All(f => f.Uri is SwarmUUri || f.Uri.ToAbsoluteUri().UriKind == UUriKind.LocalAbsolute) ?
                [
                    .. sourceFiles.Select(f => $"{f.Name}: {f.Uri.ToFileState()}"),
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
