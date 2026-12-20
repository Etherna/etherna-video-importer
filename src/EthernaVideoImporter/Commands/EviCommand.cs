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

namespace Etherna.VideoImporter.Commands
{
    [CommandDescription(
        "Tool to import videos on Etherna from different sources",
        Details = """
            Program distributed under AGPLv3 license. Copyright since 2022 by Etherna SA.
            You can find source code at: https://github.com/Etherna/etherna-video-importer
            """)]
    internal sealed class EviCommand(
        IAppVersionService appVersionService,
        ImportOutcome importOutcome)
        : CommandWithOptionsBase<EviCommandOptions>
    {
        // Protected methods.
        protected override async Task ExecuteAsync(string[] commandArgs, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commandArgs);

            IoService.WriteLine($"Etherna Video Importer (v{appVersionService.CurrentVersion})", false);
            IoService.WriteLine();

            // Check for new versions, unless they are ignored.
            if (!Options.IgnoreUpdate.IsFound &&
                await appVersionService.CheckNewVersionAsync(cancellationToken))
            {
                importOutcome.IsStopped = true;
                return;
            }

            if (Options.IsDryRun.IsFound)
                IoService.WriteLine("Dry Run", false);

            await ExecuteSubCommandAsync(commandArgs, cancellationToken);
        }
    }
}
