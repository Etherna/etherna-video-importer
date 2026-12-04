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
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Core.Models.Domain;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    internal sealed class Program
    {
        // Consts.
        private const string HttpClientName = "ethernaAuthnHttpClient";

        // Methods.
        public static async Task<int> Main(string[] args)
        {
            var ioService = new ConsoleIoService();

#pragma warning disable CA1031
            try
            {
                var services = new ServiceCollection();
                var commandLine = ConfigureServices(services, args);
                await using var serviceProvider = services.BuildServiceProvider();

                // Start evi command.
                await serviceProvider.GetRequiredService<ICommandManager>().ExecuteAsync(commandLine);

                //the outcome of the import, recorded by the run: a help leaves it untouched
                return serviceProvider.GetRequiredService<ImportOutcome>().ExitCode;
            }
            catch (ArgumentException e)
            {
                //a mistake in the args: its message is meant for the user
                ioService.WriteErrorLine(e.Message);
                return ImportOutcome.FailureExitCode;
            }
            catch (Exception e)
            {
                //the run didn't complete
                ioService.WriteErrorLine(e.ToString());
                return ImportOutcome.FailureExitCode;
            }
#pragma warning restore CA1031
        }

        // Internal methods.
        /// <summary>
        /// Register the services of the program, configured by the options of the evi command, wherever the args
        /// give them
        /// </summary>
        /// <param name="services">The services to register to</param>
        /// <param name="args">The args of the program</param>
        /// <returns>The command line parsed from the args, which the services are configured for</returns>
        /// <exception cref="ArgumentException">The args are not valid. The message is meant for the user</exception>
        internal static ParsedCommandLine ConfigureServices(IServiceCollection services, string[] args)
        {
            //commands, with the io service writing the log of the import on the standard error, leaving the standard
            //output to the data, like the help and the results: its lines start with the time stamp, unless a write
            //refuses it
            var commands = services.AddCliHelper<ConsoleIoService>(
                    ioServiceOptions: new IoServiceOptions { IsLogOnStandardError = true, IsTimeStampAdded = true })
                .AddCommand<EviCommand>(subCommands => subCommands
                    .AddCommand<Commands.Evi.JsonCommand>()
                    .AddCommand<Commands.Evi.YouTubeCommand>());

            // Parse the args, before the services they configure are built.
            var commandLine = commands.Parse<EviCommand>(args);
            var eviCommandOptions = commandLine.GetOptions<EviCommandOptions>();

            //services
            services.AddImporterServices(eviCommandOptions);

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

            //the sdk registers a factory of index clients, the core services use the client of the etherna index
            services.AddSingleton(sp => sp.GetRequiredService<IEthernaUserIndexClientFactory>().Create(
#if DEVENV
                new Uri("https://localhost:44357/", UriKind.Absolute)
#else
                new Uri(EthernaUserClientsBuilder.DefaultIndexUrl, UriKind.Absolute)
#endif
                ));

            return commandLine;
        }
    }
}
