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

using Etherna.CliHelper.Commands;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Utilities;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// The videos of the files of a local directory. A file has no text of its own: the title of a new video is the
    /// name of its file, and its description is empty
    /// </summary>
    internal sealed class DirectoryVideoProvider(
        IEncodingService encodingService,
        IFFmpegService ffMpegService,
        Hasher hasher,
        SwarmFileDownloader swarmFileDownloader,
        SwarmHlsService swarmHlsService)
        : FileVideoProviderBase(encodingService, swarmHlsService), IVideoProvider<string>
    {
        // Consts.
        /// <summary>
        /// The extensions of the files taken as videos. The files are not read to list them: one that turns out not to
        /// be a video fails its own import, while leaving it out would remove its video with the missing ones. The HLS
        /// playlists and their segments (m3u8, ts) are out: each file of an HLS video would be a video
        /// </summary>
        public static readonly string[] VideoFileExtensions =
        [
            ".3gp", ".avi", ".flv", ".m2ts", ".m4v", ".mkv", ".mov", ".mp4", ".mpeg", ".mpg", ".mts", ".ogv", ".webm", ".wmv"
        ];

        // Methods.
        /// <summary>
        /// List the video files of the directory, not the ones of the directories it contains, nor the hidden ones
        /// </summary>
        /// <param name="source">The path of the directory</param>
        /// <param name="cancellationToken">The cancellation token</param>
        public Task<SourceListing> GetVideosMetadataAsync(
            string source,
            CancellationToken cancellationToken)
        {
            var directoryPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            if (!Directory.Exists(directoryPath))
                throw new CommandLineException($"There is no directory at '{directoryPath}'.");

            //a directory that can't be read is an error, not an empty one
            var videoPaths = Directory.EnumerateFiles(
                    directoryPath,
                    "*",
                    new EnumerationOptions { IgnoreInaccessible = false })
                .Where(path => VideoFileExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)
                .ToArray();

            //an empty directory is more a disk not mounted than a collection without videos: removing the missing ones
            //would remove them all
            if (videoPaths.Length == 0)
                throw new CommandLineException($"There is no video file in '{directoryPath}'.");

            return Task.FromResult<SourceListing>(new DirectorySourceListing(
                this,
                videoPaths.Select(videoPath => new FileVideoMetadata(
                    videoPath,
                    Path.GetFileNameWithoutExtension(videoPath),
                    "",
                    null,
                    new BasicUUri(videoPath, UUriKind.LocalAbsolute),
                    null,
                    ffMpegService,
                    swarmFileDownloader,
                    this,
                    directoryPath,
                    hasDefaultText: true)),
                FileVideoMetadata.BuildDirectoryId(directoryPath, hasher)));
        }
    }
}
