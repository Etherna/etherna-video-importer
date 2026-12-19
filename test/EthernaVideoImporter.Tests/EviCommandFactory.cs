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

using Etherna.CliHelper;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.VideoImporter.Commands;
using Etherna.VideoImporter.Commands.Evi;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Etherna.VideoImporter.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// Builds the evi command on the tree of its commands, as the program registers it, with the importer of the
    /// test and providers built on mocks
    /// </summary>
    internal static class EviCommandFactory
    {
        // Methods.
        public static JsonListVideoProvider BuildJsonListVideoProvider() =>
            new(
                Mock.Of<IEncodingService>(),
                Mock.Of<IFFmpegService>(),
                Microsoft.Extensions.Options.Options.Create(new JsonListVideoProviderOptions()),
                Mock.Of<IUFileProvider>(),
                Mock.Of<IYoutubeDownloader>());

        public static YouTubeVideoProvider BuildYouTubeVideoProvider() =>
            new(
                Mock.Of<IIoService>(),
                Microsoft.Extensions.Options.Options.Create(new YouTubeVideoProviderOptions()),
                Mock.Of<IYoutubeDownloader>());

        public static EviCommand Create(
            IIoService ioService,
            IVideoImporterService importer,
            JsonListVideoProvider? jsonListVideoProvider = null,
            YouTubeVideoProvider? youTubeVideoProvider = null,
            IAppVersionService? appVersionService = null,
            ImportOutcome? importOutcome = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton(appVersionService ?? Mock.Of<IAppVersionService>());
            services.AddSingleton(importer);
            services.AddSingleton(importOutcome ?? new ImportOutcome());
            services.AddSingleton(jsonListVideoProvider ?? BuildJsonListVideoProvider());
            services.AddSingleton(youTubeVideoProvider ?? BuildYouTubeVideoProvider());
            services.AddCliHelper(ioService)
                .AddCommand<EviCommand>(evi => evi
                    .AddCommand<JsonCommand>()
                    .AddCommand<YouTubeCommand>());

            return services.BuildServiceProvider().GetRequiredService<EviCommand>();
        }
    }
}
