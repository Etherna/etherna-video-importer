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

using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Extensions;
using Etherna.SwarmSdk.Hashing;
using Etherna.VideoImporter.Models.Domain;
using Moq;
using System;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public sealed class MigrationServiceTest
    {
        // Consts.
        private const string Description = "My description";
        private const string SourceId = "source-id";
        private const string Title = "My title";

        // Fields.
        private readonly Hasher hasher = new();
        private readonly MigrationService migrationService;
        private readonly TestVideoMetadata sourceMetadata;

        // Constructor.
        public MigrationServiceTest()
        {
            migrationService = new MigrationService(hasher);
            sourceMetadata = BuildSourceMetadata(Title);
        }

        // Tests.
        [Theory]
        [InlineData("0.1.0")]
        [InlineData("0.2.9")]
        [InlineData("0.3.0")]
        [InlineData("0.3.10")]
        [InlineData("0.3.10.0")]
        public void DecideOperation_ImportsAllWhenTheClientVersionIsOlderThanTheCurrentManifestFormat(
            string clientVersion)
        {
            // Setup.
            //metadata are equal: the version alone requires the full import
            var indexedVideo = BuildIndexedVideo(clientVersion, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.ImportAll, result);
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        public void DecideOperation_ImportsAllWhenTheClientVersionIsMissing(string clientVersion)
        {
            // Setup.
            var indexedVideo = BuildIndexedVideo(clientVersion, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.ImportAll, result);
        }

        [Fact]
        public void DecideOperation_ImportsAllWithoutPersonalData()
        {
            // Setup.
            var indexedVideo = TestData.BuildIndexedVideo("index-id", null, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.ImportAll, result);
        }

        [Theory]
        [InlineData("0.3.11")]
        [InlineData("0.3.11.0")]
        [InlineData("0.4.0.0")]
        [InlineData("1.0.0")]
        public void DecideOperation_SkipsWhenTheMetadataAreEqual(string clientVersion)
        {
            // Setup.
            var indexedVideo = BuildIndexedVideo(clientVersion, Title, Description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.Skip, result);
        }

        [Fact]
        public void DecideOperation_ThrowsWithANullIndexedVideo()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => migrationService.DecideOperation(null!, sourceMetadata));
        }

        [Theory]
        [InlineData("Another title", Description)]
        [InlineData(Title, "Another description")]
        public void DecideOperation_UpdatesTheManifestWhenTheMetadataAreChanged(string title, string description)
        {
            // Setup.
            var indexedVideo = BuildIndexedVideo("0.4.0.0", title, description);

            // Action.
            var result = migrationService.DecideOperation(indexedVideo, sourceMetadata);

            // Assert.
            Assert.Equal(OperationType.UpdateManifest, result);
        }

        // Helpers.
        private IndexedVideo BuildIndexedVideo(string clientVersion, string title, string description) =>
            TestData.BuildIndexedVideo(
                "index-id",
                new VideoManifestPersonalData(
                    CommonConsts.ImporterIdentifier,
                    clientVersion,
                    "test-source",
                    hasher.ComputeHash(SourceId).ToHex()),
                title,
                description,
                TestData.BuildReference(1));

        private static TestVideoMetadata BuildSourceMetadata(string title) =>
            new(Mock.Of<IVideoProvider>(), SourceId, title, Description, TimeSpan.FromSeconds(10));
    }
}
