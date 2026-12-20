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

using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.UniversalFiles.Extensions;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.Sdk.Users.Index.Models;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Models;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Services;
using Etherna.VideoImporter.Utilities;
using Moq;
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

        /// <summary>
        /// The blurhash of the thumbnails that the tests create, whose image is never read
        /// </summary>
        public const string ThumbnailBlurhash = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";

        // Methods.
        public static HlsVideoEncoding BuildHlsVideoEncoding(
            IUFileProvider uFileProvider,
            string encodingDirectoryPath,
            IEnumerable<(int Height, int Width)> resolutions,
            TimeSpan? duration = null,
            int segmentsByVariant = 2,
            bool withAudioRendition = false,
            bool withOtherStreams = false)
        {
            Directory.CreateDirectory(encodingDirectoryPath);

            // Create the audio rendition, with its initialization section and its segments.
            List<HlsRendition> audioRenditions = [];
            if (withAudioRendition)
            {
                var audioDirectoryPath = Path.Combine(encodingDirectoryPath, "audio");
                Directory.CreateDirectory(audioDirectoryPath);

                List<FileBase> mediaFiles =
                [
                    CreateFile(uFileProvider, Path.Combine(audioDirectoryPath, "init_0.mp4"), "init of audio")
                ];
                for (var i = 0; i < segmentsByVariant; i++)
                    mediaFiles.Add(CreateFile(
                        uFileProvider,
                        Path.Combine(audioDirectoryPath, $"{i}.m4s"),
                        $"segment {i} of audio"));

                var playlistFile = CreateFile(
                    uFileProvider,
                    Path.Combine(audioDirectoryPath, "playlist.m3u8"),
                    $"#EXTM3U\n#EXT-X-MAP:URI=\"{mediaFiles[0].FileName}\"\n" +
                    string.Concat(mediaFiles.Skip(1).Select(s => $"#EXTINF:6.0,\n{s.FileName}\n")) + "#EXT-X-ENDLIST\n");

                audioRenditions.Add(new HlsRendition(
                    playlistFile,
                    mediaFiles.ToArray(),
                    HlsRenditionType.Audio,
                    "audio_0",
                    null));
            }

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

                variants.Add(new HlsVideoVariant(
                    playlistFile,
                    segments.ToArray(),
                    height,
                    width,
                    $"avc1.{height},mp4a.40.2",
                    audioRenditions.SingleOrDefault()));
            }

            // Create the streams that an encoding of the importer doesn't have.
            /* A rendition with the subtitles, the audio rendition listed as a variant stream with the audio alone too, and
             * an i-frame playlist, which lists the segments of the first variant by their parts. */
            List<HlsAudioVariant> audioVariants = [];
            List<HlsIFramePlaylist> iFramePlaylists = [];
            List<HlsRendition> renditions = [.. audioRenditions];
            if (withOtherStreams)
            {
                var subtitlesDirectoryPath = Path.Combine(encodingDirectoryPath, "subtitles");
                Directory.CreateDirectory(subtitlesDirectoryPath);
                var subtitlesSegment = CreateFile(
                    uFileProvider,
                    Path.Combine(subtitlesDirectoryPath, "0.vtt"),
                    "WEBVTT\n\n00:00.000 --> 00:02.000\nHello\n");
                renditions.Add(new HlsRendition(
                    CreateFile(
                        uFileProvider,
                        Path.Combine(subtitlesDirectoryPath, "playlist.m3u8"),
                        $"#EXTM3U\n#EXTINF:6.0,\n{subtitlesSegment.FileName}\n#EXT-X-ENDLIST\n"),
                    [subtitlesSegment],
                    HlsRenditionType.Subtitles,
                    "English",
                    "en"));

                audioVariants.AddRange(audioRenditions.Select(r =>
                    new HlsAudioVariant(r.PlaylistFile, r.MediaFiles.ToArray(), "mp4a.40.2")));

                iFramePlaylists.Add(new HlsIFramePlaylist(
                    CreateFile(
                        uFileProvider,
                        Path.Combine(encodingDirectoryPath, variants[0].QualityLabel, "iframes.m3u8"),
                        "#EXTM3U\n#EXT-X-I-FRAMES-ONLY\n" +
                        string.Concat(variants[0].MediaFiles.Select(s => $"#EXTINF:6.0,\n#EXT-X-BYTERANGE:4@0\n{s.FileName}\n")) +
                        "#EXT-X-ENDLIST\n"),
                    variants[0].MediaFiles.ToArray()));
            }

            // Create master playlist.
            var audioGroup = withAudioRendition ? ",AUDIO=\"group_audio\"" : "";
            var masterFile = CreateFile(
                uFileProvider,
                Path.Combine(encodingDirectoryPath, "master.m3u8"),
                "#EXTM3U\n" +
                (withAudioRendition ?
                    "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"group_audio\",NAME=\"audio_0\",DEFAULT=YES,URI=\"audio/playlist.m3u8\"\n" :
                    "") +
                (withOtherStreams ?
                    "#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"English\",LANGUAGE=\"en\",URI=\"subtitles/playlist.m3u8\"\n" :
                    "") +
                string.Concat(variants.Select(v =>
                    $"#EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION={v.Width}x{v.Height},CODECS=\"{v.Codecs}\"{audioGroup}\n{v.QualityLabel}/playlist.m3u8\n")) +
                string.Concat(audioVariants.Select(v =>
                    $"#EXT-X-STREAM-INF:BANDWIDTH=64000,CODECS=\"{v.Codecs}\"{audioGroup}\naudio/playlist.m3u8\n")) +
                (withOtherStreams ?
                    $"#EXT-X-I-FRAME-STREAM-INF:BANDWIDTH=86000,URI=\"{variants[0].QualityLabel}/iframes.m3u8\"\n" :
                    ""));

            return new HlsVideoEncoding(
                duration ?? TimeSpan.FromSeconds(12),
                encodingDirectoryPath,
                masterFile,
                variants.ToArray(),
                audioVariants.ToArray(),
                renditions.ToArray(),
                iFramePlaylists.ToArray());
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

        public static SwarmFileDownloader BuildSwarmFileDownloader(
            IUFileProvider? uFileProvider = null,
            IIoService? ioService = null) =>
            new(ioService ?? Mock.Of<IIoService>(), TimeProvider.System, uFileProvider ?? BuildUFileProvider());

        public static SwarmHlsService BuildSwarmHlsService(
            FakeSwarm? fakeSwarm = null,
            IFFmpegService? ffMpegService = null,
            IIoService? ioService = null,
            SwarmHlsServiceOptions? options = null)
        {
            var uFileProvider = fakeSwarm?.BuildUFileProvider() ?? BuildUFileProvider();
            return new SwarmHlsService(
                ffMpegService ?? Mock.Of<IFFmpegService>(),
                new HlsService(uFileProvider),
                ioService ?? Mock.Of<IIoService>(),
                options ?? new SwarmHlsServiceOptions(),
                fakeSwarm?.ClientMock.Object ?? Mock.Of<ISwarmClient>(),
                BuildSwarmFileDownloader(uFileProvider, ioService),
                uFileProvider);
        }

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

        /// <summary>
        /// Create a thumbnail file with its sizes, whose image is never read: its bytes are not an image, and its
        /// blurhash is a fixed one
        /// </summary>
        public static Task<ThumbnailFile> CreateThumbnailFileAsync(
            IUFileProvider uFileProvider,
            string filePath,
            int width = 64,
            int height = 36)
        {
            File.WriteAllText(filePath, $"thumbnail {width}x{height}");
            return ThumbnailFile.BuildNewAsync(
                uFileProvider.BuildNewUFile(new BasicUUri(filePath, UUriKind.LocalAbsolute)),
                ThumbnailBlurhash,
                height,
                ImageType.Jpeg,
                width);
        }
    }
}
