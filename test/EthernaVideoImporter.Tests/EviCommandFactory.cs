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
using Etherna.CliHelper.Services;
using Etherna.VideoImporter.Commands;
using Etherna.VideoImporter.Commands.Evi;
using Etherna.VideoImporter.Commands.Evi.Import;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// Builds the evi command on the tree of its commands, as the program registers it, with the import launcher
    /// of the test
    /// </summary>
    internal static class EviCommandFactory
    {
        // Methods.
        public static EviCommand Create(
            IIoService ioService,
            IImportLauncherService importLauncherService,
            IAppVersionService? appVersionService = null,
            ImportOutcome? importOutcome = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton(appVersionService ?? Mock.Of<IAppVersionService>());
            services.AddSingleton(importLauncherService);
            services.AddSingleton(importOutcome ?? new ImportOutcome());
            services.AddCliHelper(ioService)
                .AddCommand<EviCommand>(evi => evi
                    .AddCommand<ImportCommand>(import => import
                        .AddCommand<DirectoryCommand>()
                        .AddCommand<FileCommand>()
                        .AddCommand<JsonCommand>()
                        .AddCommand<YouTubeCommand>()));

            return services.BuildServiceProvider().GetRequiredService<EviCommand>();
        }
    }
}
