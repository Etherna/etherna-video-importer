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

namespace Etherna.VideoImporter.Options
{
    public class YouTubeVideoProviderOptionsValidationTest
    {
        // Tests.
        [Fact]
        public void Validate_FailsWithoutUrls()
        {
            // Setup.
            var validation = new YouTubeVideoProviderOptionsValidation();

            // Action.
            var result = validation.Validate(null, new YouTubeVideoProviderOptions { SourceUrls = [] });

            // Assert.
            Assert.True(result.Failed);
            Assert.Equal("Empty YouTube urls", result.FailureMessage);
        }

        [Fact]
        public void Validate_SucceedsWithAtLeastOneUrl()
        {
            // Setup.
            var validation = new YouTubeVideoProviderOptionsValidation();

            // Action.
            var result = validation.Validate(null, new YouTubeVideoProviderOptions
            {
                SourceUrls = ["https://youtu.be/dQw4w9WgXcQ"]
            });

            // Assert.
            Assert.True(result.Succeeded);
        }
    }
}
