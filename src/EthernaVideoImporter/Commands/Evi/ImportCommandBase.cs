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
using Etherna.VideoImporter.Core.Services;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Commands.Evi
{
    /// <summary>
    /// Base of the commands importing the videos of a source, with the options of the evi command
    /// </summary>
    internal abstract class ImportCommandBase<TArguments>(
        IEthernaVideoImporter importer)
        : CommandWithArgumentsBase<TArguments>
        where TArguments : CommandArgumentsBase, new()
    {
        // Protected methods.
        protected Task ImportAsync(
            IVideoProvider videoProvider,
            IEnumerable<string> sourceUris,
            CancellationToken cancellationToken)
        {
            var options = GetParentCommand<EviCommand>().Options;
            return importer.RunAsync(
                videoProvider,
                sourceUris,
                options.RemoveUnrecognizedVideos.IsFound,
                options.RemoveMissingVideosFromSource.IsFound,
                options.ForceVideoUpload.IsFound,
                options.FundVideosDownload.IsFound,
                options.Pin.IsFound,
                options.DefundRemovedVideosPin.IsFound,
                options.IgnoreUpdate.IsFound,
                cancellationToken);
        }
    }
}
