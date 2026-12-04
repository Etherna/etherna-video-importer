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

using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Utilities;
using Etherna.VideoImporter.Models.Domain;
using System;

namespace Etherna.VideoImporter.Models.ResultDtos
{
    /// <summary>
    /// A line of the results of a run: the result of the import of a video, or of its removal from the index. Every
    /// line has the same keys, in the same order, null when they don't apply.
    /// </summary>
    internal sealed class VideoResultDto
    {
        // Consts.
        public const string FailedOutcome = "failed";
        public const string ImportedOutcome = "imported";
        public const string MissingRemoval = "missing";
        public const string RemovedOutcome = "removed";
        public const string SkippedOutcome = "skipped";
        public const string UnrecognizedRemoval = "unrecognized";
        public const string UpdatedOutcome = "updated";

        // Constructors.
        public VideoResultDto(VideoImportResultBase result)
        {
            ArgumentNullException.ThrowIfNull(result);

            CompletedDateTimeUtc = result.CompletedDateTime;
            SourceMetadata = result.SourceMetadata switch
            {
                JsonVideoMetadata jsonSource => new JsonSourceMetadataDto(jsonSource),
                YouTubeVideoMetadataBase ytSource => new YouTubeSourceMetadataDto(ytSource),
                _ => throw new InvalidOperationException()
            };
            switch (result)
            {
                case VideoImportResultFailed failedResult:
                    Error = failedResult.Exception?.Message;
                    Outcome = FailedOutcome;
                    break;
                case VideoImportResultSucceeded succeededResult:
                    IndexId = succeededResult.IndexId;
                    //a video uploaded again, forced or with a changed content, is imported as a new one
                    Outcome = succeededResult switch
                    {
                        { IsContentUploaded: true } => ImportedOutcome,
                        { IsManifestUploaded: true } => UpdatedOutcome,
                        _ => SkippedOutcome
                    };
                    SwarmReference = succeededResult.Reference.ToString();
                    break;
                default: throw new InvalidOperationException();
            }
        }

        public VideoResultDto(VideoRemovalResult result)
        {
            ArgumentNullException.ThrowIfNull(result);

            //a removed video is no more in the source, if it ever was
            CompletedDateTimeUtc = result.CompletedDateTime;
            Error = result.Exception?.Message;
            IndexId = result.IndexId;
            Outcome = result.IsRemoved ? RemovedOutcome : FailedOutcome;
            Removal = result.Reason switch
            {
                VideoRemovalReason.Missing => MissingRemoval,
                VideoRemovalReason.Unrecognized => UnrecognizedRemoval,
                _ => throw new InvalidOperationException()
            };
            SwarmReference = result.Reference?.ToString();
        }

        // Properties.
        //in the order of the keys of the line: the serializer writes them in their declaration order
        /// <summary>
        /// The outcome of the result: imported, updated, skipped, removed or failed
        /// </summary>
        public string Outcome { get; }

        /// <summary>
        /// The option removing the video, missing or unrecognized, null on the result of an import
        /// </summary>
        public string? Removal { get; }

        public DateTime CompletedDateTimeUtc { get; }

        /// <summary>
        /// The source of an imported video, null on the result of a removal
        /// </summary>
        public SourceMetadataDtoBase? SourceMetadata { get; }

        public string? IndexId { get; }

        /// <summary>
        /// The manifest of the video: the one published, or the last valid one of a removed video
        /// </summary>
        public string? SwarmReference { get; }

        public string? NormalIndexLink => IndexId is null ? null : UrlBuilder.BuildNormalIndexUrl(IndexId);
        public string? EmbeddedIndexLink => IndexId is null ? null : UrlBuilder.BuildEmbeddedIndexUrl(IndexId);
        public string? NormalPermalink => SwarmReference is null ? null : UrlBuilder.BuildNormalPermalinkUrl(SwarmReference);
        public string? EmbeddedPermalink => SwarmReference is null ? null : UrlBuilder.BuildEmbeddedPermalinkUrl(SwarmReference);

        /// <summary>
        /// The message of the exception of a failed result
        /// </summary>
        public string? Error { get; }
    }
}
