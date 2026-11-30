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
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter
{
    //the program writes on the console
    [Collection(ConsoleCollection.Name)]
    public sealed class ProgramTest : IDisposable
    {
        // Consts.
        private const string VideoUrl = "https://youtu.be/dQw4w9WgXcQ";

        // Fields.
        private readonly TextWriter originalOut = Console.Out;
        private readonly StringWriter output = new();
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public ProgramTest()
        {
            Console.SetOut(output);
        }

        public void Dispose()
        {
            Console.SetOut(originalOut);
            output.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Theory]
        [InlineData("json")]
        [InlineData("youtube")]
        public async Task Main_AcceptsEveryDocumentedOption(string command)
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("cookies.txt");
            await File.WriteAllTextAsync(cookiesFilePath, "first=1; second=2");
            var listPath = tempDirectory.GetPath("list.json");
            await File.WriteAllTextAsync(listPath, "[]");
            string[] args =
            [
                command, command == "json" ? listPath : VideoUrl,
                "--api-key", "id.secret",
                "--ffmpeg-path", tempDirectory.DirPath,
                "--ignore-update",
                "--auto-purchase",
                "--write-file", tempDirectory.GetPath("results.json"),
                "--dry",
                "--working-dir", tempDirectory.GetPath("working"),
                "--yt-autogen-sub",
                "--yt-cookies", "first=1; second=2",
                "--yt-cookies-file", cookiesFilePath,
                "--offer",
                "--no-pin",
                "--force",
                "--remove-missing",
                "--remove-unrecognized",
                "--unpin",
                "--bitrate-reduction", "high",
                "--ffmpeg-preset", "slow",
                "--bee-node",
                "--gateway-url", "http://localhost:1633",
                "-k", "id.secret", "-f", tempDirectory.DirPath, "-i", "-a", "-w", tempDirectory.GetPath("results.json"),
                "-o", "-m", "-u",

                //stops the program when its services are built, before the importer runs
                "--ttl", "one-year"
            ];

            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync(args));
            Assert.Equal("Invalid value for TTL Postage Stamp", exception.Message);
            Assert.Contains("Dry Run", output.ToString());
        }

        [Theory]
        [InlineData]
        [InlineData("-h")]
        [InlineData("--help")]
        public async Task Main_PrintsTheHelp(params string[] args)
        {
            // Action.
            await RunMainAsync(args);

            // Assert.
            var printedOutput = output.ToString();
            Assert.Contains("Usage:  evi COMMAND SOURCE_URI [SOURCE_URI, ...] [OPTIONS]", printedOutput);
            Assert.Contains("--dry", printedOutput);
            Assert.Contains("Run 'evi -h' or 'evi --help' to print help.", printedOutput);
        }

        [Theory]
        [InlineData("-k", "Api Key is missing")]
        [InlineData("--api-key", "Api Key is missing")]
        [InlineData("-f", "FFmpeg folder is missing")]
        [InlineData("--ffmpeg-path", "FFmpeg folder is missing")]
        [InlineData("-w", "Output file path is missing")]
        [InlineData("--write-file", "Output file path is missing")]
        [InlineData("--working-dir", "Working directory is missing")]
        [InlineData("--yt-cookies", "YT cookies are missing")]
        [InlineData("--yt-cookies-file", "YT cookies file path is missing")]
        [InlineData("-t", "TTL value is missing")]
        [InlineData("--ttl", "TTL value is missing")]
        [InlineData("--bitrate-reduction", "Bitrate reduction value is missing")]
        [InlineData("--ffmpeg-preset", "Preset value is missing")]
        [InlineData("--gateway-url", "Gateway url is missing")]
        public async Task Main_ThrowsWhenAnOptionHasNoValue(string option, string expectedMessage)
        {
            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => RunMainAsync("youtube", VideoUrl, option));
            Assert.Equal(expectedMessage, exception.Message);
        }

        [Fact]
        public async Task Main_ThrowsWhenTheTtlIsNotANumber()
        {
            // Setup.
            var listPath = tempDirectory.GetPath("list.json");
            await File.WriteAllTextAsync(listPath, "[]");

            // Assert.
            //the value is validated when the services are built, before the importer runs
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => RunMainAsync("json", listPath, "-k", "id.secret", "--ttl", "one-year"));
            Assert.Equal("Invalid value for TTL Postage Stamp", exception.Message);
        }

        [Theory]
        [InlineData("json")]
        [InlineData("youtube")]
        public async Task Main_ThrowsWithAnInvalidYouTubeCookie(string command)
        {
            // Setup.
            var listPath = tempDirectory.GetPath("list.json");
            await File.WriteAllTextAsync(listPath, "[]");

            // Assert.
            //the cookies are parsed when the services are built, before the importer runs.
            //Also a json list uses them, for its YouTube videos
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => RunMainAsync(
                    command, command == "json" ? listPath : VideoUrl,
                    "-k", "id.secret",
                    "--yt-cookies", "first=1; without-value"));
            Assert.Equal("Invalid cookie without-value", exception.Message);
        }

        [Theory]
        [InlineData("--bitrate-reduction", "huge")]
        [InlineData("--ffmpeg-preset", "fastest")]
        public async Task Main_ThrowsWithAnInvalidEncodingOption(string option, string value)
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync("youtube", VideoUrl, option, value));
        }

        [Fact]
        public async Task Main_ThrowsWithAnInvalidCommand()
        {
            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync("vimeo", VideoUrl));
            Assert.Equal("Invalid command: vimeo", exception.Message);
            Assert.Contains("Invalid command: vimeo", output.ToString());
        }

        [Fact]
        public async Task Main_ThrowsWithAnOptionThatDoesNotExist()
        {
            // Setup.
            var listPath = tempDirectory.GetPath("list.json");
            await File.WriteAllTextAsync(listPath, "[]");

            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync("json", listPath, "--dri"));
            Assert.Contains("--dri", exception.Message);
        }

        [Fact]
        public async Task Main_ThrowsWithASingleArgumentThatIsNotTheHelp()
        {
            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync("youtube"));
            Assert.Equal("Invalid number of arguments", exception.Message);
        }

        [Fact]
        public async Task Main_ThrowsWithMoreThanOneJsonList()
        {
            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => RunMainAsync("json", "first.json", "second.json"));
            Assert.Equal("Json import only supports a single url", exception.Message);
        }

        // Helpers.
        private static Task RunMainAsync(params string[] args) =>
            (Task)typeof(Program)
                .GetMethod("Main", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [args])!;
    }
}
