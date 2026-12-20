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
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain.Directories;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Utilities
{
    /// <summary>
    /// Copies the files on Swarm in the directory of a video, since FFmpeg reads a file only from the disk or from a
    /// url. The files are read from the gateway, or from the node, that the run works on
    /// </summary>
    internal sealed partial class SwarmFileDownloader(
        IIoService ioService,
        TimeProvider timeProvider,
        IUFileProvider uFileProvider)
    {
        // Classes.
        /// <summary>
        /// Writes the progress of a download at each percent: a redirected log has a line for each progress
        /// </summary>
        private sealed class DownloadProgress(
            IIoService ioService,
            string message,
            TimeProvider timeProvider,
            long totalByteSize)
            : IProgress<long>
        {
            // Consts.
            private const double BytesPerMB = 1024 * 1024;

            // Fields.
            private long reportedPercentage = -1;
            private readonly DateTimeOffset startDateTime = timeProvider.GetUtcNow();

            // Properties.
            /// <summary>
            /// The size of the files already downloaded, before the one in progress
            /// </summary>
            public long CompletedByteSize { get; set; }

            // Methods.
            public void Report(long value)
            {
                var downloadedByteSize = CompletedByteSize + value;
                var percentage = downloadedByteSize * 100 / totalByteSize;
                if (percentage == reportedPercentage)
                    return;

                reportedPercentage = percentage;
                ioService.WriteDownloadProgress(
                    message,
                    (double)downloadedByteSize / totalByteSize,
                    totalByteSize / BytesPerMB,
                    timeProvider.GetUtcNow() - startDateTime);
            }
        }

        // Consts.
        [GeneratedRegex(@"\.[A-Za-z0-9]{1,8}$")]
        private static partial Regex FileExtensionRegex();

        // Methods.
        /// <summary>
        /// Download a file when it is on Swarm, and leave the other ones where they are. The copy that a run before
        /// completed is taken as it is: a file never changes at its address
        /// </summary>
        public async Task DownloadAsync(
            UUri fileUri,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(fileUri);
            ArgumentNullException.ThrowIfNull(sourceDirectory);

            if (fileUri is not SwarmUUri)
                return;

            if (File.Exists(GetReadableUri(fileUri, sourceDirectory).OriginalUri))
            {
                ioService.WriteLine($"{fileUri} already downloaded by a run before");
                return;
            }

            await CopyAsync(
                fileUri,
                async () => new DownloadProgress(
                    ioService,
                    $"Downloading {fileUri}",
                    timeProvider,
                    await uFileProvider.BuildNewUFile(fileUri).GetByteSizeAsync(cancellationToken: cancellationToken)),
                sourceDirectory,
                cancellationToken);

            ioService.WriteLine($"Downloaded {fileUri}");
        }

        /// <summary>
        /// Download the files on Swarm of a video, with one progress. The copies that are already there are taken as they
        /// are, so a download goes on from the file it stopped at
        /// </summary>
        public async Task DownloadAsync(
            IEnumerable<FileBase> files,
            string message,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(files);
            ArgumentNullException.ThrowIfNull(sourceDirectory);

            var missingFiles = files
                .Where(f => !File.Exists(GetReadableUri(f.UUri, sourceDirectory).OriginalUri))
                .ToArray();
            var progress = new DownloadProgress(ioService, message, timeProvider, missingFiles.Sum(f => f.ByteSize));
            foreach (var file in missingFiles)
            {
                await CopyAsync(file.UUri, () => Task.FromResult(progress), sourceDirectory, cancellationToken);
                progress.CompletedByteSize += file.ByteSize;
            }
        }

        /// <summary>
        /// The uri that FFmpeg reads a file from: the one of its copy when it is on Swarm, else its own
        /// </summary>
        public BasicUUri GetReadableUri(UUri fileUri, SourceDirectory sourceDirectory)
        {
            ArgumentNullException.ThrowIfNull(fileUri);
            ArgumentNullException.ThrowIfNull(sourceDirectory);

            //named after the address: a video of a json list keeps its directory when the list changes its source. With
            //its extension, which FFmpeg wants on the segments of a playlist
            return fileUri as BasicUUri ?? new BasicUUri(
                Path.Combine(
                    sourceDirectory.DirPath,
                    $"swarm_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fileUri.OriginalUri)))}" +
                    FileExtensionRegex().Match(fileUri.OriginalUri).Value),
                UUriKind.LocalAbsolute);
        }

        // Helpers.
        /// <summary>
        /// Copy a file. The copy has its name once it is complete: one that is there is whole
        /// </summary>
        private Task<BasicUFile> CopyAsync(
            UUri fileUri,
            Func<Task<DownloadProgress>> buildProgressAsync,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            sourceDirectory.CreateDirectory();

            return ioService.RetryDownloadAsync(
                async () => await uFileProvider.ToLocalUFileAsync(
                    uFileProvider.BuildNewUFile(fileUri),
                    outputUUri: GetReadableUri(fileUri, sourceDirectory),
                    progress: await buildProgressAsync(),
                    cancellationToken: cancellationToken),
                cancellationToken);
        }
    }
}
