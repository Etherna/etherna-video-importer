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

using Etherna.SwarmSdk.Models;
using Xunit;

namespace Etherna.VideoImporter.Core.Utilities
{
    public class UrlBuilderTest
    {
        // Consts.
        private const string IndexId = "6529ea2c8fd3b6ea0c5ad1d2";
        private static readonly SwarmReference Reference =
            SwarmReference.FromString("4b3e3d5a6d0d3b1c7c0f0f7f1c5e9d8a7b6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e");

        // Tests.
        [Fact]
        public void BuildEmbeddedIndexUrl_AppendsTheIndexIdToTheEmbedPrefix()
        {
            // Action.
            var result = UrlBuilder.BuildEmbeddedIndexUrl(IndexId);

            // Assert.
            Assert.Equal("https://etherna.io/embed/6529ea2c8fd3b6ea0c5ad1d2", result);
        }

        [Fact]
        public void BuildEmbeddedPermalinkUrl_AppendsTheReferenceToTheEmbedPrefix()
        {
            // Action.
            var result = UrlBuilder.BuildEmbeddedPermalinkUrl(Reference);

            // Assert.
            Assert.Equal(
                "https://etherna.io/embed/4b3e3d5a6d0d3b1c7c0f0f7f1c5e9d8a7b6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e",
                result);
        }

        [Fact]
        public void BuildNormalIndexUrl_AppendsTheIndexIdToTheWatchPrefix()
        {
            // Action.
            var result = UrlBuilder.BuildNormalIndexUrl(IndexId);

            // Assert.
            Assert.Equal("https://etherna.io/watch/6529ea2c8fd3b6ea0c5ad1d2", result);
        }

        [Fact]
        public void BuildNormalPermalinkUrl_AppendsTheReferenceToTheWatchPrefix()
        {
            // Action.
            var result = UrlBuilder.BuildNormalPermalinkUrl(Reference);

            // Assert.
            Assert.Equal(
                "https://etherna.io/watch/4b3e3d5a6d0d3b1c7c0f0f7f1c5e9d8a7b6c5d4e3f2a1b0c9d8e7f6a5b4c3d2e",
                result);
        }
    }
}
