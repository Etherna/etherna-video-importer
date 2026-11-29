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

using Etherna.VideoImporter.Core.Services;
using Moq;
using System;
using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    public class VideoImportResultTest
    {
        // Consts.
        private const string IndexId = "6529ea2c8fd3b6ea0c5ad1d2";

        // Fields.
        private readonly TestVideoMetadata sourceMetadata = new(Mock.Of<IVideoProvider>(), "source-id");

        // Tests.
        [Fact]
        public void Failed_KeepsTheSourceMetadataAndTheException()
        {
            // Setup.
            var exception = new InvalidOperationException("import failed");

            // Action.
            var result = new VideoImportResultFailed(sourceMetadata, exception);

            // Assert.
            Assert.Same(exception, result.Exception);
            Assert.Same(sourceMetadata, result.SourceMetadata);
        }

        [Fact]
        public void Failed_HasNoExceptionByDefault()
        {
            // Action.
            var result = new VideoImportResultFailed(sourceMetadata);

            // Assert.
            Assert.Null(result.Exception);
        }

        [Fact]
        public void Result_IsCompletedAtItsCreationInUtc()
        {
            // Setup.
            var before = DateTime.UtcNow;

            // Action.
            var result = new VideoImportResultFailed(sourceMetadata);

            // Assert.
            Assert.Equal(DateTimeKind.Utc, result.CompletedDateTime.Kind);
            Assert.InRange(result.CompletedDateTime, before, DateTime.UtcNow);
        }

        [Fact]
        public void Succeeded_FullUploadedReportsManifestAndContentUploaded()
        {
            // Setup.
            var reference = TestData.BuildReference(1);

            // Action.
            var result = VideoImportResultSucceeded.FullUploaded(sourceMetadata, IndexId, reference);

            // Assert.
            Assert.Equal(IndexId, result.IndexId);
            Assert.True(result.IsContentUploaded);
            Assert.True(result.IsManifestUploaded);
            Assert.Equal(reference, result.Reference);
            Assert.Same(sourceMetadata, result.SourceMetadata);
        }

        [Fact]
        public void Succeeded_ManifestUpdatedReportsOnlyTheManifestUploaded()
        {
            // Setup.
            var reference = TestData.BuildReference(2);

            // Action.
            var result = VideoImportResultSucceeded.ManifestUpdated(sourceMetadata, IndexId, reference);

            // Assert.
            Assert.Equal(IndexId, result.IndexId);
            Assert.False(result.IsContentUploaded);
            Assert.True(result.IsManifestUploaded);
            Assert.Equal(reference, result.Reference);
            Assert.Same(sourceMetadata, result.SourceMetadata);
        }

        [Fact]
        public void Succeeded_SkippedReportsNothingUploaded()
        {
            // Setup.
            var reference = TestData.BuildReference(3);

            // Action.
            var result = VideoImportResultSucceeded.Skipped(sourceMetadata, IndexId, reference);

            // Assert.
            Assert.Equal(IndexId, result.IndexId);
            Assert.False(result.IsContentUploaded);
            Assert.False(result.IsManifestUploaded);
            Assert.Equal(reference, result.Reference);
            Assert.Same(sourceMetadata, result.SourceMetadata);
        }
    }
}
