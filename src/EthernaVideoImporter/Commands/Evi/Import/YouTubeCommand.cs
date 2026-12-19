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
using Etherna.VideoImporter.Services;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    [CommandDescription("Import from multiple YouTube links. Supports videos, channels and playlists urls")]
    internal sealed class YouTubeCommand(IImportLauncherService importLauncherService)
        : CommandWithArgumentsBase<YouTubeCommandArguments>
    {
        // Protected methods.
        protected override async Task ExecuteAsync(string[] commandArgs, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commandArgs);

            await importLauncherService.LaunchAsync<YouTubeVideoProvider, IEnumerable<string>>(
                Arguments.SourceUris.Values,
                GetParentCommand<EviCommand>().Options,
                GetParentCommand<ImportCommand>().Options,
                cancellationToken);
        }
    }
}
