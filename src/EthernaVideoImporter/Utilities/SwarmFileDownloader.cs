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
        {
            // Consts.
            private const double BytesPerMB = 1024 * 1024;

            // Fields.
            private long reportedPercentage = -1;
            private readonly DateTimeOffset startDateTime = timeProvider.GetUtcNow();

            // Methods.
            public void Report(long downloadedByteSize)
            {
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
        private const int BufferSize = 1024 * 1024;
        [GeneratedRegex(@"\.[A-Za-z0-9]{1,8}$")]
        private static partial Regex FileExtensionRegex();
        private const string TemporaryFileExtension = ".tmp";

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
                ioService.WriteLine($"{fileUri.ToUserString()} already downloaded by a run before");
                return;
            }

            await RetryAsync(
                async () =>
                {
                    var byteSize = await uFileProvider.BuildNewUFile(fileUri).GetByteSizeAsync(
                        cancellationToken: cancellationToken);
                    await DownloadFileAsync(
                        fileUri,
                        byteSize,
                        new DownloadProgress(ioService, $"Downloading {fileUri.ToUserString()}", timeProvider, byteSize).Report,
                        sourceDirectory,
                        cancellationToken);
                },
                cancellationToken);
            ioService.WriteLine($"Downloaded {fileUri.ToUserString()}");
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

        // Helpers.
        private async Task DownloadFileAsync(
            UUri fileUri,
            long byteSize,
            Action<long> reportDownloadedByteSize,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            sourceDirectory.CreateDirectory();

            //in one move: a file that is there with its name is complete
            var filePath = GetReadableUri(fileUri, sourceDirectory).OriginalUri;
            var temporaryFilePath = filePath + TemporaryFileExtension;
            try
            {
                await using var swarmStream = (await uFileProvider.BuildNewUFile(fileUri).ReadToStreamAsync(
                    cancellationToken: cancellationToken)).Stream;
                await using (var fileStream = new FileStream(temporaryFilePath, FileMode.Create, FileAccess.Write))
                {
                    var buffer = new byte[BufferSize];
                    var downloadedByteSize = 0L;
                    int readSize;
                    while ((readSize = await swarmStream.ReadAsync(buffer, cancellationToken)) != 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, readSize), cancellationToken);
                        downloadedByteSize += readSize;
                        reportDownloadedByteSize(downloadedByteSize);
                    }

                    //a connection closed early can end the stream with no error
                    if (downloadedByteSize != byteSize)
                        throw new IOException(
                            $"Downloaded {downloadedByteSize} byte of {byteSize} of {fileUri.ToUserString()}");
                }
                File.Move(temporaryFilePath, filePath);
            }
            catch
            {
                File.Delete(temporaryFilePath);
                throw;
            }
        }

        private async Task RetryAsync(Func<Task> downloadAsync, CancellationToken cancellationToken)
        {
            for (int i = 1; ; i++)
            {
                try
                {
                    await downloadAsync();
                    return;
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
        }
    }
}
