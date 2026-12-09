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

using Blurhash.SkiaSharp;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Models;
using SkiaSharp;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Utilities
{
    /// <summary>
    /// Builds the thumbnail files of the SDK, which decodes no image: the blurhash, the sizes and the type of
    /// the image are read here, with SkiaSharp
    /// </summary>
    internal static class ThumbnailFileBuilder
    {
        // Static methods.
        public static async Task<ThumbnailFile> BuildNewAsync(
            BasicUFile uFile,
            SwarmHash? swarmHash = null)
        {
            ArgumentNullException.ThrowIfNull(uFile);

            // Get image info.
            var (thumbByteArray, _) = await uFile.ReadToByteArrayAsync();

            using var thumbStream = new MemoryStream(thumbByteArray);
            using var thumbManagedStream = new SKManagedStream(thumbStream);
            using var codec = SKCodec.Create(thumbManagedStream);

            var imageType = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Jpeg => ImageType.Jpeg,
                SKEncodedImageFormat.Png => ImageType.Png,
                SKEncodedImageFormat.Webp => ImageType.Webp,
                _ => ImageType.Unknown
            };

            using var thumbBitmap = SKBitmap.Decode(thumbByteArray);
            return await ThumbnailFile.BuildNewAsync(
                uFile,
                Blurhasher.Encode(thumbBitmap, 4, 4),
                thumbBitmap.Height,
                imageType,
                thumbBitmap.Width,
                swarmHash);
        }
    }
}
