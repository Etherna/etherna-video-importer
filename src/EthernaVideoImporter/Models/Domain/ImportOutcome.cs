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

namespace Etherna.VideoImporter.Models.Domain
{
    /// <summary>
    /// The outcome of an import run, which the program gives to the shell with its exit code: whether a script
    /// can rely on the results of the run. The importer records here what went wrong without failing the run,
    /// while a run that fails with an exception exits with <see cref="FailureExitCode"/>.
    /// </summary>
    internal sealed class ImportOutcome
    {
        // Consts.
        /// <summary>
        /// The run completed, and every video and removal succeeded
        /// </summary>
        public const int SuccessExitCode = 0;

        /// <summary>
        /// The run completed, and some videos or removals failed: the results say which
        /// </summary>
        public const int FailedResultsExitCode = 1;

        /// <summary>
        /// The run did not complete, or its results are incomplete: they don't say everything that happened
        /// </summary>
        public const int FailureExitCode = 2;

        /// <summary>
        /// Ctrl+C canceled the run: the exit code a shell reports for a process ended by it, 128 + SIGINT
        /// </summary>
        public const int InterruptedExitCode = 130;

        /// <summary>
        /// SIGTERM canceled the run: the exit code a shell reports for a process ended by it, 128 + SIGTERM
        /// </summary>
        public const int TerminatedExitCode = 143;

        // Properties.
        public int ExitCode =>
            IsStopped || IsReportIncomplete ? FailureExitCode :
            HasFailedResults ? FailedResultsExitCode :
            SuccessExitCode;

        /// <summary>
        /// Whether the import of a video, or a removal from the index, failed
        /// </summary>
        public bool HasFailedResults { get; set; }

        /// <summary>
        /// Whether a result could not be reported
        /// </summary>
        public bool IsReportIncomplete { get; set; }

        /// <summary>
        /// Whether the run stopped before importing, like it does for a new version of the tool
        /// </summary>
        public bool IsStopped { get; set; }
    }
}
