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

using Etherna.Authentication.Native;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Gateway.Clients;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Services;
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Models.FFmpeg;
using Etherna.VideoImporter.Core.Options;
using Etherna.VideoImporter.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using System;
using System.Net.Http;
using Xunit;

namespace Etherna.VideoImporter.Core
{
    public class ServiceCollectionExtensionsTest
    {
        // Tests.
        [Fact]
        public void AddCoreServices_ConfiguresEveryOptions()
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();

            // Assert.
            Assert.True(serviceProvider.GetRequiredService<IOptions<CleanerVideoServiceOptions>>().Value.IsDryRun);
            Assert.True(serviceProvider.GetRequiredService<IOptions<EncoderServiceOptions>>().Value.IncludeAudioTrack);

            var ffMpegOptions = serviceProvider.GetRequiredService<IOptions<FFmpegServiceOptions>>().Value;
            Assert.Equal(FFmpegBitrateReduction.High, ffMpegOptions.BitrateReduction);
            Assert.Equal("/custom/ffmpeg", ffMpegOptions.CustomFFmpegFolderPath);
            Assert.Equal(FFmpegH264Preset.Slow, ffMpegOptions.Preset);

            var importerOptions = serviceProvider.GetRequiredService<IOptions<EthernaVideoImporterOptions>>().Value;
            Assert.Equal("my-api-key", importerOptions.ApiKey);
            Assert.Equal("/custom/working-directory", importerOptions.CustomWorkingDirectory);

            var uploaderOptions = serviceProvider.GetRequiredService<IOptions<VideoUploaderServiceOptions>>().Value;
            Assert.True(uploaderOptions.AcceptPurchaseOfAllBatches);
            Assert.True(uploaderOptions.IsDryRun);
            Assert.Equal(TimeSpan.FromDays(7), uploaderOptions.TtlPostageStamp);
        }

        [Theory]
        [InlineData(typeof(IAppVersionService), typeof(AppVersionService))]
        [InlineData(typeof(IChunkService), typeof(ChunkService))]
        [InlineData(typeof(ICleanerVideoService), typeof(CleanerVideoService))]
        [InlineData(typeof(IEncodingService), typeof(EncodingService))]
        [InlineData(typeof(IEthernaVideoImporter), typeof(EthernaVideoImporter))]
        [InlineData(typeof(IGatewayService), typeof(GatewayService))]
        [InlineData(typeof(Hasher), typeof(Hasher))]
        [InlineData(typeof(IHlsService), typeof(HlsService))]
        [InlineData(typeof(IMigrationService), typeof(MigrationService))]
        [InlineData(typeof(IVideoManifestService), typeof(VideoManifestService))]
        [InlineData(typeof(IVideoUploaderService), typeof(VideoUploaderService))]
        public void AddCoreServices_RegistersTheTransientServices(Type serviceType, Type implementationType)
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();

            // Action.
            var firstInstance = serviceProvider.GetRequiredService(serviceType);
            var secondInstance = serviceProvider.GetRequiredService(serviceType);

            // Assert.
            Assert.IsType(implementationType, firstInstance);
            Assert.NotSame(firstInstance, secondInstance);
        }

        [Theory]
        [InlineData(typeof(IFFmpegService), typeof(FFmpegService))]
        [InlineData(typeof(ImportOutcome), typeof(ImportOutcome))] //the importer records it, the program reads it
        [InlineData(typeof(IUFileProvider), typeof(UFileProvider))]
        public void AddCoreServices_RegistersTheSingletonServices(Type serviceType, Type implementationType)
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();

            // Action.
            var firstInstance = serviceProvider.GetRequiredService(serviceType);
            var secondInstance = serviceProvider.GetRequiredService(serviceType);

            // Assert.
            Assert.IsType(implementationType, firstInstance);
            Assert.Same(firstInstance, secondInstance);
        }

        [Fact]
        public void AddCoreServices_RegistersAUFileProviderReadingAlsoSwarmFiles()
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();
            var uFileProvider = serviceProvider.GetRequiredService<IUFileProvider>();

            // Action.
            var swarmUFile = uFileProvider.BuildNewUFile(new SwarmUUri(TestData.BuildReference(1).ToString()));

            // Assert.
            Assert.IsType<SwarmUFile>(swarmUFile);
        }

        // Helpers.
        private static ServiceProvider BuildServiceProvider()
        {
            var services = new ServiceCollection();

            //the services each executable registers beside the core ones
            services.AddSingleton(Mock.Of<IEthernaSignInService>());
            services.AddSingleton(Mock.Of<IEthernaUserGatewayClient>());
            services.AddSingleton(Mock.Of<IEthernaUserIndexClient>());
            services.AddSingleton(Mock.Of<IHttpClientFactory>());
            services.AddSingleton(Mock.Of<IIoService>());
            services.AddSingleton(Mock.Of<IResultReporterService>());
            services.AddSingleton(Mock.Of<ISwarmClient>());
            services.AddSingleton(Mock.Of<IVideoProvider>());

            services.AddCoreServices(
                importerOptions =>
                {
                    importerOptions.ApiKey = "my-api-key";
                    importerOptions.CustomWorkingDirectory = "/custom/working-directory";
                },
                cleanerOptions => cleanerOptions.IsDryRun = true,
                encoderOptions => encoderOptions.IncludeAudioTrack = true,
                ffMpegOptions =>
                {
                    ffMpegOptions.BitrateReduction = FFmpegBitrateReduction.High;
                    ffMpegOptions.CustomFFmpegFolderPath = "/custom/ffmpeg";
                    ffMpegOptions.Preset = FFmpegH264Preset.Slow;
                },
                uploaderOptions =>
                {
                    uploaderOptions.AcceptPurchaseOfAllBatches = true;
                    uploaderOptions.IsDryRun = true;
                    uploaderOptions.TtlPostageStamp = TimeSpan.FromDays(7);
                });

            return services.BuildServiceProvider();
        }
    }
}
