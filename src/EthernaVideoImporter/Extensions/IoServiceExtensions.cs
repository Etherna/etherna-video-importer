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
using Etherna.SwarmSdk.Services;
using System;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Extensions
{
    internal static class IoServiceExtensions
    {
        // Methods.
        /// <summary>
        /// Download something, again after a failure that another attempt can overcome, which is written: one of the
        /// network, or an answer that can change. A content that is not valid fails at once
        /// </summary>
        public static async Task<T> RetryDownloadAsync<T>(
            this IIoService ioService,
            Func<Task<T>> downloadAsync,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(downloadAsync);
            ArgumentNullException.ThrowIfNull(ioService);

            for (int i = 1; ; i++)
            {
                try
                {
                    return await downloadAsync();
                }
                catch (Exception e) when (
                    i < CommonConsts.DownloadMaxRetry &&
                    UploadRetrier.IsTransientError(e) &&
                    !cancellationToken.IsCancellationRequested &&
                    e.FindSessionEnded() is null)
                {
                    ioService.WriteException(e);
                    ioService.WriteLine("Failed. Retry...");
                    await Task.Delay(CommonConsts.DownloadTimespanRetry, cancellationToken);
                }
            }
        }

        /// <summary>
        /// Write the progress of a download, with the time left it estimates
        /// </summary>
        /// <param name="ioService">The io service</param>
        /// <param name="message">What is downloaded</param>
        /// <param name="progressStatus">The downloaded part, from 0 to 1</param>
        /// <param name="totalSizeMB">The size of the whole download</param>
        /// <param name="elapsedTime">The time since the download started</param>
        public static void WriteDownloadProgress(
            this IIoService ioService,
            string message,
            double progressStatus,
            double totalSizeMB,
            TimeSpan elapsedTime)
        {
            ArgumentNullException.ThrowIfNull(ioService);

            // Calculate ETA.
            TimeSpan? eta = null;
            if (progressStatus != 0)
            {
                var totalRequiredTime = TimeSpan.FromSeconds(elapsedTime.TotalSeconds / progressStatus);
                eta = totalRequiredTime - elapsedTime;
            }

            // Print update.
            var strBuilder = new StringBuilder();

            strBuilder.Append(CultureInfo.InvariantCulture,
                $"{message} ({(progressStatus * 100):N2}%) {progressStatus * totalSizeMB:N2}MB of {totalSizeMB:N2}MB.");

            if (eta is not null)
                strBuilder.Append(CultureInfo.InvariantCulture, $" ETA: {eta.Value.ToDurationString()}");

            ioService.WriteProgress(strBuilder.ToString());
        }
    }
}
