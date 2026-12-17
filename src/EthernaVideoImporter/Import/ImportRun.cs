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

using Etherna.Authentication.Native;
using Etherna.Sdk.Users.Index.Models;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import
{
    /// <summary>
    /// What the import of the videos of a run shares: the source, the user, the index, the options of the run and
    /// its results. The end of the session cancels every step, through the cancellation of the import, linked to the
    /// one of the run
    /// </summary>
    internal sealed class ImportRun(
        IVideoProvider videoProvider,
        WorkingDirectory workingDirectory,
        int videoCount,
        string userEthAddress,
        IEnumerable<IndexedVideo> userVideosOnIndex,
        int videoTitleMaxLength,
        int videoDescriptionMaxLength,
        bool forceVideoUpload,
        bool fundDownload,
        bool fundPinning,
        ImportResults results,
        CancellationToken cancellationToken)
        : IDisposable
    {
        // Fields.
        private EthernaSessionEndedException? sessionEndedException;

        // Properties.
        public CancellationTokenSource Cancellation { get; } =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        public CancellationToken CancellationToken { get; } = cancellationToken;
        public bool ForceVideoUpload { get; } = forceVideoUpload;
        public bool FundDownload { get; } = fundDownload;
        public bool FundPinning { get; } = fundPinning;
        public ImportResults Results { get; } = results;
        public EthernaSessionEndedException? SessionEndedException => sessionEndedException;
        public string UserEthAddress { get; } = userEthAddress;
        public IndexedVideo[] UserVideosOnIndex { get; } = userVideosOnIndex.ToArray();
        public int VideoCount { get; } = videoCount;
        public int VideoDescriptionMaxLength { get; } = videoDescriptionMaxLength;
        public IVideoProvider VideoProvider { get; } = videoProvider;
        public int VideoTitleMaxLength { get; } = videoTitleMaxLength;
        public WorkingDirectory WorkingDirectory { get; } = workingDirectory;

        // Methods.
        public void Dispose() => Cancellation.Dispose();

        /// <summary>
        /// Stop every step at the end of the session, which is the reason the run stops with: only the first end is
        /// kept
        /// </summary>
        /// <returns>Whether this end of the session is the first one</returns>
        public async Task<bool> StopAtTheEndOfTheSessionAsync(EthernaSessionEndedException sessionEnded)
        {
            if (Interlocked.CompareExchange(ref sessionEndedException, sessionEnded, null) is not null)
                return false;

            await Cancellation.CancelAsync();
            return true;
        }
    }
}
