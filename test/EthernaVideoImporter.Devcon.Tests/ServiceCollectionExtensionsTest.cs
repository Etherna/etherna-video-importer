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
using Etherna.VideoImporter.Core.Models.FFmpeg;
using Etherna.VideoImporter.Core.Options;
using Etherna.VideoImporter.Devcon.Commands;
using Etherna.VideoImporter.Devcon.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using Xunit;

namespace Etherna.VideoImporter.Devcon
{
    public sealed class ServiceCollectionExtensionsTest : IDisposable
    {
        // Fields.
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void AddImporterServices_ConfiguresTheServicesWithTheDefaultsWithoutOptions()
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider();

            // Assert.
            Assert.False(GetOptions<CleanerVideoServiceOptions>(serviceProvider).IsDryRun);
            Assert.False(GetOptions<DevconResultReporterOptions>(serviceProvider).IsDryRun);
            Assert.False(GetOptions<EncoderServiceOptions>(serviceProvider).IncludeAudioTrack);

            var videoImporterOptions = GetOptions<EthernaVideoImporterOptions>(serviceProvider);
            Assert.Null(videoImporterOptions.ApiKey);
            Assert.Null(videoImporterOptions.CustomWorkingDirectory);

            var ffMpegOptions = GetOptions<FFmpegServiceOptions>(serviceProvider);
            Assert.Equal(FFmpegBitrateReduction.Normal, ffMpegOptions.BitrateReduction);
            Assert.Null(ffMpegOptions.CustomFFmpegFolderPath);
            Assert.Equal(FFmpegH264Preset.Medium, ffMpegOptions.Preset);

            var uploaderOptions = GetOptions<VideoUploaderServiceOptions>(serviceProvider);
            Assert.False(uploaderOptions.AcceptPurchaseOfAllBatches);
            Assert.False(uploaderOptions.IsDryRun);
            Assert.Equal(TimeSpan.FromDays(365), uploaderOptions.TtlPostageStamp);
        }

        [Fact]
        public void AddImporterServices_ConfiguresTheServicesWithTheOptionsOfTheCommand()
        {
            // Setup.
            using var serviceProvider = BuildServiceProvider(
                "--api-key", "id.secret",
                "--ffmpeg-path", tempDirectory.GetPath("ffmpeg"),
                "--auto-purchase",
                "--dry",
                "--working-dir", tempDirectory.GetPath("working"),
                "--ttl", "30",
                "--bitrate-reduction", "high",
                "--ffmpeg-preset", "slow");

            // Assert.
            Assert.True(GetOptions<CleanerVideoServiceOptions>(serviceProvider).IsDryRun);
            Assert.True(GetOptions<DevconResultReporterOptions>(serviceProvider).IsDryRun);

            var videoImporterOptions = GetOptions<EthernaVideoImporterOptions>(serviceProvider);
            Assert.Equal("id.secret", videoImporterOptions.ApiKey);
            Assert.Equal(tempDirectory.GetPath("working"), videoImporterOptions.CustomWorkingDirectory);

            var ffMpegOptions = GetOptions<FFmpegServiceOptions>(serviceProvider);
            Assert.Equal(FFmpegBitrateReduction.High, ffMpegOptions.BitrateReduction);
            Assert.Equal(tempDirectory.GetPath("ffmpeg"), ffMpegOptions.CustomFFmpegFolderPath);
            Assert.Equal(FFmpegH264Preset.Slow, ffMpegOptions.Preset);

            var uploaderOptions = GetOptions<VideoUploaderServiceOptions>(serviceProvider);
            Assert.True(uploaderOptions.AcceptPurchaseOfAllBatches);
            Assert.True(uploaderOptions.IsDryRun);
            Assert.Equal(TimeSpan.FromDays(30), uploaderOptions.TtlPostageStamp);
        }

        // Helpers.
        private static ServiceProvider BuildServiceProvider(params string[] args)
        {
            var options = new EvidCommandOptions();
            options.ParseArgs(args);

            var services = new ServiceCollection();
            services.AddImporterServices(options);
            return services.BuildServiceProvider();
        }

        private static TOptions GetOptions<TOptions>(ServiceProvider serviceProvider)
            where TOptions : class =>
            serviceProvider.GetRequiredService<IOptions<TOptions>>().Value;
    }
}
