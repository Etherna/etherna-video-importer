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
using Xunit;

namespace Etherna.VideoImporter.Import.Steps
{
    public class ImportStepBaseTest
    {
        // Tests.
        [Fact]
        public async Task TakePlaceFromAsync_TakesNoPlaceFreedAsTheWaitIsCanceled()
        {
            // Setup.
            using var heldStep = new DownloadStep();
            using var step = new UploadWaitingStep();
            await heldStep.TakePlaceAsync();
            await step.TakePlaceAsync();
            using var cancellationTokenSource = new CancellationTokenSource();
            var takePlace = step.TakePlaceFromAsync(heldStep, cancellationTokenSource.Token);
            //the video holding the place leaves it as the import is canceled, before the wait sees the cancellation
            using var leavePlace = cancellationTokenSource.Token.Register(step.LeavePlace);

            // Action.
            await cancellationTokenSource.CancelAsync();

            // Assert.
            //the place stays free, and the video keeps the place it holds
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => takePlace);
            Assert.True(step.TakePlaceAsync().IsCompletedSuccessfully);
            Assert.False(heldStep.TakePlaceAsync().IsCompleted);
        }
    }
}
