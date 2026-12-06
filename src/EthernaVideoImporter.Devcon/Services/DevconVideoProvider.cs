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
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Models.Domain.Directories;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Core.Utilities;
using Etherna.VideoImporter.Devcon.Models.Domain;
using Etherna.VideoImporter.Devcon.Models.JsonDto;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Devcon.Services
{
    internal sealed class DevconVideoProvider(
        IIoService ioService,
        IYoutubeDownloader youtubeDownloader)
        : IVideoProvider
    {
        // Properties.
        public string SourceName => "devcon";

        // Methods.
        public Task<Video> BuildVideoFromMetadataAsync(
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory) =>
            youtubeDownloader.BuildVideoFromMetadataAsync(
                true,
                videoMetadata as DevconFileVideoMetadata ?? throw new ArgumentException($"Metadata bust be of type {nameof(DevconFileVideoMetadata)}", nameof(videoMetadata)),
                projectDirectory);

        public async Task<SourceListing> GetVideosMetadataAsync(
            IEnumerable<string> sourceUris,
            WorkingDirectory workingDirectory)
        {
            var devconSourceFolderPath = sourceUris.Single();
            var jsonFilesPaths = Directory.GetFiles(devconSourceFolderPath, "*.json", SearchOption.AllDirectories);

            ioService.WriteLine($"Found {jsonFilesPaths.Length} videos");

            var videosMetadata = new List<VideoMetadataBase>();
            foreach (var (jsonFilePath, i) in jsonFilesPaths.Select((f, i) => (f, i)))
            {
                var jsonFileRelativePath = Path.GetRelativePath(devconSourceFolderPath, jsonFilePath);

                ioService.WriteLine($"File #{i + 1} of {jsonFilesPaths.Length}: {jsonFileRelativePath}");

                try
                {
                    var content = await File.ReadAllTextAsync(jsonFilePath);
                    var videoDataInfoDto = JsonSerializer.Deserialize<DevconFileDto>(content) ??
                                           throw new InvalidDataException("Invalid Json metadata");

                    ioService.WriteLine($"\tParsed video with title: {videoDataInfoDto.Title}");

                    //a talk without a YouTube video is not a video of the source
                    if (string.IsNullOrEmpty(videoDataInfoDto.YoutubeId))
                        continue;

                    videosMetadata.Add(new DevconFileVideoMetadata(
                        videoDataInfoDto.Title,
                        videoDataInfoDto.Description,
                        jsonFilePath,
                        jsonFileRelativePath,
                        youtubeDownloader,
                        videoDataInfoDto.YoutubeId,
                        string.IsNullOrWhiteSpace(videoDataInfoDto.SwarmHash) ?
                            (SwarmHash?)null :
                            new SwarmHash(videoDataInfoDto.SwarmHash),
                        this));
                }
                catch (Exception ex)
                {
                    ioService.WriteErrorLine($"Error parsing metadata from file \"{jsonFilePath}\"");
                    ioService.WriteException(ex);

                    //the file is still in the archive: its video stays in the source, and fails its import
                    videosMetadata.Add(new DevconUnreadableFileVideoMetadata(jsonFileRelativePath, ex, this));
                }
            }

            return new SourceListing(this, videosMetadata);
        }

        public bool HasSourceName(string sourceProviderName) => sourceProviderName == SourceName;
    }
}
