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
using Etherna.VideoImporter.Import;
using Etherna.VideoImporter.Import.Steps;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System;
using System.Net.Http;
using Xunit;

namespace Etherna.VideoImporter
{
    public class ServiceCollectionExtensionsTest
    {
        // Tests.
        [Fact]
        public void AddImporterServices_BuildsTheServicesOfAnImportWithItsOptions()
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();
            using var firstScope = serviceProvider.CreateScope();
            using var secondScope = serviceProvider.CreateScope();

            // Action.
            firstScope.ServiceProvider.GetRequiredService<FFmpegServiceOptions>().Preset = FFmpegH264Preset.Slow;

            // Assert.
            //the encoding is asked to FFmpeg by another service of the same import
            Assert.Contains(
                "slow",
                firstScope.ServiceProvider.GetRequiredService<IEncodingService>().GetVideoEncodingSettings());
            Assert.Contains(
                "medium",
                secondScope.ServiceProvider.GetRequiredService<IEncodingService>().GetVideoEncodingSettings());
        }

        [Theory]
        [InlineData(typeof(DirectoryVideoProvider))]
        [InlineData(typeof(FileVideoProvider))]
        [InlineData(typeof(JsonListVideoProvider))]
        [InlineData(typeof(IVideoImporterService))]
        [InlineData(typeof(YouTubeVideoProvider))]
        public void AddImporterServices_RefusesToBuildAnImportOutOfItsScope(Type serviceType)
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();
            using var scope = serviceProvider.CreateScope();

            // Assert.
            //built out of it, it would work with the default options, whatever the args say
            Assert.Throws<InvalidOperationException>(() => serviceProvider.GetRequiredService(serviceType));
            Assert.NotNull(scope.ServiceProvider.GetRequiredService(serviceType));
        }

        [Theory]
        [InlineData(typeof(IAppVersionService), typeof(AppVersionService))]
        [InlineData(typeof(CheckStep), typeof(CheckStep))]
        [InlineData(typeof(IChunkService), typeof(ChunkService))]
        [InlineData(typeof(ICleanerVideoService), typeof(CleanerVideoService))]
        [InlineData(typeof(ContentChunksStep), typeof(ContentChunksStep))]
        [InlineData(typeof(DownloadStep), typeof(DownloadStep))]
        [InlineData(typeof(IEncodingService), typeof(EncodingService))]
        [InlineData(typeof(EncodingStep), typeof(EncodingStep))]
        [InlineData(typeof(IGatewayService), typeof(GatewayService))]
        [InlineData(typeof(Hasher), typeof(Hasher))]
        [InlineData(typeof(IHlsService), typeof(HlsService))]
        [InlineData(typeof(IImportLauncherService), typeof(ImportLauncherService))]
        [InlineData(typeof(ImportPipeline), typeof(ImportPipeline))]
        [InlineData(typeof(IReceiptService), typeof(ReceiptService))]
        [InlineData(typeof(UploadStep), typeof(UploadStep))]
        [InlineData(typeof(UploadWaitingStep), typeof(UploadWaitingStep))]
        [InlineData(typeof(IVideoImporterService), typeof(VideoImporterService))]
        [InlineData(typeof(IVideoManifestService), typeof(VideoManifestService))]
        [InlineData(typeof(IVideoMappingService), typeof(VideoMappingService))]
        [InlineData(typeof(IVideoUploaderService), typeof(VideoUploaderService))]
        public void AddImporterServices_RegistersTheTransientServicesOfTheImport(Type serviceType, Type implementationType)
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();
            using var scope = serviceProvider.CreateScope();

            // Action.
            var firstInstance = scope.ServiceProvider.GetRequiredService(serviceType);
            var secondInstance = scope.ServiceProvider.GetRequiredService(serviceType);

            // Assert.
            Assert.IsType(implementationType, firstInstance);
            Assert.NotSame(firstInstance, secondInstance);
        }

        [Theory]
        [InlineData(typeof(ImportOutcome), typeof(ImportOutcome))] //the importer records it, the program reads it
        [InlineData(typeof(IUFileProvider), typeof(UFileProvider))]
        public void AddImporterServices_RegistersTheSingletonServicesOfTheImport(Type serviceType, Type implementationType)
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
        public void AddImporterServices_RegistersAUFileProviderReadingAlsoSwarmFiles()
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

            //the services the program registers beside the ones of the import
            services.AddSingleton(Mock.Of<IEthernaSignInService>());
            services.AddSingleton(Mock.Of<IEthernaUserGatewayClient>());
            services.AddSingleton(Mock.Of<IEthernaUserIndexClient>());
            services.AddSingleton(Mock.Of<IHttpClientFactory>());
            services.AddSingleton(Mock.Of<IIoService>());
            services.AddSingleton(Mock.Of<ISwarmClient>());

            services.AddImporterServices();
            return services.BuildServiceProvider(validateScopes: true);
        }
    }
}
