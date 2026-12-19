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
using Etherna.CliHelper.Services;
using Etherna.Sdk.Users.Gateway.Clients;
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.SwarmSdk;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// No test here can start an import, not even when what it asserts stops working: its importer is a fake one, or
    /// its run asks for the help, or its args are refused for two independent reasons, the second being a command or a
    /// source that is missing, or its results go in a directory that doesn't exist, which fails the import before any
    /// request
    /// </summary>
    //the program writes on the console
    [Collection(ConsoleCollection.Name)]
    public sealed class ProgramTest : IDisposable
    {
        // Consts.
        private const string VideoUrl = "https://youtu.be/dQw4w9WgXcQ";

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
            Program.ConfigureServices(services, Mock.Of<IIoService>(), ["import", "youtube", VideoUrl]);

            // Assert.
            using var serviceProvider = services.BuildServiceProvider();
            var swarmClient = serviceProvider.GetRequiredService<ISwarmClient>();
            Assert.Equal(SwarmClients.Beehive, swarmClient.ApiCompatibility);
            Assert.False(swarmClient.IsDryMode);

            //the gateway service is built only with both its clients in the same mode
            Assert.False(serviceProvider.GetRequiredService<IEthernaUserGatewayClient>().IsDryMode);
            Assert.False(serviceProvider.GetRequiredService<IGatewayService>().IsDryMode);
        }

        [Theory]
        [InlineData("--bee-node", "--dry", "--gateway-url", "http://localhost:1633", "import", "youtube", VideoUrl)]
        [InlineData("import", "youtube", "--bee-node", "--dry", "--gateway-url", "http://localhost:1633", VideoUrl)]
        [InlineData("--dry", "import", "--gateway-url", "http://localhost:1633", "youtube", "--bee-node", VideoUrl)]
        public void ConfigureServices_ConfiguresTheClientsWithTheOptionsWhereverGiven(params string[] args)
        {
            // Setup.
            var services = new ServiceCollection();

            // Action.
            Program.ConfigureServices(services, Mock.Of<IIoService>(), args);

            // Assert.
            using var serviceProvider = services.BuildServiceProvider();
            var swarmClient = serviceProvider.GetRequiredService<ISwarmClient>();
            Assert.Equal(new Uri("http://localhost:1633/"), swarmClient.NodeUrl);
            Assert.Equal(SwarmClients.Bee, swarmClient.ApiCompatibility);
            Assert.True(swarmClient.IsDryMode);

            //the gateway service is built only with both its clients in the same mode
            Assert.True(serviceProvider.GetRequiredService<IEthernaUserGatewayClient>().IsDryMode);
            Assert.True(serviceProvider.GetRequiredService<IGatewayService>().IsDryMode);
        }

        [Fact]
        public void ConfigureServices_RegistersTheIoServiceOfTheRun()
        {
            // Setup.
            var ioService = Mock.Of<IIoService>();
            var services = new ServiceCollection();
            Program.ConfigureServices(services, ioService, ["import", "youtube", VideoUrl]);
            using var serviceProvider = services.BuildServiceProvider();

            // Assert.
            //the commands and the services write through it, as the errors of the run do
            Assert.Same(ioService, serviceProvider.GetRequiredService<IIoService>());
        }

        [Fact]
        public void ConfigureServices_ThrowsWithArgsNotValid()
        {
            // Setup.
            var services = new ServiceCollection();

            // Assert.
            //the args are refused before any service is configured with them
            var exception = Assert.Throws<CommandLineException>(
                () => Program.ConfigureServices(services, Mock.Of<IIoService>(), ["import", "youtube", "--ttl", "1", VideoUrl]));
            Assert.StartsWith("evi import youtube: invalid options:", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(services, s => s.ServiceType == typeof(ISwarmClient));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ConfigureServices_LetsAnImportTakeTheOptionsWhereverGiven(bool optionsAfterCommand)
        {
            // Setup.
            string[] options =
            [
                "--api-key", "id.secret",
                "--dry",
                "--ttl", "30",
                "--write-file", tempDirectory.GetPath("results.json"),
                "--yt-autogen-sub"
            ];

            // Action.
            var import = await ExecuteImportAsync(optionsAfterCommand ?
                ["import", "json", .. options, "list.json"] :
                ["import", .. options, "json", "list.json"]);

            // Assert.
            Assert.Equal("id.secret", import.ImporterOptions.ApiKey);
            Assert.True(import.CleanerOptions.IsDryRun);
            Assert.True(import.JsonListProviderOptions.ImportAutogeneratedSubtitles);
            Assert.Equal(tempDirectory.GetPath("results.json"), import.ReporterOptions.OutputFilePath);
            Assert.True(import.UploaderOptions.IsDryRun);
            Assert.Equal(TimeSpan.FromDays(30), import.UploaderOptions.TtlPostageStamp);
        }

        [Theory]
        [InlineData(typeof(DirectoryVideoProvider), "videos", "import", "directory", "videos")]
        [InlineData(typeof(JsonListVideoProvider), "list.json", "import", "json", "list.json")]
        [InlineData(typeof(JsonListVideoProvider), "list.json", "import", "--force", "-m", "json", "list.json")]
        [InlineData(typeof(JsonListVideoProvider), "list.json", "import", "json", "--force", "-m", "list.json")]
        public async Task ConfigureServices_LetsACommandImportItsSource(
            Type expectedVideoProviderType,
            string expectedSource,
            params string[] args)
        {
            // Action.
            var import = await ExecuteImportAsync(args);

            // Assert.
            Assert.IsType(expectedVideoProviderType, import.VideoProvider);
            Assert.Equal(expectedSource, import.Source);
        }

        [Fact]
        public async Task ConfigureServices_LetsTheFileCommandImportAVideoWithTheTextsOfTheArgs()
        {
            // Action.
            var import = await ExecuteImportAsync(
                "import", "file", "--title", "My title", "video.mp4", "--description", "My description", "--thumbnail", "thumbnail.jpg");

            // Assert.
            Assert.IsType<FileVideoProvider>(import.VideoProvider);
            Assert.Equal(new FileVideoSource("video.mp4", "My title", "My description", "thumbnail.jpg"), import.Source);
        }

        [Fact]
        public async Task ConfigureServices_LetsTheYouTubeCommandImportItsUrls()
        {
            // Action.
            var import = await ExecuteImportAsync("import", "youtube", VideoUrl);

            // Assert.
            Assert.IsType<YouTubeVideoProvider>(import.VideoProvider);
            Assert.Equal([VideoUrl], Assert.IsAssignableFrom<IEnumerable<string>>(import.Source));
        }

        [Theory]
        [InlineData("import", "-w", "-", "youtube", VideoUrl)]
        [InlineData("import", "youtube", VideoUrl, "--write-file", "-")]
        public async Task ConfigureServices_LetsAnImportTakeADashAsTheStandardOutputOfTheResults(params string[] args)
        {
            // Action.
            var import = await ExecuteImportAsync(args);

            // Assert.
            //a dash alone is an arg, not an option
            Assert.Equal(JsonResultReporterOptions.StandardOutputPath, import.ReporterOptions.OutputFilePath);
        }

        [Fact]
        public void IoServiceOptions_WriteTheStampedLogOnTheStandardError()
        {
            // Setup.
            var ioService = new ConsoleIoService(Program.IoServiceOptions);

            // Action.
            ioService.WriteLine("A line of the log");

            // Assert.
            //the standard output is left to the data of the program, like the help and the results
            Assert.Matches(
                @"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}\] A line of the log$",
                error.ToString().ReplaceLineEndings("\n").TrimEnd('\n'));
            Assert.Equal("", output.ToString());
        }

        [Theory]
        [InlineData("directory", false, "Usage:  evi import directory [OPTIONS] DIRECTORY")]
        [InlineData("directory", true, "Usage:  evi import directory [OPTIONS] DIRECTORY")]
        [InlineData("file", false, "Usage:  evi import file [OPTIONS] VIDEO_URI")]
        [InlineData("file", true, "Usage:  evi import file [OPTIONS] VIDEO_URI")]
        [InlineData("json", false, "Usage:  evi import json [OPTIONS] LIST_URI")]
        [InlineData("json", true, "Usage:  evi import json [OPTIONS] LIST_URI")]
        [InlineData("youtube", false, "Usage:  evi import youtube [OPTIONS] SOURCE_URI [SOURCE_URI ...]")]
        [InlineData("youtube", true, "Usage:  evi import youtube [OPTIONS] SOURCE_URI [SOURCE_URI ...]")]
        public async Task Main_AcceptsEveryOptionBeforeAndAfterTheCommand(
            string command,
            bool optionsAfterCommand,
            string expectedUsage)
        {
            // Setup.
            var cookiesFilePath = tempDirectory.GetPath("cookies.txt");
            await File.WriteAllTextAsync(cookiesFilePath, "first=1; second=2", TestContext.Current.CancellationToken);
            string[] eviOptions =
            [
                "--api-key", "id.secret",
                "--ignore-update",
                "--dry",
                "--bee-node",
                "--gateway-url", "http://localhost:1633"
            ];
            string[] importOptions =
            [
                "--ffmpeg-path", tempDirectory.DirPath,
                "--auto-purchase",
                "--write-file", tempDirectory.GetPath("results.json"),
                "--working-dir", tempDirectory.GetPath("working"),
                "--yt-autogen-sub",
                "--yt-cookies-file", cookiesFilePath,
                "--ttl", "30",
                "--offer",
                "--pin",
                "--force",
                "--remove-missing",
                "--remove-unrecognized",
                "--unpin",
                "--bitrate-reduction", "high",
                "--ffmpeg-preset", "slow"
            ];

            // Action.
            //the help of the command ends the run before the import
            var exitCode = await Program.Main(optionsAfterCommand ?
                ["import", command, .. importOptions, .. eviOptions, "--help"] :
                [.. eviOptions, "import", .. importOptions, command, "--help"]);

            // Assert.
            Assert.Equal(0, exitCode);
            Assert.Contains(expectedUsage, output.ToString());
            Assert.Equal("", error.ToString());
        }

        [Fact]
        public async Task Main_ExitsWithAnErrorCodeWhenTheArgsAreNotValid()
        {
            // Action.
            var exitCode = await RunProgramProcessAsync("import", "youtube", "--not-an-option");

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
        [InlineData("**EthernaVideoImporter's help**", "--help")]
        [InlineData("**Help of the import command**", "import", "--help")]
        [InlineData("**Help of the import of a json list, with the format of the list**", "import", "json", "--help")]
        public async Task Main_PrintsTheHelpEmbeddedInTheReadme(string readmeTitle, params string[] args)
        {
            // Setup.
            var readmeLines = await File.ReadAllLinesAsync(Path.Combine(FindRepositoryPath(), "README.md"), TestContext.Current.CancellationToken);
            var readmeHelpLines = readmeLines
                .SkipWhile(l => l != readmeTitle).Skip(1)
                .SkipWhile(l => l != "```").Skip(1)
                .TakeWhile(l => l != "```");

            // Action.
            await Program.Main(args);

            // Assert.
            Assert.Equal(
                string.Join('\n', readmeHelpLines).Trim(),
                output.ToString().ReplaceLineEndings("\n").Trim());
        }

        [Theory]
        [InlineData(new string[0], "Usage:  evi [OPTIONS] COMMAND")]
        [InlineData(new[] { "-h" }, "Usage:  evi [OPTIONS] COMMAND")]
        [InlineData(new[] { "--help" }, "Usage:  evi [OPTIONS] COMMAND")]
        [InlineData(new[] { "--dry", "--help" }, "Usage:  evi [OPTIONS] COMMAND")]
        [InlineData(new[] { "import" }, "Usage:  evi import [OPTIONS] COMMAND")]
        [InlineData(new[] { "import", "--force", "--help" }, "Usage:  evi import [OPTIONS] COMMAND")]
        [InlineData(new[] { "import", "directory" }, "Usage:  evi import directory [OPTIONS] DIRECTORY")]
        [InlineData(new[] { "import", "file" }, "Usage:  evi import file [OPTIONS] VIDEO_URI")]
        [InlineData(new[] { "import", "file", "--title", "My title", "--help" }, "Usage:  evi import file [OPTIONS] VIDEO_URI")]
        [InlineData(new[] { "import", "json" }, "Usage:  evi import json [OPTIONS] LIST_URI")]
        [InlineData(new[] { "import", "json", "-h" }, "Usage:  evi import json [OPTIONS] LIST_URI")]
        [InlineData(new[] { "import", "json", "--dry", "--help" }, "Usage:  evi import json [OPTIONS] LIST_URI")]
        [InlineData(new[] { "import", "youtube" }, "Usage:  evi import youtube [OPTIONS] SOURCE_URI [SOURCE_URI ...]")]
        [InlineData(new[] { "import", "youtube", "--help" }, "Usage:  evi import youtube [OPTIONS] SOURCE_URI [SOURCE_URI ...]")]
        public async Task Main_PrintsTheHelpOfEveryCommand(string[] args, string expectedUsage)
        {
            // Action.
            var exitCode = await Program.Main(args);

            // Assert.
            Assert.Equal(0, exitCode);
            Assert.Contains(expectedUsage, output.ToString());
            Assert.DoesNotContain("Exception", output.ToString());
            Assert.Equal("", error.ToString());
        }

        [Theory]
        [InlineData("evi: '--dri' is not a valid option.", "--dri", "import", "json")]
        [InlineData("evi import json: '--dri' is not a valid option.", "import", "json", "--dri")]
        [InlineData("evi import youtube: '--dri' is not a valid option.", "import", "youtube", "--dri")]
        public async Task Main_RefusesAnOptionThatDoesNotExist(string expectedError, params string[] args)
        {
            // Action.
            var exitCode = await Program.Main(args);

            // Assert.
            //a mistyped option is never taken as a source, with the run going on without it
            Assert.Equal(2, exitCode); //the run doesn't complete
            Assert.Equal(expectedError, error.ToString().Trim());
            Assert.Equal("", output.ToString());
        }

        [Theory]
        [InlineData("evi import youtube", "import", "--ttl", "1", "youtube", "--force")]
        [InlineData("evi import youtube", "import", "youtube", "--ttl", "1")]
        public async Task Main_ReportsOnceTheViolatedRequirementsOfTheOptions(string expectedCommandPath, params string[] args)
        {
            // Action.
            var exitCode = await Program.Main(args);

            // Assert.
            //the args are parsed once, also the options given after the command
            Assert.Equal(2, exitCode); //the run doesn't complete
            //the expected lines are joined here, not by the line ending the source file is checked out with
            Assert.Equal(
                $"{expectedCommandPath}: invalid options:\n  --ttl has min value 2.",
                error.ToString().ReplaceLineEndings("\n").Trim());
            Assert.Equal("", output.ToString());
        }

        [Theory]
        [InlineData("evi import: 'vimeo' is not a valid command.", "import", "vimeo", VideoUrl)]
        [InlineData("evi: -k requires 1 arg: string.", "-k")]
        [InlineData("evi import: 'one-year' is not valid for --ttl int32.", "import", "--ttl", "one-year")]
        [InlineData("evi import: Invalid cookie without-value", "import", "--yt-cookies", "first=1; without-value")]
        [InlineData("evi import: Not found the YouTube cookies file /missing/cookies.txt", "import", "--yt-cookies-file", "/missing/cookies.txt")]
        [InlineData("evi import: 'huge' is not valid for --bitrate-reduction ffmpegbitratereduction.", "import", "--bitrate-reduction", "huge")]
        [InlineData("evi import: 'fastest' is not valid for --ffmpeg-preset ffmpegh264preset.", "import", "--ffmpeg-preset", "fastest")]
        [InlineData("evi: 'not a url' is not an absolute http or https url for --gateway-url.", "--gateway-url", "not a url")]
        [InlineData("evi import youtube: 'not a url' is not an absolute http or https url for --gateway-url.", "import", "youtube", "--gateway-url", "not a url")]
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
        public async Task RunAsync_CancelsTheRunAtTheFirstCancelKey()
        {
            // Setup.
            //the key is pressed while the evi command runs, before the import
            var cancelKeyPress = CreateCancelKeyPress();
            var ioServiceMock = new Mock<IIoService>();
            ioServiceMock.Setup(io => io.WriteLine("Dry Run", false))
                .Callback(() => ioServiceMock.Raise(io => io.CancelKeyPress += null, cancelKeyPress));
            using var cancellation = new CancellationTokenSource();

            // Action.
            var exitCode = await RunDryImportAsync(ioServiceMock.Object, cancellation);

            // Assert.
            Assert.True(cancelKeyPress.Cancel); //the process keeps running, to end the run
            Assert.Equal(130, exitCode);
            ioServiceMock.Verify(io => io.WriteErrorLine("Canceled.", false), Times.Once);
        }

        [Fact]
        public async Task RunAsync_EndsTheProcessAtTheSecondCancelKey()
        {
            // Setup.
            var firstCancelKeyPress = CreateCancelKeyPress();
            var secondCancelKeyPress = CreateCancelKeyPress();
            var ioServiceMock = new Mock<IIoService>();
            ioServiceMock.Setup(io => io.WriteLine("Dry Run", false))
                .Callback(() =>
                {
                    ioServiceMock.Raise(io => io.CancelKeyPress += null, firstCancelKeyPress);
                    ioServiceMock.Raise(io => io.CancelKeyPress += null, secondCancelKeyPress);
                });
            using var cancellation = new CancellationTokenSource();

            // Action.
            await RunDryImportAsync(ioServiceMock.Object, cancellation);

            // Assert.
            Assert.True(firstCancelKeyPress.Cancel);
            Assert.False(secondCancelKeyPress.Cancel);
        }

        [Fact]
        public async Task RunAsync_ReportsACanceledRun()
        {
            // Setup.
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();

            // Action.
            var exitCode = await RunDryImportAsync(new ConsoleIoService(), cancellation);

            // Assert.
            Assert.Equal(130, exitCode);
            Assert.Equal("Canceled.", error.ToString().Trim());
            Assert.DoesNotContain("Exception", output.ToString());
        }

        [Fact]
        public async Task RunAsync_ReportsAnArgumentExceptionOfTheRunWhole()
        {
            // Setup.
            //an ArgumentException thrown while the evi command runs is not a mistake in the args
            var ioServiceMock = new Mock<IIoService>();
            ioServiceMock.Setup(io => io.WriteLine("Dry Run", false))
                .Throws(new ArgumentException("Value cannot be null. (Parameter 'batchId')"));
            using var cancellation = new CancellationTokenSource();

            // Action.
            var exitCode = await RunDryImportAsync(ioServiceMock.Object, cancellation);

            // Assert.
            //written with its type and its stack trace, as any other error of the run
            Assert.Equal(2, exitCode);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(
                    It.Is<string>(e =>
                        e.StartsWith(
                            "System.ArgumentException: Value cannot be null. (Parameter 'batchId')",
                            StringComparison.Ordinal) &&
                        e.Contains(" at ", StringComparison.Ordinal)),
                    false),
                Times.Once);
        }

        [Fact]
        public async Task RunAsync_StopsListeningToTheCancelKeyAfterTheRun()
        {
            // Setup.
            var cancelKeyPress = CreateCancelKeyPress();
            var ioServiceMock = new Mock<IIoService>();
            using var cancellation = new CancellationTokenSource();
            await Program.RunAsync(["--help"], ioServiceMock.Object, cancellation);

            // Action.
            ioServiceMock.Raise(io => io.CancelKeyPress += null, cancelKeyPress);

            // Assert.
            Assert.False(cancelKeyPress.Cancel);
            Assert.False(cancellation.IsCancellationRequested);
        }

        // Helpers.
        /// <summary>
        /// Create the args of a Ctrl+C pressed, whose constructor is not public
        /// </summary>
        private static ConsoleCancelEventArgs CreateCancelKeyPress() =>
            (ConsoleCancelEventArgs)Activator.CreateInstance(
                typeof(ConsoleCancelEventArgs),
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                [ConsoleSpecialKey.ControlC],
                CultureInfo.InvariantCulture)!;

        /// <summary>
        /// Execute a command line on the services of the program, with an importer that records the import it runs
        /// </summary>
        private static async Task<FakeVideoImporterService.Import> ExecuteImportAsync(params string[] args)
        {
            List<FakeVideoImporterService.Import> imports = [];
            var services = new ServiceCollection();
            var commandLine = Program.ConfigureServices(services, Mock.Of<IIoService>(), args);
            services.AddSingleton(Mock.Of<IAppVersionService>()); //asks nothing to GitHub
            services.AddTransient<IVideoImporterService>(sp => new FakeVideoImporterService(imports, sp));
            await using var serviceProvider = services.BuildServiceProvider(validateScopes: true);

            await serviceProvider.GetRequiredService<ICommandManager>().ExecuteAsync(
                commandLine,
                TestContext.Current.CancellationToken);

            return Assert.Single(imports);
        }

        private static string FindRepositoryPath()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EthernaVideoImporter.sln")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new InvalidOperationException("Can't find the repository");
        }

        /// <summary>
        /// Run an import in dry mode, whose results go in a directory that doesn't exist: the import fails before any
        /// request, unless the run is canceled before it
        /// </summary>
        private Task<int> RunDryImportAsync(IIoService ioService, CancellationTokenSource cancellation) =>
            Program.RunAsync(
                ["--dry", "--ignore-update", "import", "-w", tempDirectory.GetPath("missing", "results.json"), "youtube", VideoUrl],
                ioService,
                cancellation);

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
