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

using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.UniversalFiles.Extensions;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Services;
using Etherna.VideoImporter.Commands;
using Etherna.VideoImporter.Import;
using Etherna.VideoImporter.Import.Steps;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Etherna.VideoImporter.Utilities;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Net.Http;
using YoutubeExplode;

namespace Etherna.VideoImporter
{
    internal static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Add the services of the import, configured with the options of the evi command
        /// </summary>
        public static void AddImporterServices(
            this IServiceCollection services,
            EviCommandOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            // Configure the options of the import.
            services.Configure<CleanerVideoServiceOptions>(cleanerOptions =>
            {
                cleanerOptions.IsDryRun = options.IsDryRun.IsFound;
            });
            services.Configure<VideoImporterServiceOptions>(videoImporterOptions =>
            {
                videoImporterOptions.ApiKey = options.ApiKey.Value;
                videoImporterOptions.CustomWorkingDirectory = options.CustomWorkingDirectory.Value;
            });
            services.Configure<FFmpegServiceOptions>(ffMpegOptions =>
            {
                ffMpegOptions.BitrateReduction = options.BitrateReduction.Value;
                ffMpegOptions.CustomFFmpegFolderPath = options.CustomFFmpegFolderPath.Value;
                ffMpegOptions.Preset = options.FFmpegPreset.Value;
            });
            services.Configure<VideoUploaderServiceOptions>(uploaderOptions =>
            {
                uploaderOptions.AcceptPurchaseOfAllBatches = options.AutoPurchaseBatches.IsFound;
                uploaderOptions.IsDryRun = options.IsDryRun.IsFound;
                uploaderOptions.TtlPostageStamp = TimeSpan.FromDays(options.TtlPostageStamp.Value);
            });

            // Add the services of the import.
            services.AddTransient<IAppVersionService, AppVersionService>();
            services.AddTransient<IChunkService, ChunkService>();
            services.AddTransient<ICleanerVideoService, CleanerVideoService>();
            services.AddTransient<IEncodingService, EncodingService>();
            services.AddTransient<IGatewayService, GatewayService>();
            services.AddTransient<Hasher>();
            services.AddTransient<IHlsService, HlsService>();
            services.AddTransient<IReceiptService, ReceiptService>();
            services.AddTransient<IVideoImporterService, VideoImporterService>();
            services.AddTransient<IVideoManifestService, VideoManifestService>();
            services.AddTransient<IVideoMappingService, VideoMappingService>();
            services.AddTransient<IVideoUploaderService, VideoUploaderService>();
            services.AddSingleton<IFFmpegService, FFmpegService>();
            services.AddSingleton<ImportOutcome>(); //read by the program, after the run, for its exit code
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IUFileProvider>(sp =>
            {
                var beeClient = sp.GetRequiredService<ISwarmClient>();
                var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();

                var provider = new UFileProvider(httpClientFactory);
                provider.UseSwarmUFiles(beeClient);
                return provider;
            });

            // Add the steps of the import, in their pipeline.
            services.AddTransient<CheckStep>();
            services.AddTransient<ContentChunksStep>();
            services.AddTransient<DownloadStep>();
            services.AddTransient<EncodingStep>();
            services.AddTransient<ImportPipeline>();
            services.AddTransient<UploadStep>();
            services.AddTransient<UploadWaitingStep>();

            // Add youtube services, also a json list can take its videos from it.
            services.AddTransient<IYoutubeClient>(_ => new YoutubeClient(
                options.YouTubeCookiesFilePath.Value is { } cookiesFilePath ? YoutubeCookiesParser.ParseFile(cookiesFilePath) :
                options.YouTubeCookies.Value is { } cookies ? YoutubeCookiesParser.Parse(cookies) :
                []));
            services.AddTransient<IYoutubeDownloader, YoutubeDownloader>();

            // Add source providers.
            services.Configure<JsonListVideoProviderOptions>(providerOptions =>
            {
                providerOptions.ImportAutogeneratedSubtitles = options.ImportAutogeneratedSubtitles.IsFound;
            });
            services.Configure<YouTubeVideoProviderOptions>(providerOptions =>
            {
                providerOptions.ImportAutogeneratedSubtitles = options.ImportAutogeneratedSubtitles.IsFound;
            });
            services.AddTransient<JsonListVideoProvider>();
            services.AddTransient<YouTubeVideoProvider>();

            // Add result reporter.
            services.Configure<JsonResultReporterOptions>(reporterOptions =>
            {
                reporterOptions.OutputFilePath = options.OutputFilePath.Value;
            });
            services.AddTransient<IResultReporterService, JsonResultReporterService>();
        }
    }
}
