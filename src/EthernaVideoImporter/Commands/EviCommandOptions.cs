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
using System;

namespace Etherna.VideoImporter.Commands
{
    /// <summary>
    /// Who runs the program, and what it works on: they are of every command. What a command does is in its options
    /// </summary>
    internal sealed class EviCommandOptions : CommandOptionsBase
    {
        // Options.
        //general
        public CommandOption<string> ApiKey { get; } = new("-k", "--api-key", "Api Key (optional)");
        public CommandOption IgnoreUpdate { get; } = new("-i", "--ignore-update", "Ignore new version of EthernaVideoImporter");
        public CommandOption IsDryRun { get; } = new(null, "--dry", "Run in dry mode. Any action on swarm gateway or index is performed read-only");

        //gateway
        public CommandOption UseBeeApi { get; } = new(null, "--bee-node", "Use bee node as gateway");
        public CommandConvertedOption<string> CustomGatewayUrl { get; } = new(null, "--gateway-url", "Connect gateway with custom URL", ConvertGatewayUrl);

        // Helpers.
        private static string ConvertGatewayUrl(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
                ? value.EndsWith('/') ? value : value + "/"
                : throw new ArgumentException($"'{value}' is not an absolute http or https url for --gateway-url.");
    }
}
