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
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    internal sealed class CleanerVideoService(
        IEthernaUserIndexClient ethernaIndexClient,
        IGatewayService gatewayService,
        Hasher hasher,
        IIoService ioService,
        IOptions<CleanerVideoServiceOptions> options)
        : ICleanerVideoService
    {
        // Fields.
        private readonly CleanerVideoServiceOptions options = options.Value;
        
        // Methods.
        public IAsyncEnumerable<VideoRemovalResult> DeleteExogenousVideosAsync(
            IEnumerable<IndexedVideo> indexedVideos,
            bool unpinRemovedVideos,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(indexedVideos);

            // From all indexed videos, select only videos where:
            // - The index has a valid manifest of the video   (it gives the personal data from it: without one,
            //                                                  the video can be of this importer too)
            // - Importer was not this same client             (not remove videos of this importer)
            return RemoveVideosFromIndexAsync(
                "Start removing videos not generated with this tool",
                indexedVideos.Where(v =>
                    v.LastValidManifestReference is not null &&
                    v.PersonalData?.ClientName != CommonConsts.ImporterIdentifier),
                VideoRemovalReason.Unrecognized,
                unpinRemovedVideos,
                cancellationToken);
        }

        public IAsyncEnumerable<VideoRemovalResult> DeleteVideosRemovedFromSourceAsync(
            SourceListing sourceListing,
            IEnumerable<IndexedVideo> indexedVideos,
            bool unpinRemovedVideos,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(indexedVideos);
            ArgumentNullException.ThrowIfNull(sourceListing);

            // From all indexed videos, select only videos where:
            // - Importer was this same client                         (not remove videos from other importers)
            // - The sources of the run own the video                  (not remove videos from other sources)
            // - No video listed by the sources is the one published   (has been removed from source)
            return RemoveVideosFromIndexAsync(
                "Start removing videos deleted from source",
                indexedVideos.Where(indexedVideo =>
                    indexedVideo.PersonalData is { ClientName: CommonConsts.ImporterIdentifier } personalData &&
                    sourceListing.Owns(personalData) &&
                    !sourceListing.VideosMetadata.Any(sourceMetadata => sourceMetadata.IsSourceOf(personalData, hasher))),
                VideoRemovalReason.Missing,
                unpinRemovedVideos,
                cancellationToken);
        }

        // Helpers.
        /// <summary>
        /// Remove the videos from the index, giving the result of each one as soon as it completes. The arguments
        /// are verified when the public method is called, the videos are selected when the removals start.
        /// </summary>
        private async IAsyncEnumerable<VideoRemovalResult> RemoveVideosFromIndexAsync(
            string startMessage,
            IEnumerable<IndexedVideo> indexedVideos,
            VideoRemovalReason reason,
            bool unpinRemovedVideos,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            ioService.WriteLine(startMessage);

            foreach (var indexedVideo in indexedVideos)
            {
                //a canceled run removes no other video
                cancellationToken.ThrowIfCancellationRequested();

                var (result, sessionEndedException) = await RemoveFromIndexAsync(
                    indexedVideo,
                    reason,
                    unpinRemovedVideos,
                    cancellationToken);
                yield return result;

                //no other video can be removed when the session is over
                if (sessionEndedException is not null)
                    ExceptionDispatchInfo.Throw(sessionEndedException);
            }
        }

        /// <summary>
        /// Remove a video from the index, and unpin its last valid manifest when required. An exception that ends
        /// the session is returned with the result, to be thrown after it: it is not written here, the run writes it
        /// when it stops. A canceled run gives no result: the cancellation goes up as it is.
        /// </summary>
        private async Task<(VideoRemovalResult Result, Exception? SessionEndedException)> RemoveFromIndexAsync(
            IndexedVideo indexedVideo,
            VideoRemovalReason reason,
            bool unpinRemovedVideos,
            CancellationToken cancellationToken)
        {
            // Remove video.
            try
            {
                if (!options.IsDryRun)
                    await ethernaIndexClient.OwnerRemoveVideoAsync(indexedVideo.Id, cancellationToken);

                ioService.WriteSuccessLine($"Video with index Id {indexedVideo.Id} removed");
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                var isSessionEnded = ex.FindSessionEnded() is not null;
                if (!isSessionEnded)
                {
                    ioService.WriteErrorLine($"Unable to remove video with index Id {indexedVideo.Id}");
                    ioService.WriteException(ex);
                }
                return (VideoRemovalResult.Failed(reason, indexedVideo, ex), isSessionEnded ? ex : null);
            }

            // Unpin manifest.
            //the video is out of the index also when the unpin fails, or ends the session
            Exception? unpinSessionEndedException = null;
            if (unpinRemovedVideos &&
                indexedVideo.LastValidManifestReference is not null)
            {
                try
                {
                    await TryDeletePinAsync(indexedVideo.LastValidManifestReference.Value, cancellationToken);
                }
                catch (Exception ex) when (ex.FindSessionEnded() is not null)
                {
                    unpinSessionEndedException = ex;
                }
            }

            return (VideoRemovalResult.Removed(reason, indexedVideo), unpinSessionEndedException);
        }

        private async Task TryDeletePinAsync(SwarmReference reference, CancellationToken cancellationToken)
        {
            try
            {
                await gatewayService.DeletePinAsync(reference, cancellationToken);
                ioService.WriteSuccessLine($"Resource with reference {reference} unpinned from gateway");
            }
            catch (Exception ex) when (ex.FindSessionEnded() is null && !cancellationToken.IsCancellationRequested)
            {
                ioService.WriteErrorLine($"Unable to unpin resource with reference {reference} from gateway");
                ioService.WriteException(ex);
            }
        }
    }
}
