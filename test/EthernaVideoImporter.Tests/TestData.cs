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

using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.UniversalFiles.Extensions;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Utilities;
using Moq;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// Builders of the data the tests work on: local files, and the models built from them
    /// </summary>
    internal static class TestData
    {
        // Consts.
        public static readonly EthAddress OwnerAddress = new("0x8A7d8e5F3bC1a3E9f6B2C4d0E1f2a3B4c5D6e7F8");

        /// <summary>
        /// Converts json by reflection, which the tests disable by default as the native executable does: only for
        /// the json of the outside, that the tests and the fakes write in place of YouTube or of the user
        /// </summary>
        public static readonly JsonSerializerOptions ReflectionJsonSerializerOptions = new()
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };

        // Methods.
        public static HlsVideoEncoding BuildHlsVideoEncoding(
            IUFileProvider uFileProvider,
            string encodingDirectoryPath,
            IEnumerable<(int Height, int Width)> resolutions,
            TimeSpan? duration = null,
            int segmentsByVariant = 2)
        {
            Directory.CreateDirectory(encodingDirectoryPath);

            // Create stream playlists with their segments.
            List<HlsVideoVariant> variants = [];
            foreach (var (height, width) in resolutions)
            {
                var variantDirectoryPath = Path.Combine(encodingDirectoryPath, $"{height}p");
                Directory.CreateDirectory(variantDirectoryPath);

                List<FileBase> segments = [];
                for (var i = 0; i < segmentsByVariant; i++)
                    segments.Add(CreateFile(
                        uFileProvider,
                        Path.Combine(variantDirectoryPath, $"{i}.ts"),
                        $"segment {i} of {height}p"));

                var playlistFile = CreateFile(
                    uFileProvider,
                    Path.Combine(variantDirectoryPath, "playlist.m3u8"),
                    "#EXTM3U\n" + string.Concat(segments.Select(s => $"#EXTINF:6.0,\n{s.FileName}\n")) + "#EXT-X-ENDLIST\n");

                variants.Add(new HlsVideoVariant(playlistFile, segments.ToArray(), height, width));
            }

            // Create master playlist.
            var masterFile = CreateFile(
                uFileProvider,
                Path.Combine(encodingDirectoryPath, "master.m3u8"),
                "#EXTM3U\n" + string.Concat(variants.Select(v =>
                    $"#EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION={v.Width}x{v.Height}\n{v.QualityLabel}/playlist.m3u8\n")));

            return new HlsVideoEncoding(
                duration ?? TimeSpan.FromSeconds(12),
                encodingDirectoryPath,
                masterFile,
                variants.ToArray());
        }

        public static IndexedVideo BuildIndexedVideo(
            string id,
            VideoManifestPersonalData? personalData = null,
            string? title = null,
            string? description = null,
            SwarmReference? lastValidManifestReference = null,
            PostageBatchId? batchId = null) =>
            new(
                id,
                batchId,
                new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
                null,
                description,
                lastValidManifestReference,
                OwnerAddress,
                personalData,
                title,
                0,
                0);

        public static Mp4VideoEncoding BuildMp4VideoEncoding(
            IUFileProvider uFileProvider,
            string encodingDirectoryPath,
            IEnumerable<(int Height, int Width)> resolutions,
            TimeSpan? duration = null)
        {
            Directory.CreateDirectory(encodingDirectoryPath);

            return new Mp4VideoEncoding(
                duration ?? TimeSpan.FromSeconds(12),
                encodingDirectoryPath,
                resolutions.Select(r => new SingleFileVideoVariant(
                    CreateFile(
                        uFileProvider,
                        Path.Combine(encodingDirectoryPath, $"{r.Height}.mp4"),
                        $"video content of {r.Height}p"),
                    r.Height,
                    r.Width)).ToArray());
        }

        public static SwarmReference BuildReference(int seed) =>
            SwarmReference.FromString(seed.ToString("x64", CultureInfo.InvariantCulture));

        public static IUFileProvider BuildUFileProvider() =>
            new UFileProvider(Mock.Of<IHttpClientFactory>());

        public static FileBase CreateFile(
            IUFileProvider uFileProvider,
            string filePath,
            string content)
        {
            File.WriteAllText(filePath, content);
            return uFileProvider.BuildLocalFileAsync(filePath).GetAwaiter().GetResult();
        }

        public static string CreateImageFile(
            string filePath,
            int width,
            int height,
            SKEncodedImageFormat format = SKEncodedImageFormat.Png)
        {
            using var bitmap = new SKBitmap(width, height);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint())
            {
                //two colored halves, to have an image with some content
                canvas.Clear(SKColors.DarkSlateBlue);
                paint.Color = SKColors.Orange;
                canvas.DrawRect(0, 0, width / 2f, height, paint);
            }
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(format, 90);

            File.WriteAllBytes(filePath, data.ToArray());
            return filePath;
        }

        /// <summary>
        /// Create an image file and its thumbnail. The default image is small, because the blurhash of a thumbnail
        /// is computed on every pixel of it
        /// </summary>
        public static Task<ThumbnailFile> CreateThumbnailFileAsync(
            IUFileProvider uFileProvider,
            string filePath,
            int width = 64,
            int height = 36,
            SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg) =>
            ThumbnailFileBuilder.BuildNewAsync(
                uFileProvider.BuildNewUFile(new BasicUUri(
                    CreateImageFile(filePath, width, height, format),
                    UUriKind.LocalAbsolute)));
    }
}
