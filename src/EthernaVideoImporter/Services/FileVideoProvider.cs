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
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Utilities;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// The video of a file alone, local, online or on Swarm, with the texts given with it, or else by the user
    /// </summary>
    internal sealed class FileVideoProvider(
        IEncodingService encodingService,
        IFFmpegService ffMpegService,
        IIoService ioService,
        SwarmFileDownloader swarmFileDownloader,
        SwarmHlsService swarmHlsService)
        : FileVideoProviderBase(encodingService, swarmHlsService), IVideoProvider<FileVideoSource>
    {
        // Methods.
        /// <summary>
        /// List the video of the file without reading it, asking the user for the texts not given with it
        /// </summary>
        public Task<SourceListing> GetVideosMetadataAsync(
            FileVideoSource source,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);

            //a wrong file is told before asking its texts
            var videoUri = ParseFileUri(source.VideoUri);
            var thumbnailUri = source.ThumbnailUri is null ? null : ParseFileUri(source.ThumbnailUri);
            var title = source.Title ?? ReadText("title", "--title", cancellationToken);
            var description = source.Description ?? ReadText("description", "--description", cancellationToken);

            return Task.FromResult<SourceListing>(new FileSourceListing(
                this,
                [
                    new FileVideoMetadata(
                        videoUri.ToString(),
                        title,
                        description,
                        null,
                        videoUri,
                        thumbnailUri,
                        ffMpegService,
                        swarmFileDownloader,
                        this,
                        videoUri.UriKind == UUriKind.LocalAbsolute ? Path.GetDirectoryName(videoUri.OriginalUri) : null)
                ]));
        }

        // Helpers.
        private static UUri ParseFileUri(string fileUri)
        {
            if (!UUri.TryParse(fileUri, out var uri))
                throw new CommandLineException(
                    $"'{fileUri}' is not a path, a url, or the address of a file on Swarm (bzz://REFERENCE[/PATH]).");

            var absoluteUri = uri.ToAbsoluteUri(UUriKind.Local | UUriKind.OnlineAbsolute);
            if (absoluteUri.UriKind == UUriKind.LocalAbsolute && !File.Exists(absoluteUri.OriginalUri))
                throw new CommandLineException($"There is no file at '{absoluteUri.OriginalUri}'.");

            return absoluteUri;
        }

        /// <summary>
        /// Ask the user for a text of the video, again while the answer is blank
        /// </summary>
        /// <param name="name">The name of the text, in the question</param>
        /// <param name="optionName">The option giving the text, which an input with no answer is told</param>
        /// <param name="cancellationToken">The cancellation of the run, canceling the question once answered</param>
        /// <exception cref="CommandLineException">The input ends before an answer: the text has to come from the
        /// args</exception>
        private string ReadText(string name, string optionName, CancellationToken cancellationToken)
        {
            string? text;
            do
            {
                ioService.WriteLine($"Write the {name} of the video:");
                text = ioService.ReadLine();
                cancellationToken.ThrowIfCancellationRequested();
            } while (text is not null && string.IsNullOrWhiteSpace(text));

            return text ?? throw new CommandLineException(
                $"The input ended before the {name} of the video: give it with {optionName}.");
        }
    }
}
