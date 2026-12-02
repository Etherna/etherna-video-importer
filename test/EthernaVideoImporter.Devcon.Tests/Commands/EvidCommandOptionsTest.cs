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
using System;
using System.IO;
using Xunit;

namespace Etherna.VideoImporter.Devcon.Commands
{
    public sealed class EvidCommandOptionsTest : IDisposable
    {
        // Fields.
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void ParseArgs_KeepsTheDefaultsWithoutOptions()
        {
            // Setup.
            var options = new EvidCommandOptions();

            // Action.
            options.ParseArgs([]);

            // Assert.
            Assert.All(options.Definitions, o => Assert.False(o.IsFound));
            Assert.Null(options.ApiKey.Value);
            Assert.Equal(FFmpegBitrateReduction.Normal, options.BitrateReduction.Value);
            Assert.Null(options.CustomFFmpegFolderPath.Value);
            Assert.Null(options.CustomGatewayUrl.Value);
            Assert.Null(options.CustomWorkingDirectory.Value);
            Assert.Equal(FFmpegH264Preset.Medium, options.FFmpegPreset.Value);
            Assert.Equal(365, options.TtlPostageStamp.Value);
            Assert.Null(options.YouTubeCookies.Value);
            Assert.Null(options.YouTubeCookiesFilePath.Value);
        }

        [Theory]
        [InlineData("-k", "-f", "-i", "-a", "-t", "-o", "-m", "-u")]
        [InlineData(
            "--api-key", "--ffmpeg-path", "--ignore-update", "--auto-purchase", "--ttl", "--offer", "--remove-missing",
            "--unpin")]
        public void ParseArgs_ReadsEveryOption(
            string apiKey, string ffmpegPath, string ignoreUpdate, string autoPurchase, string ttl, string offer,
            string removeMissing, string unpin)
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("cookies.txt");
            File.WriteAllText(cookiesFilePath, "first=1; second=2");
            var options = new EvidCommandOptions();
            string[] args =
            [
                apiKey, "id.secret",
                ffmpegPath, tempDirectory.GetPath("ffmpeg"),
                ignoreUpdate,
                autoPurchase,
                "--dry",
                "--yt-cookies-file", cookiesFilePath,
                "--working-dir", tempDirectory.GetPath("working"),
                ttl, "30",
                offer,
                "--pin",
                "--force",
                removeMissing,
                "--remove-unrecognized",
                unpin,
                "--bitrate-reduction", "high",
                "--ffmpeg-preset", "slow",
                "--bee-node",
                "--gateway-url", "http://localhost:1633"
            ];

            // Action.
            var parsedArgsCount = options.ParseArgs(args);

            // Assert.
            Assert.Equal(args.Length, parsedArgsCount);
            Assert.Equal("id.secret", options.ApiKey.Value);
            Assert.True(options.AutoPurchaseBatches.IsFound);
            Assert.Equal(FFmpegBitrateReduction.High, options.BitrateReduction.Value);
            Assert.Equal(tempDirectory.GetPath("ffmpeg"), options.CustomFFmpegFolderPath.Value);
            Assert.Equal("http://localhost:1633/", options.CustomGatewayUrl.Value);
            Assert.Equal(tempDirectory.GetPath("working"), options.CustomWorkingDirectory.Value);
            Assert.True(options.DefundRemovedVideosPin.IsFound);
            Assert.Equal(FFmpegH264Preset.Slow, options.FFmpegPreset.Value);
            Assert.True(options.ForceVideoUpload.IsFound);
            Assert.True(options.FundVideosDownload.IsFound);
            Assert.True(options.IgnoreUpdate.IsFound);
            Assert.True(options.IsDryRun.IsFound);
            Assert.True(options.RemoveMissingVideosFromSource.IsFound);
            Assert.True(options.RemoveUnrecognizedVideos.IsFound);
            Assert.True(options.Pin.IsFound);
            Assert.Equal(30, options.TtlPostageStamp.Value);
            Assert.True(options.UseBeeApi.IsFound);
            Assert.False(options.YouTubeCookies.IsFound);
            Assert.Equal(cookiesFilePath, options.YouTubeCookiesFilePath.Value);
        }

        [Theory]
        [InlineData("'localhost:1633' is not an absolute http or https url for --gateway-url.", "--gateway-url", "localhost:1633")]
        [InlineData("Invalid cookie without-value", "--yt-cookies", "first=1; without-value")]
        [InlineData("Not found the YouTube cookies file /missing/cookies.txt", "--yt-cookies-file", "/missing/cookies.txt")]
        public void ParseArgs_ThrowsWithAnOptionValueThatIsNotValid(string expectedMessage, params string[] args)
        {
            // Setup.
            var options = new EvidCommandOptions();

            // Assert.
            var exception = Assert.Throws<ArgumentException>(() => options.ParseArgs(args));
            Assert.Equal(expectedMessage, exception.Message);
        }

        [Theory]
        [InlineData("--ttl has min value 2.", "--ttl", "0")]
        [InlineData("--ttl has min value 2.", "--ttl", "1")]
        [InlineData("--yt-cookies, --yt-cookies-file are mutual exclusive.", "--yt-cookies", "first=1", "--yt-cookies-file")]
        public void ParseArgs_ThrowsWithOptionsViolatingARequirement(string expectedError, params string[] args)
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("cookies.txt");
            File.WriteAllText(cookiesFilePath, "first=1");
            if (args[^1] == "--yt-cookies-file")
                args = [.. args, cookiesFilePath];
            var options = new EvidCommandOptions();

            // Assert.
            var exception = Assert.Throws<ArgumentException>(() => options.ParseArgs(args));
            Assert.Equal($"invalid options:{Environment.NewLine}  {expectedError}", exception.Message);
        }
    }
}
