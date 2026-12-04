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
using Xunit;

namespace Etherna.VideoImporter.Core.Models.Domain
{
    public class VideoRemovalResultTest
    {
        [Fact]
        public void Failed_KeepsTheVideoAndTheException()
        {
            // Setup.
            var exception = new InvalidOperationException("index unavailable");

            // Action.
            var result = VideoRemovalResult.Failed(
                VideoRemovalReason.Unrecognized,
                TestData.BuildIndexedVideo("index-id", lastValidManifestReference: TestData.BuildReference(1)),
                exception);

            // Assert.
            Assert.Same(exception, result.Exception);
            Assert.Equal("index-id", result.IndexId);
            Assert.False(result.IsRemoved);
            Assert.Equal(VideoRemovalReason.Unrecognized, result.Reason);
            Assert.Equal(TestData.BuildReference(1), result.Reference);
        }

        [Fact]
        public void Failed_ThrowsWithoutAnException()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => VideoRemovalResult.Failed(
                VideoRemovalReason.Missing,
                TestData.BuildIndexedVideo("index-id"),
                null!));
        }

        [Fact]
        public void Removed_IsCompletedAtItsCreationInUtc()
        {
            // Setup.
            var before = DateTime.UtcNow;

            // Action.
            var result = VideoRemovalResult.Removed(VideoRemovalReason.Missing, TestData.BuildIndexedVideo("index-id"));

            // Assert.
            Assert.Equal(DateTimeKind.Utc, result.CompletedDateTime.Kind);
            Assert.InRange(result.CompletedDateTime, before, DateTime.UtcNow);
        }

        [Fact]
        public void Removed_KeepsTheVideoWithoutAnException()
        {
            // Action.
            var result = VideoRemovalResult.Removed(VideoRemovalReason.Missing, TestData.BuildIndexedVideo("index-id"));

            // Assert.
            Assert.Null(result.Exception);
            Assert.Equal("index-id", result.IndexId);
            Assert.True(result.IsRemoved);
            Assert.Equal(VideoRemovalReason.Missing, result.Reason);
            Assert.Null(result.Reference); //a video without a valid manifest
        }

        [Fact]
        public void Removed_ThrowsWithoutAVideo()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => VideoRemovalResult.Removed(VideoRemovalReason.Missing, null!));
        }
    }
}
