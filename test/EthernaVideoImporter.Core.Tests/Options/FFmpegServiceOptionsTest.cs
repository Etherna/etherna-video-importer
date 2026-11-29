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

using Etherna.VideoImporter.Core.Models.FFmpeg;
using Xunit;

namespace Etherna.VideoImporter.Core.Options
{
    public class FFmpegServiceOptionsTest
    {
        // Tests.
        [Fact]
        public void Constructor_SetsTheDeclaredDefaults()
        {
            // Action.
            var options = new FFmpegServiceOptions();

            // Assert.
            Assert.Equal(FFmpegServiceOptions.DefaultBitrateReduction, options.BitrateReduction);
            Assert.Equal(FFmpegServiceOptions.DefaultFFmpegPreset, options.Preset);
        }

        [Fact]
        public void Constructor_SetsNoCustomFFmpegFolder()
        {
            // Action.
            var options = new FFmpegServiceOptions();

            // Assert.
            Assert.Null(options.CustomFFmpegFolderPath);
        }

        [Fact]
        public void DeclaredDefaults_AreNormalReductionAndMediumPreset()
        {
            // Assert.
            Assert.Equal(FFmpegBitrateReduction.Normal, FFmpegServiceOptions.DefaultBitrateReduction);
            Assert.Equal(FFmpegH264Preset.Medium, FFmpegServiceOptions.DefaultFFmpegPreset);
        }
    }
}
