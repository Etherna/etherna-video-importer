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

using Etherna.CliHelper.Commands.Models;
using Etherna.CliHelper.Commands.Models.OptionRequirements;
using Etherna.VideoImporter.Core.Models.FFmpeg;
using Etherna.VideoImporter.Core.Options;
using Etherna.VideoImporter.Core.Utilities;
using System;
using System.Collections.Generic;

namespace Etherna.VideoImporter.Devcon.Commands
{
    internal sealed class EvidCommandOptions : CommandOptionsBase
    {
        // Consts.
        /// <summary>
        /// A new postage batch has to pay for more than 24 hours: the contract accepts the amount of 24 hours,
        /// but Bee refuses it, and the amount of one day at the current price is exactly that
        /// </summary>
        private const int MinTtlPostageStampDays = 2;

        // Options.
        //general
        public CommandOption<string> ApiKey { get; } = new("-k", "--api-key", "Api Key (optional)");
        public CommandOption<string> CustomFFmpegFolderPath { get; } = new("-f", "--ffmpeg-path", "Path to FFmpeg folder (default: search to <app_dir>/FFmpeg or global install)");
        public CommandOption IgnoreUpdate { get; } = new("-i", "--ignore-update", "Ignore new version of EthernaVideoImporter");
        public CommandOption AutoPurchaseBatches { get; } = new("-a", "--auto-purchase", "Accept automatically purchase of all batches");
        public CommandOption IsDryRun { get; } = new(null, "--dry", "Run in dry mode. Any action on swarm gateway or index is performed read-only");
        public CommandConvertedOption<string> YouTubeCookies { get; } = new(null, "--yt-cookies", "List of cookies to use with YouTube requests, divided by ';'", ConvertYouTubeCookies);
        public CommandConvertedOption<string> YouTubeCookiesFilePath { get; } = new(null, "--yt-cookies-file", "File path with list of cookies to use with YouTube requests, divided by ';'", ConvertYouTubeCookiesFilePath);
        public CommandOption<string> CustomWorkingDirectory { get; } = new(null, "--working-dir", "Use custom working directory");

        //video management
        public CommandOption<int> TtlPostageStamp { get; } = new("-t", "--ttl", $"TTL (days) Postage Stamp (default: {VideoUploaderServiceOptions.DefaultTtlPostageStamp.TotalDays} days)", (int)VideoUploaderServiceOptions.DefaultTtlPostageStamp.TotalDays);
        public CommandOption FundVideosDownload { get; } = new("-o", "--offer", "Offer video downloads to everyone");
        public CommandOption Pin { get; } = new(null, "--pin", "Pin videos");
        public CommandOption ForceVideoUpload { get; } = new(null, "--force", "Force upload video if they already have been uploaded");
        public CommandOption RemoveMissingVideosFromSource { get; } = new("-m", "--remove-missing", "Remove indexed videos generated with this tool but missing from source");
        public CommandOption RemoveUnrecognizedVideos { get; } = new(null, "--remove-unrecognized", "Remove indexed videos not generated with this tool");
        public CommandOption DefundRemovedVideosPin { get; } = new("-u", "--unpin", "Try to unpin contents removed from index");
        public CommandEnumOption<FFmpegBitrateReduction> BitrateReduction { get; } = new(null, "--bitrate-reduction", $"Reduce bitrate from HLS standard. [None, Low, Normal, High, Extreme, Insane]. Default: {FFmpegServiceOptions.DefaultBitrateReduction}", FFmpegServiceOptions.DefaultBitrateReduction);
        public CommandEnumOption<FFmpegH264Preset> FFmpegPreset { get; } = new(null, "--ffmpeg-preset", $"Preset option with ffmpeg (https://trac.ffmpeg.org/wiki/Encode/H.264#Preset). Default: {FFmpegServiceOptions.DefaultFFmpegPreset}", FFmpegServiceOptions.DefaultFFmpegPreset);

        //gateway
        public CommandOption UseBeeApi { get; } = new(null, "--bee-node", "Use bee node as gateway");
        public CommandConvertedOption<string> CustomGatewayUrl { get; } = new(null, "--gateway-url", "Connect gateway with custom URL", ConvertGatewayUrl);

        // Requirements.
        public override IEnumerable<OptionRequirementBase> Requirements =>
        [
            new ExclusiveOptionRequirement(YouTubeCookies, YouTubeCookiesFilePath),
            new MinValueOptionRequirement<int>(TtlPostageStamp, MinTtlPostageStampDays)
        ];

        // Helpers.
        private static string ConvertGatewayUrl(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
                ? value.EndsWith('/') ? value : value + "/"
                : throw new ArgumentException($"'{value}' is not an absolute http or https url for --gateway-url.");

        //the cookies are verified while the args are parsed, the youtube client reads them again when it is built
        private static string ConvertYouTubeCookies(string value)
        {
            _ = YoutubeCookiesParser.Parse(value);
            return value;
        }

        private static string ConvertYouTubeCookiesFilePath(string value)
        {
            _ = YoutubeCookiesParser.ParseFile(value);
            return value;
        }
    }
}
