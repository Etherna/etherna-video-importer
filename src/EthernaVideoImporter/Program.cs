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

using Etherna.CliHelper;
using Etherna.CliHelper.Commands;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Users;
using Etherna.Sdk.Users.Index.Clients;
using Etherna.SwarmSdk;
using Etherna.VideoImporter.Commands;
using Etherna.VideoImporter.Commands.Evi;
using Etherna.VideoImporter.Commands.Evi.Import;
using Etherna.VideoImporter.Models.Domain;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    internal sealed class Program
    {
        // Consts.
        private const string HttpClientName = "ethernaAuthnHttpClient";
        //the io service writes the log of the import on the standard error, leaving the standard output to the data,
        //like the help and the results: its lines start with the time stamp, unless a write refuses it
        internal static readonly IoServiceOptions IoServiceOptions = new()
        {
            IsLogOnStandardError = true,
            IsTimeStampAdded = true
        };

        // Methods.
        public static async Task<int> Main(string[] args)
        {
            // The first SIGTERM cancels the run, as the first Ctrl+C does (see RunAsync), and the run it cancels ends
            // with the exit code of a process terminated by it.
            using var cancellation = new CancellationTokenSource();
            var isTerminated = false;
            using var sigTermRegistration = PosixSignalRegistration.Create(
                PosixSignal.SIGTERM,
                context =>
                {
                    context.Cancel = CancelRun(cancellation);
                    isTerminated |= context.Cancel;
                });

            var exitCode = await RunAsync(args, new ConsoleIoService(IoServiceOptions), cancellation);
            return isTerminated && exitCode == ImportOutcome.InterruptedExitCode ?
                ImportOutcome.TerminatedExitCode :
                exitCode;
        }

        // Internal methods.
        /// <summary>
        /// Register the services of the program, with the Etherna clients configured by the options of the evi command,
        /// wherever the args give them
        /// </summary>
        /// <param name="services">The services to register to</param>
        /// <param name="ioService">The io service of the run, which the commands and the services write through</param>
        /// <param name="args">The args of the program</param>
        /// <returns>The command line parsed from the args, which the services are configured for</returns>
        /// <exception cref="CommandLineException">The args are not valid. The message is meant for the user</exception>
        internal static ParsedCommandLine ConfigureServices(
            IServiceCollection services,
            IIoService ioService,
            string[] args)
        {
            //commands
            var commands = services.AddCliHelper(ioService)
                .AddCommand<EviCommand>(evi => evi
                    .AddCommand<ImportCommand>(import => import
                        .AddCommand<DirectoryCommand>()
                        .AddCommand<FileCommand>()
                        .AddCommand<JsonCommand>()
                        .AddCommand<YouTubeCommand>()));

            // Parse the args, before the clients they configure are registered.
            var commandLine = commands.Parse<EviCommand>(args);
            var eviCommandOptions = commandLine.GetOptions<EviCommandOptions>();

            //services
            services.AddImporterServices();

            // Register etherna service clients.
            var ethernaClientsBuilder = services.AddEthernaUserClients(
                CommonConsts.EthernaVideoImporterClientId,
                null,
                11420,
#if DEVENV
                authority: "https://localhost:44379/",
#else
                authority: EthernaUserClientsBuilder.DefaultSsoUrl,
#endif
                httpClientName: HttpClientName);
            ethernaClientsBuilder.AddEthernaGatewayClient(
                    apiCompatibility: eviCommandOptions.UseBeeApi.IsFound ? SwarmClients.Bee : SwarmClients.Beehive,
                    dryMode: eviCommandOptions.IsDryRun.IsFound,
#if DEVENV
                    gatewayBaseUrl: eviCommandOptions.CustomGatewayUrl.Value ?? "http://localhost:1633/"
#else
                    gatewayBaseUrl: eviCommandOptions.CustomGatewayUrl.Value ?? EthernaUserClientsBuilder.DefaultGatewayUrl
#endif
                    )
                .AddEthernaIndexClient();

            //the sdk registers a factory of index clients, the services of the import use the client of the etherna index
            services.AddSingleton(sp => sp.GetRequiredService<IEthernaUserIndexClientFactory>().Create(
#if DEVENV
                new Uri("https://localhost:44357/", UriKind.Absolute)
#else
                new Uri(EthernaUserClientsBuilder.DefaultIndexUrl, UriKind.Absolute)
#endif
                ));

            return commandLine;
        }

        /// <summary>
        /// Run the program: configure its services from the args, and execute the command line they give. The first
        /// cancel key pressed cancels the run, so the import stops cleanly, and a second one ends the process at
        /// once, as it would without this handler
        /// </summary>
        /// <param name="args">The args of the program</param>
        /// <param name="ioService">The io service of the run, which the commands and the services write through,
        /// and the errors are reported on</param>
        /// <param name="cancellation">Cancels the run, handing its token to every command</param>
        /// <returns>The exit code of the program, the one of an interrupted process when the run is canceled</returns>
        internal static async Task<int> RunAsync(
            string[] args,
            IIoService ioService,
            CancellationTokenSource cancellation)
        {
            ArgumentNullException.ThrowIfNull(ioService);
            ArgumentNullException.ThrowIfNull(cancellation);

            ConsoleCancelEventHandler onCancelKeyPress = (_, e) => e.Cancel = CancelRun(cancellation);
            ioService.CancelKeyPress += onCancelKeyPress;

#pragma warning disable CA1031
            try
            {
                var services = new ServiceCollection();
                var commandLine = ConfigureServices(services, ioService, args);
                //a service of an import built out of its scope would ignore its options: it fails instead
                await using var serviceProvider = services.BuildServiceProvider(validateScopes: true);

                // Start evi command.
                await serviceProvider.GetRequiredService<ICommandManager>().ExecuteAsync(
                    commandLine,
                    cancellation.Token);

                //the outcome of the import, recorded by the run: a help leaves it untouched
                return serviceProvider.GetRequiredService<ImportOutcome>().ExitCode;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                ioService.WriteErrorLine("Canceled.", false);
                return ImportOutcome.InterruptedExitCode;
            }
            catch (CommandLineException e)
            {
                //a mistake in the args: its message is meant for the user
                ioService.WriteErrorLine(e.Message, false);
                return ImportOutcome.FailureExitCode;
            }
            catch (Exception e)
            {
                //the run didn't complete
                ioService.WriteErrorLine(e.ToString(), false);
                return ImportOutcome.FailureExitCode;
            }
            finally
            {
                ioService.CancelKeyPress -= onCancelKeyPress;
            }
#pragma warning restore CA1031
        }

        // Helpers.
        /// <summary>
        /// Cancel the run at the first request to stop it, by the cancel key or by a signal, and leave a second one
        /// to end the process
        /// </summary>
        /// <param name="cancellation">Cancels the run</param>
        /// <returns>Whether the process keeps running, to end the run canceled</returns>
        private static bool CancelRun(CancellationTokenSource cancellation)
        {
            if (cancellation.IsCancellationRequested)
                return false;

            cancellation.Cancel();
            return true;
        }
    }
}
