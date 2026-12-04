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
using Etherna.VideoImporter.Core;
using Etherna.VideoImporter.Devcon.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Devcon.Commands
{
    [CommandDescription(
        "Tool to import videos on Etherna from Devcon archive",
        Details = """
            Program distributed under AGPLv3 license. Copyright since 2022 by Etherna SA.
            You can find source code at: https://github.com/Etherna/etherna-video-importer
            """)]
    internal sealed class EvidCommand(
        IEthernaVideoImporter importer,
        DevconVideoProvider videoProvider)
        : CommandBase<EvidCommandArguments, EvidCommandOptions>
    {
        // Protected methods.
        protected override async Task ExecuteAsync(string[] commandArgs, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(commandArgs);

            if (Options.IsDryRun.IsFound)
                IoService.WriteLine("Dry Run", false);

            await importer.RunAsync(
                videoProvider,
                [Arguments.VideoFolderPath.Value!],
                Options.RemoveUnrecognizedVideos.IsFound,
                Options.RemoveMissingVideosFromSource.IsFound,
                Options.ForceVideoUpload.IsFound,
                Options.FundVideosDownload.IsFound,
                Options.Pin.IsFound,
                Options.DefundRemovedVideosPin.IsFound,
                Options.IgnoreUpdate.IsFound,
                cancellationToken);
        }
    }
}
