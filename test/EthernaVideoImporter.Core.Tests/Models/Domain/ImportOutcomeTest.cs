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

using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    public class ImportOutcomeTest
    {
        [Theory]
        [InlineData(false, false, false, 0)] //the run completed, everything succeeded: also a run printing the help
        [InlineData(true, false, false, 1)]  //the run completed, the results say what failed
        [InlineData(false, true, false, 2)]  //the results don't say everything
        [InlineData(true, true, false, 2)]
        [InlineData(false, false, true, 2)]  //the run imported nothing
        [InlineData(true, true, true, 2)]
        public void ExitCode_TellsWhetherTheResultsCanBeReliedOn(
            bool hasFailedResults,
            bool isReportIncomplete,
            bool isStopped,
            int expectedExitCode)
        {
            // Setup.
            var outcome = new ImportOutcome
            {
                HasFailedResults = hasFailedResults,
                IsReportIncomplete = isReportIncomplete,
                IsStopped = isStopped
            };

            // Assert.
            Assert.Equal(expectedExitCode, outcome.ExitCode);
        }

        [Fact]
        public void ExitCodes_AreTheOnesOfTheReadme()
        {
            // Assert.
            Assert.Equal(0, ImportOutcome.SuccessExitCode);
            Assert.Equal(1, ImportOutcome.FailedResultsExitCode);
            Assert.Equal(2, ImportOutcome.FailureExitCode);
        }
    }
}
