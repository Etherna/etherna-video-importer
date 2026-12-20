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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    [CommandDescription("Import a video file, local, online or on Swarm, asking for its title and description when not given")]
    internal sealed class FileCommand(IImportLauncherService importLauncherService)
        : CommandBase<FileCommandArguments, FileCommandOptions>
    {
        // Protected methods.
        protected override async Task ExecuteAsync(string[] commandArgs, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commandArgs);

            await importLauncherService.LaunchAsync<FileVideoProvider, FileVideoSource>(
                new FileVideoSource(
                    Arguments.VideoUri.Value!,
                    Options.Title.Value,
                    Options.Description.Value,
                    Options.ThumbnailUri.Value),
                GetParentCommand<EviCommand>().Options,
                GetParentCommand<ImportCommand>().Options,
                cancellationToken);
        }
    }
}
