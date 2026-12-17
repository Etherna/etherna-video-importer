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

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Import.Steps
{
    /// <summary>
    /// A step of the import of a video, working on one video at a time: the video holds the place of the step while
    /// the step works on it, and keeps it once the step is done, until it takes the place of the next step
    /// </summary>
    /// <param name="name">The name of the step, in the prefix of its lines</param>
    internal abstract class ImportStepBase(string name) : IDisposable
    {
        // Fields.
        private readonly SemaphoreSlim place = new(1, 1);

        // Properties.
        public string Name { get; } = name;

        // Methods.
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Whether the import of a video needs the step, once the steps before it are done
        /// </summary>
        public abstract bool IsNeededBy(VideoImport import);

        public void LeavePlace() => place.Release();

        /// <summary>
        /// Work on a video. Called holding the place of the step
        /// </summary>
        public abstract Task RunAsync(VideoImport import, ImportRun run, CancellationToken cancellationToken);

        public Task TakePlaceAsync() => place.WaitAsync();

        /// <summary>
        /// Take the place of the step for a video, waiting for it, and only then leave the place it holds. A canceled
        /// wait takes no place
        /// </summary>
        /// <param name="heldStep">The step whose place the video holds</param>
        /// <param name="cancellationToken">The cancellation token</param>
        /// <returns>This step, whose place the video holds now</returns>
        public async Task<ImportStepBase> TakePlaceFromAsync(
            ImportStepBase heldStep,
            CancellationToken cancellationToken)
        {
            await place.WaitAsync(cancellationToken);

            //a place freed while its wait is canceled is given to the wait anyway
            if (cancellationToken.IsCancellationRequested)
            {
                place.Release();
                throw new OperationCanceledException(cancellationToken);
            }

            heldStep.LeavePlace();
            return this;
        }

        // Protected methods.
        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
                place.Dispose();
        }
    }
}
