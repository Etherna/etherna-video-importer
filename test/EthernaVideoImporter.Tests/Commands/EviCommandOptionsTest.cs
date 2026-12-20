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

using Etherna.CliHelper.Commands;
using Xunit;

namespace Etherna.VideoImporter.Commands
{
    public class EviCommandOptionsTest
    {
        // Tests.
        [Fact]
        public void ParseArgs_KeepsTheDefaultsWithoutOptions()
        {
            // Setup.
            var options = new EviCommandOptions();

            // Action.
            options.ParseArgs([]);

            // Assert.
            Assert.All(options.Definitions, o => Assert.False(o.IsFound));
            Assert.Null(options.ApiKey.Value);
            Assert.Null(options.CustomGatewayUrl.Value);
        }

        [Theory]
        [InlineData("-k", "-i")]
        [InlineData("--api-key", "--ignore-update")]
        public void ParseArgs_ReadsEveryOption(string apiKey, string ignoreUpdate)
        {
            // Setup.
            var options = new EviCommandOptions();
            string[] args =
            [
                apiKey, "id.secret",
                ignoreUpdate,
                "--dry",
                "--bee-node",
                "--gateway-url", "http://localhost:1633/"
            ];

            // Action.
            var parsedArgsCount = options.ParseArgs(args);

            // Assert.
            Assert.Equal(args.Length, parsedArgsCount);
            Assert.Equal("id.secret", options.ApiKey.Value);
            Assert.Equal("http://localhost:1633/", options.CustomGatewayUrl.Value);
            Assert.True(options.IgnoreUpdate.IsFound);
            Assert.True(options.IsDryRun.IsFound);
            Assert.True(options.UseBeeApi.IsFound);
        }

        [Theory]
        [InlineData("http://localhost:1633", "http://localhost:1633/")]
        [InlineData("https://gateway.example.com/", "https://gateway.example.com/")]
        public void ParseArgs_TakesTheGatewayUrlWithItsFinalSlash(string gatewayUrl, string expectedGatewayUrl)
        {
            // Setup.
            var options = new EviCommandOptions();

            // Action.
            options.ParseArgs(["--gateway-url", gatewayUrl]);

            // Assert.
            Assert.Equal(expectedGatewayUrl, options.CustomGatewayUrl.Value);
        }

        [Theory]
        [InlineData("localhost:1633")]
        [InlineData("/gateway")]
        [InlineData("ftp://gateway.example.com/")]
        public void ParseArgs_ThrowsWithAGatewayUrlThatIsNotAnHttpUrl(string gatewayUrl)
        {
            // Setup.
            var options = new EviCommandOptions();

            // Assert.
            var exception = Assert.Throws<CommandLineException>(
                () => options.ParseArgs(["--gateway-url", gatewayUrl]));
            Assert.Equal($"'{gatewayUrl}' is not an absolute http or https url for --gateway-url.", exception.Message);
        }
    }
}
