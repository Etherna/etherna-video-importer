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
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using Etherna.VideoImporter.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// Reads the HLS videos that are on Swarm. One that meets the requirements of a published video is published by
    /// reference: its streams stay where they are, and the new manifest lists them. Any other is copied, to be encoded
    /// </summary>
    internal sealed class SwarmHlsService(
        IFFmpegService ffMpegService,
        IHlsService hlsService,
        IIoService ioService,
        SwarmHlsServiceOptions options,
        ISwarmClient swarmClient,
        SwarmFileDownloader swarmFileDownloader,
        IUFileProvider uFileProvider)
    {
        // Consts.
        private const string Av1CodecName = "av1";
        private const string EndedPlaylistTag = "#EXT-X-ENDLIST";
        private const string H264CodecName = "h264";
        private const string PlaylistExtension = ".m3u8";
        private static readonly string[] PublishableAudioCodecNames = ["aac"];
        private static readonly string[] PublishablePixelFormats = ["yuv420p", "yuvj420p"];

        // Methods.
        /// <summary>
        /// Make an HLS video ready for its encoding: FFmpeg reads only from the disk, or from a url
        /// </summary>
        /// <param name="video">The video</param>
        /// <param name="sourceDirectory">The directory of the files that the encoding of the video needs</param>
        /// <param name="cancellationToken">The cancellation token</param>
        /// <returns>What FFmpeg reads of the video, and the encoding on Swarm when the video is published by reference:
        /// then FFmpeg reads only a sample of it, to take its thumbnail from</returns>
        public async Task<(VideoEncodingBase ReadableEncoding, HlsVideoEncoding? ReferencedEncoding)> DownloadAsync(
            SwarmHlsVideo video,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sourceDirectory);
            ArgumentNullException.ThrowIfNull(video);

            string readablePath;
            var unmetRequirement = await FindUnmetRequirementAsync(video, sourceDirectory, cancellationToken);
            if (unmetRequirement is null)
            {
                ioService.WriteLine("The video can be published as it is: its streams stay where they are on Swarm");
                if (!options.FundPinning)
                    ioService.WriteErrorLine(
                        "Warning: the streams can be lost once the postage batch of who uploaded them expires. Import the video with --pin to keep them on the gateway");

                readablePath = await CopySampleAsync(video, video.BestStream, sourceDirectory, cancellationToken);
            }
            else
            {
                ioService.WriteLine($"The video has to be encoded: {unmetRequirement}");

                // Copy the best stream, with the audio rendition it plays with.
                var audioRendition = (video.Encoding?.BestVariant as HlsVideoVariant)?.AudioRendition;
                var audioStream = audioRendition is null ? null : video.GetStream(audioRendition.PlaylistFile);
                if (video.Encoding?.Renditions.Any(r => r != audioRendition) == true)
                    ioService.WriteErrorLine(
                        "Warning: only the best stream of the video is encoded, with the audio it plays with. Its other renditions, as the audio of another language or the subtitles, are left out");
                await swarmFileDownloader.DownloadAsync(
                    [.. video.BestStream.MediaFiles.Values, .. audioStream?.MediaFiles.Values ?? []],
                    "Downloading HLS video",
                    sourceDirectory,
                    cancellationToken);

                readablePath = await WritePlaylistAsync("video", video.BestStream, sourceDirectory, cancellationToken);
                if (audioStream is not null)
                {
                    await WritePlaylistAsync("audio", audioStream, sourceDirectory, cancellationToken);
                    readablePath = await WriteFileAsync(
                        "input" + PlaylistExtension,
                        $"""
                        #EXTM3U
                        #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="audio",DEFAULT=YES,URI="audio{PlaylistExtension}"
                        #EXT-X-STREAM-INF:BANDWIDTH=1,AUDIO="audio"
                        video{PlaylistExtension}

                        """,
                        sourceDirectory,
                        cancellationToken);
                }
            }

            //the sizes from the stream: the playlist of a stream alone doesn't tell them
            var videoInfo = (await ffMpegService.GetVideoInfoAsync(readablePath, cancellationToken)).Streams.First();
            return (
                new UndefinedVideoEncoding(
                    video.Duration,
                    sourceDirectory.DirPath,
                    [
                        new SingleFileVideoVariant(
                            await uFileProvider.BuildLocalFileAsync(readablePath, cancellationToken),
                            videoInfo.Height,
                            videoInfo.Width)
                    ]),
                unmetRequirement is null ? video.Encoding : null);
        }

        /// <summary>
        /// Read an HLS video from its master playlist, or from the playlist of a stream
        /// </summary>
        /// <returns>The video, null when the file is not a playlist</returns>
        public async Task<SwarmHlsVideo?> TryReadAsync(SwarmUUri videoUri, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(videoUri);

            //a playlist is told by its content, whatever its name
            var chunkStore = new SwarmClientChunkStore(swarmClient);
            var videoAddress = SwarmAddress.FromString(videoUri.OriginalUri);
            var playlistFile = await uFileProvider.BuildSwarmFileAsync(videoAddress, chunkStore, cancellationToken);
            var masterPlaylist = await hlsService.TryParseHlsMasterPlaylistFromFileAsync(playlistFile, cancellationToken);
            var mediaPlaylist = await hlsService.TryParseHlsMediaPlaylistFromFileAsync(playlistFile, cancellationToken);
            if (masterPlaylist is null && mediaPlaylist is null)
                return null;

            ioService.WriteLine("Reading the HLS video from Swarm... (it may take a while)");

            HlsVideoEncoding? encoding = null;
            List<SwarmHlsStream> streams = [];
            if (masterPlaylist is not null)
            {
                //some requests for each segment: one that fails doesn't fail the video. The master playlist is all that
                //is known of the streams here: one that tells neither its resolution nor that it has the audio alone
                //is refused
                encoding = await ioService.RetryDownloadAsync(
                    () => hlsService.ParseVideoEncodingFromHlsMasterPlaylistFileAsync(
                        playlistFile,
                        videoAddress,
                        masterPlaylist,
                        new Dictionary<string, (int Width, int Height)?>(),
                        chunkStore,
                        cancellationToken),
                    cancellationToken);

                //each playlist once: more streams can list the same one
                foreach (var (streamPlaylistFile, mediaFiles) in encoding.Variants.Cast<HlsVideoVariant>()
                             .Select(v => (PlaylistFile: v.EntryFile, v.MediaFiles))
                             .Concat(encoding.AudioVariants
                                 .Concat<HlsStreamBase>(encoding.Renditions)
                                 .Concat(encoding.IFramePlaylists)
                                 .Select(s => (s.PlaylistFile, s.MediaFiles)))
                             .DistinctBy(s => s.PlaylistFile.UUri))
                    streams.Add(BuildStream(
                        streamPlaylistFile,
                        (await hlsService.TryParseHlsMediaPlaylistFromFileAsync(streamPlaylistFile, cancellationToken))!,
                        mediaFiles));
            }
            else
                streams.Add(BuildStream(
                    playlistFile,
                    mediaPlaylist!,
                    (await ioService.RetryDownloadAsync(
                        () => hlsService.ParseVideoVariantFromHlsStreamPlaylistFileAsync(
                            playlistFile,
                            videoAddress,
                            mediaPlaylist!,
                            0, //only its files are read here
                            0,
                            null,
                            null,
                            chunkStore,
                            cancellationToken),
                        cancellationToken)).MediaFiles));

            if (streams.Any(s => s.Playlist.IsEncrypted))
                throw new NotSupportedException("An encrypted HLS video can't be imported");

            return new SwarmHlsVideo(encoding, streams);
        }

        // Helpers.
        private static SwarmHlsStream BuildStream(
            FileBase playlistFile,
            HlsMediaPlaylist playlist,
            IEnumerable<FileBase> mediaFiles) =>
            new(
                playlistFile,
                playlist,
                playlist.FileUris.Zip(mediaFiles).ToDictionary(f => f.First, f => f.Second, StringComparer.Ordinal));

        /// <summary>
        /// Copy a segment in the middle of a stream, with a playlist that FFmpeg can read. The copy of a sample already
        /// there is taken as it is
        /// </summary>
        /// <returns>The path of the playlist</returns>
        private async Task<string> CopySampleAsync(
            SwarmHlsVideo video,
            SwarmHlsStream stream,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            var segment = stream.Playlist.Segments[stream.Playlist.Segments.Count / 2];
            var segmentFile = stream.MediaFiles[segment.Uri];
            var initializationFile = segment.InitializationSectionUri is null ?
                null :
                stream.MediaFiles[segment.InitializationSectionUri];
            await swarmFileDownloader.DownloadAsync(
                initializationFile is null ? [segmentFile] : [initializationFile, segmentFile],
                $"Downloading a sample of {stream.PlaylistFile.FileName}",
                sourceDirectory,
                cancellationToken);

            return await WriteFileAsync(
                $"sample_{video.Streams.ToList().IndexOf(stream)}{PlaylistExtension}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"""
                     #EXTM3U
                     #EXT-X-VERSION:7
                     #EXT-X-TARGETDURATION:{Math.Ceiling(segment.Duration.TotalSeconds)}
                     {(initializationFile is null ? "" : $"#EXT-X-MAP:URI=\"{GetCopyName(initializationFile, sourceDirectory)}\"")}
                     #EXTINF:{segment.Duration.TotalSeconds},
                     {GetCopyName(segmentFile, sourceDirectory)}
                     {EndedPlaylistTag}

                     """),
                sourceDirectory,
                cancellationToken);
        }

        /// <summary>
        /// Find what an HLS video misses to be published by reference. The players of the Dapp have to play it as the ones
        /// that the importer encodes, whatever the device: its codecs are the ones the importer publishes, with a light
        /// stream that every player decodes
        /// </summary>
        /// <returns>The first requirement that the video doesn't meet, null when it meets them all</returns>
        private async Task<string?> FindUnmetRequirementAsync(
            SwarmHlsVideo video,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            // Verify the playlists.
            if (video.Encoding is not { EncodingDirectoryPath: { } encodingDirectoryUri } encoding)
                return "it is a stream alone, without a master playlist";
            if (video.Streams.Any(s => !s.Playlist.IsEnded))
                return "it has a playlist without an end, as the one of a live";
            //but for an i-frame playlist, which lists the segments of its variant by their parts by its nature: no
            //sample is taken from it, and a player that doesn't read it misses nothing
            if (video.Streams.Any(s =>
                    s.Playlist.HasByteRanges &&
                    !encoding.IFramePlaylists.Any(p => p.PlaylistFile.UUri.Equals(s.PlaylistFile.UUri))))
                return "its segments are parts of a file";
            if (encoding.Renditions.Any(r => r.Type == HlsRenditionType.Video))
                return "it has a video rendition beside its streams";
            if (video.Streams
                .SelectMany(s => s.MediaFiles.Values.Prepend(s.PlaylistFile))
                .Select(f => f.UUri.OriginalUri)
                .Any(uri => !uri.StartsWith(encodingDirectoryUri, StringComparison.Ordinal) ||
                            uri.Split(SwarmAddress.Separator).Contains("..")))
                return "its files are not in the directory of its master playlist";

            // Verify the streams, each on a sample.
            var hasLightH264Stream = false;
            var areAllStreamsH264 = true;
            foreach (var variant in encoding.Variants)
            {
                var streams = await GetSampleStreamsAsync(video, variant.EntryFile, sourceDirectory, cancellationToken);
                var videoStream = streams.FirstOrDefault(s => s.CodecType == "video");
                if (videoStream?.CodecName is not (Av1CodecName or H264CodecName))
                    return $"its {variant.QualityLabel} stream is encoded in {videoStream?.CodecName ?? "no video codec"}";
                if (!PublishablePixelFormats.Contains(videoStream.PixFmt))
                    return $"its {variant.QualityLabel} stream has pixels in {videoStream.PixFmt}";
                if (videoStream.FieldOrder is not (null or "progressive" or "unknown"))
                    return $"its {variant.QualityLabel} stream is interlaced";
                if (FindUnpublishableAudio(streams) is { } variantAudioCodecName)
                    return $"its {variant.QualityLabel} stream has its audio in {variantAudioCodecName}";

                //the short side, the one that tells the resolution of a vertical video too
                areAllStreamsH264 &= videoStream.CodecName == H264CodecName;
                hasLightH264Stream |= videoStream.CodecName == H264CodecName &&
                                      Math.Min(variant.Height, variant.Width) <= FFmpegService.HlsFallbackMaxHeight;
            }
            //the audio that plays alone: the audio renditions, and the streams with the audio alone
            foreach (var audioPlaylistFile in encoding.Renditions.Where(r => r.Type == HlsRenditionType.Audio)
                         .Concat<HlsStreamBase>(encoding.AudioVariants)
                         .Select(s => s.PlaylistFile)
                         .DistinctBy(f => f.UUri))
                if (FindUnpublishableAudio(await GetSampleStreamsAsync(
                        video,
                        audioPlaylistFile,
                        sourceDirectory,
                        cancellationToken)) is { } audioCodecName)
                    return $"its audio is in {audioCodecName}";

            if (!hasLightH264Stream)
                return $"it has no H.264 stream up to {FFmpegService.HlsFallbackMaxHeight}p, that every player can play";
            //a player leaves out the streams it can't decode by the codecs that the master playlist declares
            if (!areAllStreamsH264 && encoding.Variants.Cast<HlsVideoVariant>().Any(v => v.Codecs is null))
                return "its master playlist doesn't declare the codecs of its streams";

            return null;
        }

        private static string? FindUnpublishableAudio(IEnumerable<FFProbeResultDto.StreamResult> streams) =>
            streams.FirstOrDefault(s =>
                s.CodecType == "audio" && !PublishableAudioCodecNames.Contains(s.CodecName))?.CodecName;

        private string GetCopyName(FileBase file, SourceDirectory sourceDirectory) =>
            Path.GetFileName(swarmFileDownloader.GetReadableUri(file.UUri, sourceDirectory).OriginalUri);

        /// <summary>
        /// Read how the media of a stream are encoded, from a sample of it
        /// </summary>
        private async Task<IEnumerable<FFProbeResultDto.StreamResult>> GetSampleStreamsAsync(
            SwarmHlsVideo video,
            FileBase playlistFile,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken) =>
            (await ffMpegService.GetStreamsInfoAsync(
                await CopySampleAsync(video, video.GetStream(playlistFile), sourceDirectory, cancellationToken),
                cancellationToken)).Streams;

        private static async Task<string> WriteFileAsync(
            string fileName,
            string content,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken)
        {
            //the encoding of a run before is taken as it is only when its input was not written since
            var filePath = Path.Combine(sourceDirectory.DirPath, fileName);
            if (!File.Exists(filePath) || await File.ReadAllTextAsync(filePath, cancellationToken) != content)
                await File.WriteAllTextAsync(filePath, content, cancellationToken);
            return filePath;
        }

        /// <summary>
        /// Write the playlist of a stream for the copies of its files. FFmpeg goes on reading a playlist without an end
        /// </summary>
        private Task<string> WritePlaylistAsync(
            string name,
            SwarmHlsStream stream,
            SourceDirectory sourceDirectory,
            CancellationToken cancellationToken) =>
            WriteFileAsync(
                name + PlaylistExtension,
                stream.Playlist.ToText(uri => GetCopyName(stream.MediaFiles[uri], sourceDirectory)) +
                (stream.Playlist.IsEnded ? "" : $"\n{EndedPlaylistTag}\n"),
                sourceDirectory,
                cancellationToken);
    }
}
