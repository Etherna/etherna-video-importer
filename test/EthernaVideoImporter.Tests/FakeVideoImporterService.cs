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

using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// An importer that imports nothing: it records each import, with the options that its services are built with
    /// </summary>
    internal sealed class FakeVideoImporterService(
        ICollection<FakeVideoImporterService.Import> imports,
        IServiceProvider services)
        : IVideoImporterService
    {
        // Classes.
        public sealed record Import(
            IVideoProvider VideoProvider,
            object? Source,
            CancellationToken CancellationToken,
            CleanerVideoServiceOptions CleanerOptions,
            FFmpegServiceOptions FFmpegOptions,
            VideoImporterServiceOptions ImporterOptions,
            JsonListVideoProviderOptions JsonListProviderOptions,
            JsonResultReporterOptions ReporterOptions,
            SwarmHlsServiceOptions SwarmHlsOptions,
            VideoUploaderServiceOptions UploaderOptions,
            YoutubeClientOptions YoutubeClientOptions,
            YouTubeVideoProviderOptions YouTubeProviderOptions);

        // Methods.
        public Task RunAsync<TSource>(
            IVideoProvider<TSource> videoProvider,
            TSource source,
            CancellationToken cancellationToken)
        {
            imports.Add(new Import(
                videoProvider,
                source,
                cancellationToken,
                services.GetRequiredService<CleanerVideoServiceOptions>(),
                services.GetRequiredService<FFmpegServiceOptions>(),
                services.GetRequiredService<VideoImporterServiceOptions>(),
                services.GetRequiredService<JsonListVideoProviderOptions>(),
                services.GetRequiredService<JsonResultReporterOptions>(),
                services.GetRequiredService<SwarmHlsServiceOptions>(),
                services.GetRequiredService<VideoUploaderServiceOptions>(),
                services.GetRequiredService<YoutubeClientOptions>(),
                services.GetRequiredService<YouTubeVideoProviderOptions>()));
            return Task.CompletedTask;
        }
    }
}
