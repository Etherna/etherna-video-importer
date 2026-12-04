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
using Etherna.VideoImporter.Core.Extensions;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Options;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Core.Services
{
    public sealed class CleanerVideoService(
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
        public async Task<int> DeleteExogenousVideosAsync(
            IEnumerable<IndexedVideo> indexedVideos,
            bool unpinRemovedVideos)
        {
            ArgumentNullException.ThrowIfNull(indexedVideos);

            ioService.WriteLine($"Start removing videos not generated with this tool");

            var exogenousVideos = indexedVideos.Where(v => v.PersonalData?.ClientName != CommonConsts.ImporterIdentifier);

            var deindexedVideos = 0;
            foreach (var video in exogenousVideos)
            {
                try
                {
                    await RemoveFromIndexAsync(video, unpinRemovedVideos);
                    deindexedVideos++;
                }
                catch (Exception ex) when (ex.FindSessionEnded() is null) //no other video can be removed when the session is over
                {
                    ioService.WriteErrorLine($"Impossible to remove from index video {video.Id}");
                    ioService.WriteException(ex);
                }
            }

            return deindexedVideos;
        }

        public async Task<int> DeleteVideosRemovedFromSourceAsync(
            SourceListing sourceListing,
            IEnumerable<IndexedVideo> indexedVideos,
            bool unpinRemovedVideos)
        {
            ArgumentNullException.ThrowIfNull(indexedVideos);
            ArgumentNullException.ThrowIfNull(sourceListing);

            ioService.WriteLine($"Start removing videos deleted from source");

            // From all indexed videos, select only videos where:
            // - Importer was this same client                         (not remove videos from other importers)
            // - The sources of the run own the video                  (not remove videos from other sources)
            // - No video listed by the sources is the one published   (has been removed from source)
            var sourceRemovedVideos = indexedVideos
                .Where(indexedVideo =>
                    indexedVideo.PersonalData is { ClientName: CommonConsts.ImporterIdentifier } personalData &&
                    sourceListing.Owns(personalData) &&
                    !sourceListing.VideosMetadata.Any(sourceMetadata => sourceMetadata.IsSourceOf(personalData, hasher)));

            var deindexedVideos = 0;
            foreach (var sourceRemovedVideo in sourceRemovedVideos)
            {
                try
                {
                    await RemoveFromIndexAsync(sourceRemovedVideo, unpinRemovedVideos);
                    deindexedVideos++;
                }
                catch (Exception ex) when (ex.FindSessionEnded() is null) //no other video can be removed when the session is over
                {
                    ioService.WriteErrorLine($"Impossible to remove from index video {sourceRemovedVideo.Id}");
                    ioService.WriteException(ex);
                }
            }

            return deindexedVideos;
        }

        // Helpers.
        private async Task RemoveFromIndexAsync(
            IndexedVideo indexedVideo,
            bool unpinRemovedVideos)
        {
            // Remove video.
            bool removeSucceeded = false;
            try
            {
                if (!options.IsDryRun)
                    await ethernaIndexClient.OwnerRemoveVideoAsync(indexedVideo.Id);
                removeSucceeded = true;

                ioService.WriteSuccessLine($"Video with index Id {indexedVideo.Id} removed");
            }
            catch (Exception ex) when (ex.FindSessionEnded() is null)
            {
                ioService.WriteErrorLine($"Unable to remove video with index Id {indexedVideo.Id}");
                ioService.WriteException(ex);
            }

            // Unpin manifest.
            if (removeSucceeded &&
                unpinRemovedVideos &&
                indexedVideo.LastValidManifestReference is not null)
                await TryDeletePinAsync(indexedVideo.LastValidManifestReference.Value);
        }

        private async Task TryDeletePinAsync(SwarmReference reference)
        {
            try
            {
                await gatewayService.DeletePinAsync(reference);
                ioService.WriteSuccessLine($"Resource with reference {reference} unpinned from gateway");
            }
            catch (Exception ex) when (ex.FindSessionEnded() is null)
            {
                ioService.WriteErrorLine($"Unable to unpin resource with reference {reference} from gateway");
                ioService.WriteException(ex);
            }
        }
    }
}
