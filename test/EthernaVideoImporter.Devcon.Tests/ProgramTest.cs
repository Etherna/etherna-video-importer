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

using Etherna.CliHelper.Services;
using Etherna.SwarmSdk;
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Options;
using Etherna.VideoImporter.Devcon.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Devcon
{
    /// <summary>
    /// No test here can start an import, not even when what it asserts stops working: a run asks for the help,
    /// or its args are refused for two independent reasons, the second being the folder that is missing or an
    /// argument too many
    /// </summary>
    //the program writes on the console
    [Collection(ConsoleCollection.Name)]
    public sealed class ProgramTest : IDisposable
    {
        // Fields.
        private readonly StringWriter error = new();
        private readonly TextWriter originalError = Console.Error;
        private readonly TextWriter originalOut = Console.Out;
        private readonly StringWriter output = new();
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public ProgramTest()
        {
            Console.SetOut(output);
            Console.SetError(error);
        }

        public void Dispose()
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            output.Dispose();
            error.Dispose();
            tempDirectory.Dispose();
        }

        // Tests.
        [Fact]
        public void ConfigureServices_ConfiguresTheClientsWithTheDefaultsWithoutOptions()
        {
            // Setup.
            var services = new ServiceCollection();

            // Action.
            Program.ConfigureServices(services, [tempDirectory.DirPath]);

            // Assert.
            using var serviceProvider = services.BuildServiceProvider();
            var swarmClient = serviceProvider.GetRequiredService<ISwarmClient>();
            Assert.Equal(SwarmClients.Beehive, swarmClient.ApiCompatibility);
            Assert.False(swarmClient.IsDryMode);
        }

        [Fact]
        public void ConfigureServices_ConfiguresTheServicesWithTheOptions()
        {
            // Setup.
            var services = new ServiceCollection();

            // Action.
            Program.ConfigureServices(
                services,
                ["--bee-node", "--dry", "--gateway-url", "http://localhost:1633", "--ttl", "30", tempDirectory.DirPath]);

            // Assert.
            using var serviceProvider = services.BuildServiceProvider();
            var swarmClient = serviceProvider.GetRequiredService<ISwarmClient>();
            Assert.Equal(new Uri("http://localhost:1633/"), swarmClient.NodeUrl);
            Assert.Equal(SwarmClients.Bee, swarmClient.ApiCompatibility);
            Assert.True(swarmClient.IsDryMode);
            Assert.True(serviceProvider.GetRequiredService<IOptions<DevconResultReporterOptions>>().Value.IsDryRun);
            var uploaderOptions = serviceProvider.GetRequiredService<IOptions<VideoUploaderServiceOptions>>().Value;
            Assert.True(uploaderOptions.IsDryRun);
            Assert.Equal(TimeSpan.FromDays(30), uploaderOptions.TtlPostageStamp);
        }

        [Fact]
        public void ConfigureServices_RegistersAnIoServiceWritingTheStampedLogOnTheStandardError()
        {
            // Setup.
            var services = new ServiceCollection();
            Program.ConfigureServices(services, [tempDirectory.DirPath]);
            using var serviceProvider = services.BuildServiceProvider();

            // Action.
            serviceProvider.GetRequiredService<IIoService>().WriteLine("A line of the log");

            // Assert.
            //the standard output is left to the data of the program, like the help and the results
            Assert.Matches(
                @"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}\] A line of the log$",
                error.ToString().ReplaceLineEndings("\n").TrimEnd('\n'));
            Assert.Equal("", output.ToString());
        }

        [Fact]
        public async Task Main_AcceptsEveryOption()
        {
            // Action.
            var exitCode = await Program.Main(
            [
                "--api-key", "id.secret",
                "--ffmpeg-path", tempDirectory.DirPath,
                "--ignore-update",
                "--auto-purchase",
                "--dry",
                "--yt-cookies", "first=1; second=2",
                "--working-dir", tempDirectory.GetPath("working"),
                "--ttl", "30",
                "--offer",
                "--pin",
                "--force",
                "--remove-missing",
                "--remove-unrecognized",
                "--unpin",
                "--bitrate-reduction", "high",
                "--ffmpeg-preset", "slow",
                "--bee-node",
                "--gateway-url", "http://localhost:1633",

                //the help of the command, built with all its services, ends the run before the import
                "--help"
            ]);

            // Assert.
            Assert.Equal(0, exitCode);
            Assert.Contains("Usage:  evid [OPTIONS] VIDEO_FOLDER", output.ToString());
            Assert.Equal("", error.ToString());
        }

        [Fact]
        public async Task Main_ExitsWithAnErrorCodeWhenTheArgsAreNotValid()
        {
            // Action.
            var exitCode = await RunProgramProcessAsync("--not-an-option");

            // Assert.
            Assert.Equal(2, exitCode); //the run doesn't complete
        }

        [Fact]
        public async Task Main_ExitsWithZeroAfterTheHelp()
        {
            // Action.
            var exitCode = await RunProgramProcessAsync("--help");

            // Assert.
            Assert.Equal(0, exitCode);
        }

        [Theory]
        [InlineData]
        [InlineData("-h")]
        [InlineData("--help")]
        [InlineData("--dry", "--help")]
        public async Task Main_PrintsTheHelp(params string[] args)
        {
            // Action.
            var exitCode = await Program.Main(args);

            // Assert.
            Assert.Equal(0, exitCode);
            Assert.Contains("Usage:  evid [OPTIONS] VIDEO_FOLDER", output.ToString());
            Assert.DoesNotContain("Exception", output.ToString());
            Assert.Equal("", error.ToString());
        }

        [Fact]
        public async Task Main_PrintsTheHelpEmbeddedInTheReadme()
        {
            // Setup.
            var readmeLines = await File.ReadAllLinesAsync(Path.Combine(FindRepositoryPath(), "README.md"), TestContext.Current.CancellationToken);
            var readmeHelpLines = readmeLines
                .SkipWhile(l => l != "**EthernaVideoImporter.Devcon's help**").Skip(1)
                .SkipWhile(l => l != "```").Skip(1)
                .TakeWhile(l => l != "```");

            // Action.
            await Program.Main(["--help"]);

            // Assert.
            Assert.Equal(
                string.Join('\n', readmeHelpLines).Trim(),
                output.ToString().ReplaceLineEndings("\n").Trim());
        }

        [Fact]
        public async Task Main_ReportsTheViolatedRequirementsOfTheOptions()
        {
            // Action.
            var exitCode = await Program.Main(["--ttl", "1"]);

            // Assert.
            Assert.Equal(2, exitCode); //the run doesn't complete
            Assert.Equal(
                """
                evid: invalid options:
                  --ttl has min value 2.
                """,
                error.ToString().ReplaceLineEndings("\n").Trim());
            Assert.Equal("", output.ToString());
        }

        [Theory]
        [InlineData("evid: '--dri' is not a valid option.", "--dri")]
        [InlineData("evid: -k requires 1 args: string.", "-k")]
        [InlineData("evid: 'one-year' is not valid for --ttl int32.", "--ttl", "one-year")]
        [InlineData("evid: Invalid cookie without-value", "--yt-cookies", "first=1; without-value")]
        [InlineData("evid: Not found the YouTube cookies file /missing/cookies.txt", "--yt-cookies-file", "/missing/cookies.txt")]
        [InlineData("evid: 'huge' is not valid for --bitrate-reduction ffmpegbitratereduction.", "--bitrate-reduction", "huge")]
        [InlineData("evid: 'fastest' is not valid for --ffmpeg-preset ffmpegh264preset.", "--ffmpeg-preset", "fastest")]
        [InlineData("evid: 'not a url' is not an absolute http or https url for --gateway-url.", "--gateway-url", "not a url")]
        public async Task Main_ReturnsAnErrorCodeWhenTheArgsAreNotValid(string expectedError, params string[] args)
        {
            // Action.
            var exitCode = await Program.Main(args);

            // Assert.
            //only the message of the mistake is written, on the standard error
            Assert.Equal(2, exitCode); //the run doesn't complete
            Assert.Equal("", output.ToString());
            Assert.Equal(expectedError, error.ToString().Trim());
        }

        [Fact]
        public async Task Main_ReturnsAnErrorCodeWhenTheSourceFolderDoesNotExist()
        {
            // Setup.
            var missingFolderPath = tempDirectory.GetPath("missing");

            // Action.
            var exitCode = await Program.Main([missingFolderPath, "one-argument-too-many"]);

            // Assert.
            Assert.Equal(2, exitCode); //the run doesn't complete
            Assert.Equal($"evid: Not found Json directory path {missingFolderPath}", error.ToString().Trim());
            Assert.Equal("", output.ToString());
        }

        [Fact]
        public async Task Main_WritesOnlyTheMessageOfAnErrorInTheArgs()
        {
            // Action.
            await Program.Main(["--not-an-option"]);

            // Assert.
            Assert.Equal("evid: '--not-an-option' is not a valid option.", (output.ToString() + error).Trim());
        }

        // Helpers.
        private static string FindRepositoryPath()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EthernaVideoImporter.sln")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new InvalidOperationException("Can't find the repository");
        }

        /// <summary>
        /// Run the program in its own process, the only way to read the exit code it gives to the shell. The tests
        /// run in an executable of their own: the program runs in the dotnet host of the runtime running them, which
        /// sits in shared/Microsoft.NETCore.App/&lt;version&gt; under the root of its installation
        /// </summary>
        private static async Task<int> RunProgramProcessAsync(params string[] args)
        {
            var dotnetHostPath = Path.GetFullPath(Path.Combine(
                Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", "..",
                OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));

            using var process = new Process();
            process.StartInfo = new ProcessStartInfo(dotnetHostPath)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            process.StartInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach (var arg in args)
                process.StartInfo.ArgumentList.Add(arg);

            process.Start();
            await Task.WhenAll(
                process.StandardOutput.ReadToEndAsync(),
                process.StandardError.ReadToEndAsync());
            await process.WaitForExitAsync();

            return process.ExitCode;
        }
    }
}
