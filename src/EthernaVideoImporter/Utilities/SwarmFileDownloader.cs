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
using System.IO;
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

            // Methods.
            public void Report(long value)
            {
                var percentage = value * 100 / totalByteSize;
                if (percentage == reportedPercentage)
                    return;

                reportedPercentage = percentage;
                ioService.WriteDownloadProgress(
                    message,
                    (double)value / totalByteSize,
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

            sourceDirectory.CreateDirectory();

            var swarmFile = uFileProvider.BuildNewUFile(fileUri);
            for (int i = 1; ; i++)
            {
                try
                {
                    //the copy has its name once it is complete: one that is there is whole
                    await uFileProvider.ToLocalUFileAsync(
                        swarmFile,
                        outputUUri: GetReadableUri(fileUri, sourceDirectory),
                        progress: new DownloadProgress(
                            ioService,
                            $"Downloading {fileUri}",
                            timeProvider,
                            await swarmFile.GetByteSizeAsync(cancellationToken: cancellationToken)),
                        cancellationToken: cancellationToken);
                    break;
                }
                catch (Exception e) when (
                    i < CommonConsts.DownloadMaxRetry &&
                    !cancellationToken.IsCancellationRequested &&
                    e.FindSessionEnded() is null)
                {
                    ioService.WriteException(e);
                    ioService.WriteLine("Failed. Retry...");
                    await Task.Delay(CommonConsts.DownloadTimespanRetry, cancellationToken);
                }
            }

            ioService.WriteLine($"Downloaded {fileUri}");
        }

        /// <summary>
        /// The uri that FFmpeg reads a file from: the one of its copy when it is on Swarm, else its own
        /// </summary>
        public BasicUUri GetReadableUri(UUri fileUri, SourceDirectory sourceDirectory)
        {
            ArgumentNullException.ThrowIfNull(fileUri);
            ArgumentNullException.ThrowIfNull(sourceDirectory);

            //named after the address: a video of a json list keeps its directory when the list changes its source. With
            //its extension
            return fileUri as BasicUUri ?? new BasicUUri(
                Path.Combine(
                    sourceDirectory.DirPath,
                    $"swarm_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fileUri.OriginalUri)))}" +
                    FileExtensionRegex().Match(fileUri.OriginalUri).Value),
                UUriKind.LocalAbsolute);
        }
    }
}
