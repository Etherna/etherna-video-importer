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

using Etherna.VideoImporter.Core;
using System;
using Xunit;

namespace Etherna.VideoImporter.Devcon.Options
{
    public sealed class DevconOptionsValidationTest : IDisposable
    {
        // Fields.
        private readonly TempDirectory tempDirectory = new();

        // Dispose.
        public void Dispose() => tempDirectory.Dispose();

        // Tests.
        [Fact]
        public void ResultReporterValidation_FailsWhenTheResultFolderDoesNotExist()
        {
            // Setup.
            var missingFolderPath = tempDirectory.GetPath("missing");

            // Action.
            var result = new DevconResultReporterOptionsValidation().Validate(
                null,
                new DevconResultReporterOptions { ResultFolderPath = missingFolderPath });

            // Assert.
            Assert.True(result.Failed);
            Assert.Equal($"Not found directory at ({missingFolderPath})", result.FailureMessage);
        }

        [Fact]
        public void ResultReporterValidation_SucceedsWhenTheResultFolderExists()
        {
            // Action.
            var result = new DevconResultReporterOptionsValidation().Validate(
                null,
                new DevconResultReporterOptions { ResultFolderPath = tempDirectory.DirPath });

            // Assert.
            Assert.True(result.Succeeded);
        }

        [Fact]
        public void VideoProviderValidation_FailsWhenTheSourceFolderDoesNotExist()
        {
            // Setup.
            var missingFolderPath = tempDirectory.GetPath("missing");

            // Action.
            var result = new DevconVideoProviderOptionsValidation().Validate(
                null,
                new DevconVideoProviderOptions { DevconSourceFolderPath = missingFolderPath });

            // Assert.
            Assert.True(result.Failed);
            Assert.Equal($"Not found directory at ({missingFolderPath})", result.FailureMessage);
        }

        [Fact]
        public void VideoProviderValidation_SucceedsWhenTheSourceFolderExists()
        {
            // Action.
            var result = new DevconVideoProviderOptionsValidation().Validate(
                null,
                new DevconVideoProviderOptions { DevconSourceFolderPath = tempDirectory.DirPath });

            // Assert.
            Assert.True(result.Succeeded);
        }
    }
}
