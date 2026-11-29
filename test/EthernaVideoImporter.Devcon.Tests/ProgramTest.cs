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

namespace Etherna.VideoImporter.Devcon
{
    //the program writes on the console
    [Collection(ConsoleCollection.Name)]
    public sealed class ProgramTest : IDisposable
    {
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
        [Fact]
        public async Task Main_AcceptsEveryDocumentedOption()
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("cookies.txt");
            await File.WriteAllTextAsync(cookiesFilePath, "first=1; second=2");
            string[] args =
            [
                tempDirectory.DirPath,
                "--api-key", "id.secret",
                "--ffmpeg-path", tempDirectory.DirPath,
                "--ignore-update",
                "--auto-purchase",
                "--dry",
                "--yt-cookies", "first=1; second=2",
                "--yt-cookies-file", cookiesFilePath,
                "--working-dir", tempDirectory.GetPath("working"),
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
                "-k", "id.secret", "-f", tempDirectory.DirPath, "-i", "-a", "-o", "-m", "-u",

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
            Assert.Contains("Usage:  evid VIDEO_FOLDER [OPTIONS]", printedOutput);
            Assert.Contains("--dry", printedOutput);
            Assert.Contains("Run 'evid -h' or 'evid --help' to print help.", printedOutput);
        }

        [Theory]
        [InlineData("-k", "Api Key is missing")]
        [InlineData("--api-key", "Api Key is missing")]
        [InlineData("-f", "FFmpeg folder is missing")]
        [InlineData("--ffmpeg-path", "FFmpeg folder is missing")]
        [InlineData("--yt-cookies", "YT cookies are missing")]
        [InlineData("--yt-cookies-file", "YT cookies file path is missing")]
        [InlineData("--working-dir", "Working directory is missing")]
        [InlineData("-t", "TTL value is missing")]
        [InlineData("--ttl", "TTL value is missing")]
        [InlineData("--bitrate-reduction", "Bitrate reduction value is missing")]
        [InlineData("--ffmpeg-preset", "Preset value is missing")]
        [InlineData("--gateway-url", "Gateway url is missing")]
        public async Task Main_ThrowsWhenAnOptionHasNoValue(string option, string expectedMessage)
        {
            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => RunMainAsync(tempDirectory.DirPath, option));
            Assert.Equal(expectedMessage, exception.Message);
        }

        [Fact]
        public async Task Main_ThrowsWhenTheSourceFolderDoesNotExist()
        {
            // Setup.
            var missingFolderPath = tempDirectory.GetPath("missing");

            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync(missingFolderPath));
            Assert.Equal("Not found Json directory path", exception.Message);
            Assert.Contains($"Not found Json directory path {missingFolderPath}", output.ToString());
        }

        [Fact]
        public async Task Main_ThrowsWhenTheTtlIsNotANumber()
        {
            // Assert.
            //the value is validated when the services are built, before the importer runs
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => RunMainAsync(tempDirectory.DirPath, "-k", "id.secret", "--ttl", "one-year"));
            Assert.Equal("Invalid value for TTL Postage Stamp", exception.Message);
        }

        [Fact]
        public async Task Main_ThrowsWithAnInvalidYouTubeCookie()
        {
            // Assert.
            //the cookies are parsed when the services are built, before the importer runs
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => RunMainAsync(tempDirectory.DirPath, "-k", "id.secret", "--yt-cookies", "first=1; without-value"));
            Assert.Equal("Invalid cookie without-value", exception.Message);
        }

        [Theory]
        [InlineData("--bitrate-reduction", "huge")]
        [InlineData("--ffmpeg-preset", "fastest")]
        public async Task Main_ThrowsWithAnInvalidEncodingOption(string option, string value)
        {
            // Assert.
            await Assert.ThrowsAsync<ArgumentException>(() => RunMainAsync(tempDirectory.DirPath, option, value));
        }

        [Fact]
        public async Task Main_ThrowsWithAnOptionThatDoesNotExist()
        {
            // Assert.
            var exception = await Assert.ThrowsAsync<ArgumentException>(
                () => RunMainAsync(tempDirectory.DirPath, "--dri"));
            Assert.Equal("--dri is not a valid option", exception.Message);
        }

        // Helpers.
        private static Task RunMainAsync(params string[] args) =>
            (Task)typeof(Program)
                .GetMethod("Main", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [args])!;
    }
}
