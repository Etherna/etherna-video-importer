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
using Etherna.VideoImporter.Core.Models.Domain;
using Etherna.VideoImporter.Core.Services;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Devcon.Models.Domain
{
    /// <summary>
    /// The video of a file of the archive that can't be read. The file is still in the archive, so its video stays
    /// in the source, and fails its import with the error reading the file
    /// </summary>
    internal sealed class DevconUnreadableFileVideoMetadata(
        string devconFileRelativePath,
        Exception readException,
        IVideoProvider videoProvider)
        : VideoMetadataBase(videoProvider)
    {
        // Properties.
        public override string SourceId { get; } = DevconFileVideoMetadata.ToSourceId(devconFileRelativePath);
        public override IEnumerable<string> SourceOldIds { get; } =
            DevconFileVideoMetadata.ToSourceOldIds(devconFileRelativePath);

        // Methods.
        public override Task<bool> TryFetchMetadataAsync(IIoService ioService) =>
            Task.FromException<bool>(readException);
    }
}
