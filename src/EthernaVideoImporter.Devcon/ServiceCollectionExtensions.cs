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

using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Services;
using Etherna.VideoImporter.Core.Utilities;
using Etherna.VideoImporter.Devcon.Commands;
using Etherna.VideoImporter.Devcon.Options;
using Etherna.VideoImporter.Devcon.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using YoutubeExplode;

namespace Etherna.VideoImporter.Devcon
{
    internal static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Add the services of the import, configured with the options of the evid command
        /// </summary>
        public static void AddImporterServices(
            this IServiceCollection services,
            EvidCommandOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            // Add core services.
            services.AddCoreServices(
                videoImporterOptions =>
                {
                    videoImporterOptions.ApiKey = options.ApiKey.Value;
                    videoImporterOptions.CustomWorkingDirectory = options.CustomWorkingDirectory.Value;
                },
                cleanerOptions =>
                {
                    cleanerOptions.IsDryRun = options.IsDryRun.IsFound;
                },
                encoderOptions =>
                {
                    encoderOptions.IncludeAudioTrack = false; //temporary disabled until https://etherna.atlassian.net/browse/EVI-21
                },
                ffMpegOptions =>
                {
                    ffMpegOptions.BitrateReduction = options.BitrateReduction.Value;
                    ffMpegOptions.CustomFFmpegFolderPath = options.CustomFFmpegFolderPath.Value;
                    ffMpegOptions.Preset = options.FFmpegPreset.Value;
                },
                uploaderOptions =>
                {
                    uploaderOptions.AcceptPurchaseOfAllBatches = options.AutoPurchaseBatches.IsFound;
                    uploaderOptions.IsDryRun = options.IsDryRun.IsFound;
                    uploaderOptions.TtlPostageStamp = TimeSpan.FromDays(options.TtlPostageStamp.Value);
                });

            // Add source provider.
            services.AddTransient<IYoutubeClient>(_ => new YoutubeClient(
                options.YouTubeCookiesFilePath.Value is { } cookiesFilePath ? YoutubeCookiesParser.ParseFile(cookiesFilePath) :
                options.YouTubeCookies.Value is { } cookies ? YoutubeCookiesParser.Parse(cookies) :
                []));
            services.AddTransient<IYoutubeDownloader, YoutubeDownloader>();
            services.AddTransient<DevconVideoProvider>();

            // Add result reporter.
            services.Configure<DevconResultReporterOptions>(reporterOptions =>
            {
                reporterOptions.IsDryRun = options.IsDryRun.IsFound;
            });
            services.AddTransient<IResultReporterService, DevconResultReporterService>();
        }
    }
}
