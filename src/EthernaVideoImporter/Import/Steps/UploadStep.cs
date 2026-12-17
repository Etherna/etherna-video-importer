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

using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import.Steps
{
    /// <summary>
    /// Upload a video, or the manifest alone of a video whose files stay on Swarm, and publish it on the index
    /// </summary>
    internal sealed class UploadStep(IVideoUploaderService videoUploaderService) : ImportStepBase("upload")
    {
        // Methods.
        public override bool IsNeededBy(VideoImport import) => true;

        public override async Task RunAsync(VideoImport import, ImportRun run, CancellationToken cancellationToken)
        {
            var video = import.Video!;
            video.EthernaIndexId = import.IndexedVideo?.Id;
            video.FirstCreatedAt = import.LastValidManifest?.Manifest?.CreatedAt;
            video.IndexedSourceVideoId = import.IndexedVideo?.PersonalData?.SourceVideoId;

            if (import.IsManifestOnly)
            {
                await videoUploaderService.UploadVideoAsync(
                    video,
                    isContentUploaded: true,
                    run.FundPinning,
                    run.FundDownload,
                    run.UserEthAddress,
                    import.ProjectDirectory!,
                    cancellationToken,
                    import.IndexedVideo!.BatchId);

                import.Result = VideoImportResultSucceeded.ManifestUpdated(
                    import.SourceMetadata,
                    import.IndexedVideo.Id,
                    video.EthernaPermalinkReference!.Value);
                return;
            }

            await videoUploaderService.UploadVideoAsync(
                video,
                isContentUploaded: false,
                run.FundPinning,
                run.FundDownload,
                run.UserEthAddress,
                import.ProjectDirectory!,
                cancellationToken);

            import.Result = VideoImportResultSucceeded.FullUploaded(
                import.SourceMetadata,
                video.EthernaIndexId!,
                video.EthernaPermalinkReference!.Value);
        }
    }
}
