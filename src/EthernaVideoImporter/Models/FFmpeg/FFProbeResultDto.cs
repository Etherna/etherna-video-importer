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

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Etherna.VideoImporter.Models.FFmpeg
{
    [SuppressMessage("ReSharper", "InconsistentNaming")]
    internal sealed class FFProbeResultDto
    {
        // Classes.
        internal sealed class DispositionResult
        {
            // Properties.
            /// <summary>1 on a picture attached to the file, as the cover of an audio file, 0 otherwise</summary>
            [JsonPropertyName("attached_pic")]
            public int AttachedPic { get; set; }
        }

        internal sealed class FormatResult
        {
            // Properties.
            /// <summary>The duration in seconds, that FFprobe writes as a string</summary>
            [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
            public decimal Duration { get; set; }
        }

        internal sealed class StreamResult
        {
            // Properties.
            /// <summary>The average frame rate, as a fraction: 0/0 on a stream that has none</summary>
            [JsonPropertyName("avg_frame_rate")]
            public string? AvgFrameRate { get; set; }

            [JsonPropertyName("codec_name")]
            public string? CodecName { get; set; }

            [JsonPropertyName("codec_type")]
            public string? CodecType { get; set; }

            public DispositionResult? Disposition { get; set; }

            /// <summary>"progressive", or the order of the fields of an interlaced video</summary>
            [JsonPropertyName("field_order")]
            public string? FieldOrder { get; set; }

            public int Height { get; set; }

            [JsonPropertyName("pix_fmt")]
            public string? PixFmt { get; set; }

            public int Width { get; set; }
        }

        // Properties.
        public IEnumerable<StreamResult> Streams { get; set; } = null!;
        public FormatResult Format { get; set; } = null!;
    }
}
