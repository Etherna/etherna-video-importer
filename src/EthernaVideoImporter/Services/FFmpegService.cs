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

using Blurhash;
using Etherna.CliHelper.Services;
using Etherna.Sdk.Tools.UniversalFiles;
using Etherna.Sdk.Tools.UniversalFiles.Extensions;
using Etherna.Sdk.Tools.Video.Models;
using Etherna.Sdk.Tools.Video.Services;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Extensions;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using System.Threading;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using YoutubeExplode.Videos.ClosedCaptions;

namespace Etherna.VideoImporter.Services
{
    internal sealed partial class FFmpegService : IFFmpegService
    {
        // Consts.
        /// <summary>
        /// The bitrate of an AV1 variant, as a fraction of the H.264 one of the same resolution: AV1 reaches the same
        /// quality with less
        /// </summary>
        public const double Av1BitrateFactor = 0.6;

        /// <summary>
        /// The highest frame rate that SVT-AV1 takes
        /// </summary>
        private const int Av1MaxFrameRate = 240;

        /// <summary>
        /// The preset of SVT-AV1, from 0 (the slowest, the most efficient) to 13
        /// </summary>
        public const int Av1Preset = 6;

        /// <summary>
        /// The long side, in pixels, of the copy of an image that its blurhash is computed on
        /// </summary>
        private const int BlurhashImageSide = 32;

        /// <summary>
        /// The frame rate of the still video that the cover picture of an audio file is encoded to
        /// </summary>
        private const int CoverPictureFrameRate = 1;
        [GeneratedRegex(@"\s*Duration: (?<h>\d+):(?<m>\d{2}):(?<s>\d{2})\.(?<c>\d{2})")]
        private static partial Regex DurationRegex();

        /// <summary>
        /// The file of a video encoding written in its output directory when it completes
        /// </summary>
        public const string EncodingCompletionFileName = "encoding-completion.json";

        /// <summary>
        /// The name of the audio rendition of an HLS encoding, the directory of its playlist: the Dapp recognizes
        /// a source as audio only by its path, audio/playlist.m3u8
        /// </summary>
        public const string HlsAudioRenditionName = "audio";
        private readonly Dictionary<int, int> HlsBitrateByArea;

        /// <summary>
        /// The highest height of the H.264 fallback stream of an HLS encoding: the fallback has the highest of the
        /// output heights up to it, else the lowest one
        /// </summary>
        public const int HlsFallbackMaxHeight = 480;

        /// <summary>
        /// The prefix of the name of the H.264 fallback stream of an HLS encoding, before its height: the Dapp reads
        /// the height of a stream at the end of the name of its directory
        /// </summary>
        public const string HlsFallbackStreamNamePrefix = "avc1-";

        /// <summary>
        /// The interval of the key frames of every HLS stream, in seconds: it divides the duration of a segment, so
        /// that every segment starts with one. Not the 2 seconds that the HLS authoring specification of Apple
        /// recommends: at the bitrates of the ladder a shorter interval loses quality at the same bitrate, measured
        /// with VMAF on four sources from 1 to 3 points on the highest variants, up to 15 on the lowest ones
        /// </summary>
        public const int HlsKeyframeIntervalSeconds = 6;
        private const string HlsMasterPlaylistName = "master.m3u8";
        private static readonly byte[] HlsPlaylistHeader = "#EXTM3U"u8.ToArray();

        /// <summary>
        /// The target duration of an HLS segment, in seconds
        /// </summary>
        public const int HlsSegmentDurationSeconds = 6;
        private const string HlsStreamPlaylistName = "playlist.m3u8";
        [GeneratedRegex(@"^libavformat\s+(?<major>\d+)\.", RegexOptions.Multiline)]
        private static partial Regex LibavformatVersionRegex();
        public const int MaxReportedOutputLines = 1000;

        /// <summary>
        /// The major version of the libavformat of FFmpeg 9, the minimum required: the first one whose HLS muxer
        /// writes the CODECS attribute of an AV1 variant
        /// </summary>
        public const int MinLibavformatMajorVersion = 63;

        /// <summary>
        /// What the service knows of the streams of an encoding beside its master playlist: nothing, since FFmpeg
        /// declares the resolution of every video stream it writes
        /// </summary>
        private static readonly Dictionary<string, (int Width, int Height)?> NoStreamResolutions = [];

        /// <summary>
        /// The quantizer of the jpeg of a thumbnail, from 2 (the best) to 31: 6 gives about the size of a jpeg of
        /// quality 75
        /// </summary>
        private const int ThumbnailJpegQuantizer = 6;
        [GeneratedRegex(@"^\S+ version (?<version>\S+)")]
        private static partial Regex VersionRegex();

        // Fields.
        private readonly IReadOnlyChunkStore chunkStore;
        private readonly FFmpegServiceOptions options;
        private string? ffMpegBinaryPath;
        private string? ffProbeBinaryPath;
        private readonly IHlsService hlsService;
        private readonly IIoService ioService;
        private readonly IUFileProvider uFileProvider;

        // Constructor.
        public FFmpegService(
            ISwarmClient beeClient,
            IHlsService hlsService,
            IIoService ioService,
            FFmpegServiceOptions options,
            IUFileProvider uFileProvider)
        {
            this.chunkStore = new SwarmClientChunkStore(beeClient);
            this.hlsService = hlsService;
            this.ioService = ioService;
            this.options = options;
            this.uFileProvider = uFileProvider;
            
            // Init tables.
            //source: https://developer.apple.com/documentation/http-live-streaming/hls-authoring-specification-for-apple-devices#Video
            var hlsBitrateByHeight = new Dictionary<int, int>
            {
                [0] = 145,
                [234] = 145,
                [360] = 365,
                [432] = 915, //avg of suggested
                [540] = 2000,
                [720] = 3000, //lower of suggested
                [1080] = 6000 //lower of suggested
            };
            HlsBitrateByArea = hlsBitrateByHeight.ToDictionary(
                pair => pair.Key * pair.Key * 16 / 9, //apple example is with 16:9,
                pair => pair.Value);
        }

        // Methods.
        public async Task<VideoEncodingBase> DecodeVideoEncodingFromUUriAsync(
            BasicUUri mainFileUri,
            CancellationToken cancellationToken,
            SwarmAddress? swarmAddress = null)
        {
            ArgumentNullException.ThrowIfNull(mainFileUri);

            var mainFileAbsoluteUri = mainFileUri.ToAbsoluteUri();
            var mainFile = await uFileProvider.BuildFileAsync(
                mainFileAbsoluteUri,
                swarmAddress,
                chunkStore,
                cancellationToken);
            var ffProbeResult = await GetVideoInfoAsync(mainFileAbsoluteUri.OriginalUri, cancellationToken);
            var duration = TimeSpan.FromTicks((long)(ffProbeResult.Format.Duration * TimeSpan.TicksPerSecond));
            
            // Get main file directory.
            var masterFileDirectory = mainFileUri.TryGetParentDirectoryAsAbsoluteUri();
            if (masterFileDirectory is null)
                throw new InvalidOperationException($"Can't get parent directory of {mainFileUri.OriginalUri}");
            
            switch (Path.GetExtension(mainFile.FileName).ToLowerInvariant())
            {
                //hls, from its master playlist. The playlist of a stream alone is as any other file that FFmpeg reads
                case ".m3u8" when await hlsService.TryParseHlsMasterPlaylistFromFileAsync(
                    mainFile,
                    cancellationToken) is { } masterPlaylist:
                    return await hlsService.ParseVideoEncodingFromHlsMasterPlaylistFileAsync(
                        mainFile,
                        swarmAddress,
                        masterPlaylist,
                        NoStreamResolutions,
                        chunkStore,
                        cancellationToken);
                
                //mp4
                case ".mp4":
                    return new Mp4VideoEncoding(
                        duration,
                        masterFileDirectory.OriginalUri,
                        [
                            new SingleFileVideoVariant(
                                mainFile,
                                ffProbeResult.Streams.First(s => s.Height != 0).Height,
                                ffProbeResult.Streams.First(s => s.Height != 0).Width)
                        ]
                    );
                
                //mpeg dash
                case ".mpd": throw new NotImplementedException();

                //all other encodings from a single file
                default:
                    return new UndefinedVideoEncoding(
                        duration,
                        masterFileDirectory.OriginalUri,
                        [
                            new SingleFileVideoVariant(
                                mainFile,
                                ffProbeResult.Streams.First(s => s.Height != 0).Height,
                                ffProbeResult.Streams.First(s => s.Height != 0).Width)
                        ]
                    );
            }
        }

        public async Task<SubtitleFile[]> EncodeSubtitlesFromSourceVariantAsync(
            VideoVariantBase inputVariant,
            ClosedCaptionTrackInfo[] subtitleTracks,
            EncodedSubtitlesDirectory outputDirectory,
            CancellationToken cancellationToken)
        {
            var outputDirectoryPath = outputDirectory.CreateDirectory().FullName;
            
            // Extract and encode sub tracks.
            List<SubtitleFile> encodedSubFiles = new List<SubtitleFile>();
            for (int i = 0; i < subtitleTracks.Length; i++)
            {
                var outputFilePath = Path.Combine(outputDirectoryPath, $"{i}.vtt");
                
                var args = new []
                {
                    "-i", inputVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri,
                    "-map", $"0:s:{i}",
                    outputFilePath
                };
                
                // Run command, waiting until its end.
                var result = await RunCommandAsync(
                    await GetFFmpegBinaryPathAsync(),
                    args,
                    process => process.ReadAllTextAsync(cancellationToken),
                    cancellationToken);

                // Inspect and print result.
                if (result.ExitStatus.ExitCode != 0)
                    throw new InvalidOperationException(
                        $"Command failed with exit code {result.ExitStatus.ExitCode}: {result.Output.StandardError}");
                
                encodedSubFiles.Add(await SubtitleFile.BuildNewAsync(
                    uFileProvider.BuildNewUFile(
                        new BasicUUri(outputFilePath, UUriKind.Local)),
                        subtitleTracks[i].Language.Name,
                        subtitleTracks[i].Language.Code,
                        cancellationToken: cancellationToken));
            }

            return encodedSubFiles.ToArray();
        }

        [SuppressMessage("Performance", "CA1814:Prefer jagged arrays over multidimensional",
            Justification = "Blurhash.Core encodes a multidimensional array of pixels")]
        public async Task<ThumbnailFile[]> EncodeThumbnailsAsync(
            BasicUUri inputImageUri,
            int[] outputWidths,
            EncodedThumbnailDirectory outputDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(inputImageUri);
            ArgumentNullException.ThrowIfNull(outputWidths);

            var outputDirectoryPath = outputDirectory.CreateDirectory().FullName;

            var inputImageAbsoluteUri = inputImageUri.ToAbsoluteUri().OriginalUri;
            var inputImage = (await GetVideoInfoAsync(inputImageAbsoluteUri, cancellationToken)).Streams.First();
            var aspectRatio = (float)inputImage.Width / inputImage.Height;

            // Compute the blurhash, once for all the thumbnails.
            //on a copy of the image with its long side of a few pixels, which give its 4x4 components as the whole image
            var (pixelsWidth, pixelsHeight) = inputImage.Width >= inputImage.Height ?
                (BlurhashImageSide, Math.Max(1, (int)Math.Round(BlurhashImageSide / aspectRatio))) :
                (Math.Max(1, (int)Math.Round(BlurhashImageSide * aspectRatio)), BlurhashImageSide);
            var pixelsResult = await RunCommandAsync(
                await GetFFmpegBinaryPathAsync(),
                [
                    "-i", inputImageAbsoluteUri,
                    "-vf", $"scale={pixelsWidth}:{pixelsHeight}:flags=area",
                    "-frames:v", "1",
                    "-f", "rawvideo",
                    "-pix_fmt", "rgb24",
                    "-"
                ],
                async process =>
                {
                    //the errors are text, in the encoding their reader has
                    var (pixelsBytes, errorBytes) = await process.ReadAllBytesAsync(cancellationToken);
                    return (pixelsBytes, errors: process.StandardError.CurrentEncoding.GetString(errorBytes));
                },
                cancellationToken);
            if (pixelsResult.ExitStatus.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Command failed with exit code {pixelsResult.ExitStatus.ExitCode}: {pixelsResult.Output.errors}");

            var rgbBytes = pixelsResult.Output.pixelsBytes;
            if (rgbBytes.Length != pixelsWidth * pixelsHeight * 3)
                throw new InvalidDataException(
                    $"FFmpeg gave {rgbBytes.Length} bytes for the pixels of an image of {pixelsWidth}x{pixelsHeight}");

            var pixels = new Pixel[pixelsWidth, pixelsHeight];
            for (var y = 0; y < pixelsHeight; y++)
                for (var x = 0; x < pixelsWidth; x++)
                {
                    var i = (y * pixelsWidth + x) * 3;
                    pixels[x, y] = new Pixel(
                        MathUtils.SRgbToLinear(rgbBytes[i]),
                        MathUtils.SRgbToLinear(rgbBytes[i + 1]),
                        MathUtils.SRgbToLinear(rgbBytes[i + 2]));
                }
            var blurhash = Core.Encode(pixels, 4, 4);

            // Encode a jpeg for each width.
            List<ThumbnailFile> thumbnailFiles = [];
            foreach (var width in outputWidths)
            {
                var height = (int)(width / aspectRatio);
                var outputFilePath = Path.Combine(outputDirectoryPath, $"{height}.jpg");

                //a thumbnail that exists is refused here: FFmpeg refuses it too, but up to its version 8 it exits with
                //success
                if (File.Exists(outputFilePath))
                    throw new IOException($"The thumbnail {outputFilePath} already exists");

                var result = await RunCommandAsync(
                    await GetFFmpegBinaryPathAsync(),
                    [
                        "-i", inputImageAbsoluteUri,
                        "-vf", $"scale={width}:{height}",
                        "-frames:v", "1",
                        "-q:v", ThumbnailJpegQuantizer.ToString(CultureInfo.InvariantCulture),
                        outputFilePath
                    ],
                    process => process.ReadAllTextAsync(cancellationToken),
                    cancellationToken);
                if (result.ExitStatus.ExitCode != 0)
                    throw new InvalidOperationException(
                        $"Command failed with exit code {result.ExitStatus.ExitCode}: {result.Output.StandardError}");

                thumbnailFiles.Add(await ThumbnailFile.BuildNewAsync(
                    uFileProvider.BuildNewUFile(new BasicUUri(outputFilePath, UUriKind.Local)),
                    blurhash,
                    height,
                    ImageType.Jpeg,
                    width,
                    cancellationToken: cancellationToken));
            }

            return thumbnailFiles.ToArray();
        }

        public async Task<VideoEncodingBase> EncodeVideoAsync(
            VideoVariantBase inputVideoVariant,
            int[] outputHeights,
            VideoType outputType,
            EncodedVideoDirectory outputDirectory,
            CancellationToken cancellationToken)
        {
            var outputDirectoryPath = outputDirectory.CreateDirectory().FullName;

            // Encode at its own height a source lower than every output one.
            //made even: H.264 takes no odd height with the chroma subsampling of most sources
            if (outputHeights.All(height => height > inputVideoVariant.Height))
                outputHeights = [inputVideoVariant.Height - inputVideoVariant.Height % 2];

            // Find the inputs of FFmpeg.
            //the audio of an HLS variant can be in a rendition, a playlist of its own: another input. FFmpeg starts
            //each of its inputs at zero: with -isync the audio keeps the time it starts at after the variant, where
            //a player plays it
            var inputUri = inputVideoVariant.EntryFile.UUri.ToAbsoluteUri();
            var audioInputUri = (inputVideoVariant as HlsVideoVariant)?.AudioRendition?.PlaylistFile.UUri.ToAbsoluteUri();
            List<string> inputArgs = [.. GetPlaylistInputOptions(inputUri.OriginalUri), "-i", inputUri.OriginalUri];
            if (audioInputUri is not null)
                inputArgs.AddRange(
                [
                    "-isync", "0",
                    .. GetPlaylistInputOptions(audioInputUri.OriginalUri),
                    "-i", audioInputUri.OriginalUri
                ]);

            // Compose FFmpeg command args.
            List<string> args;
            string? masterPlaylistPath = null;
            (string filePath, int height, int width)[] outputVariantRefs;
            switch (outputType)
            {
                case VideoType.Dash: throw new NotImplementedException();
                case VideoType.Hls:
                {
                    // Find the streams of the variant: whether it has an audio stream to encode, when its audio is
                    // not in a rendition, and the frame rate of its video, which the length of a GOP is counted in.
                    //a probe that fails is not an input without audio
                    var probeResult = await RunCommandAsync(
                        await GetFFprobeBinaryPathAsync(),
                        [
                            "-v", "error",
                            .. GetPlaylistInputOptions(inputUri.OriginalUri),
                            "-show_entries", "stream=codec_type,avg_frame_rate:stream_disposition=attached_pic:format=duration",
                            "-of", "json",
                            inputUri.OriginalUri
                        ],
                        process => process.ReadAllTextAsync(cancellationToken),
                        cancellationToken);
                    if (probeResult.ExitStatus.ExitCode != 0)
                        throw new InvalidOperationException(
                            $"ffprobe command failed with exit code {probeResult.ExitStatus.ExitCode}: {probeResult.Output.StandardError}");

                    var probe = JsonSerializer.Deserialize(
                        probeResult.Output.StandardOutput.Trim(),
                        FFProbeJsonSerializerContext.Default.FFProbeResultDto);
                    var inputStreams = probe?.Streams ??
                                       throw new InvalidDataException("FFProbe result have an invalid json");
                    var inputVideoStream = inputStreams.FirstOrDefault(s => s.CodecType == "video") ??
                                           throw new InvalidOperationException("The input has no video stream");

                    //the cover picture of an audio file is a video stream of one frame, with no frame rate: it is
                    //encoded as a still video, as long as the audio. The average frame rate of any other video, since
                    //the base one of a source with a variable frame rate can be far higher than the rate of its frames
                    decimal? coverPictureDuration = inputVideoStream.Disposition?.AttachedPic == 1 ?
                        probe.Format?.Duration ?? throw new InvalidDataException("FFProbe result has no duration") :
                        null;
                    var inputFrameRate = coverPictureDuration is null ?
                        TryParseFrameRate(inputVideoStream.AvgFrameRate) ??
                            throw new InvalidOperationException("Can't read the frame rate of the input") :
                        CoverPictureFrameRate;

                    args = BuildHlsFFmpegCommandArgs(
                        inputArgs,
                        inputVideoVariant.Height,
                        inputVideoVariant.Width,
                        //the audio of the rendition, else the one that the variant carries
                        audioInputUri is not null ? "1:a:0" :
                        inputStreams.Any(s => s.CodecType == "audio") ? "0:a:0" :
                        null,
                        inputFrameRate,
                        coverPictureDuration,
                        outputHeights,
                        outputDirectoryPath,
                        out masterPlaylistPath,
                        out outputVariantRefs);
                    break;
                }
                case VideoType.Mp4:
                    args = BuildMp4FFmpegCommandArgs(
                        inputArgs,
                        inputVideoVariant,
                        outputHeights,
                        outputDirectoryPath,
                        out outputVariantRefs);
                    break;
                default:
                    throw new InvalidOperationException($"Can't encode to {outputType}");
            }

            // Reuse the encoding of the same command that a run before completed in the output directory, with its
            // inputs unchanged.
            //only a local input is known unchanged, by its size and the time it was last written
            UUri[] inputUris = audioInputUri is null ? [inputUri] : [inputUri, audioInputUri];
            var inputStates = inputUris.All(uri => uri.UriKind == UUriKind.LocalAbsolute) ?
                inputUris.Select(uri => uri.ToFileState()).ToArray() :
                null;
            var completionFilePath = Path.Combine(outputDirectoryPath, EncodingCompletionFileName);
            EncodingCompletionDto? completion = null;
            if (inputStates is not null && File.Exists(completionFilePath))
            {
                //a completion that can't be read is not one
                try
                {
                    completion = JsonSerializer.Deserialize(
                        await File.ReadAllTextAsync(completionFilePath, cancellationToken),
                        EncodingCompletionJsonSerializerContext.Default.EncodingCompletionDto);
                }
                catch (JsonException) { }
            }

            var outputHeightsText = outputVariantRefs.Select(o => o.height.ToString(CultureInfo.InvariantCulture))
                .Aggregate((a, h) => $"{a}, {h}");
            TimeSpan duration;
            if (completion is not null &&
                completion.Args.SequenceEqual(args) &&
                completion.InputStates.SequenceEqual(inputStates!))
            {
                ioService.WriteLine($"Variants [{outputHeightsText}] already encoded by a run before");
                duration = completion.Duration;
            }
            else
            {
                //the files of an encoding not completed, or of another one, are not kept: FFmpeg doesn't overwrite them
                outputDirectory.CreateEmptyDirectory();

                ioService.WriteLine($"Encoding variants [{outputHeightsText}]...");

                // Run FFmpeg command, printing its progress, keeping the last of its other lines, and finding the
                // duration in them.
                //the output is read only here, up to its end: the command is waited for after it
                var (exitStatus, output) = await RunCommandAsync(
                    await GetFFmpegBinaryPathAsync(),
                    args,
                    async process =>
                    {
                        TimeSpan? duration = null;
                        Queue<string> lastLines = new();
                        var omittedLinesCount = 0L;

                        await foreach (var line in process.ReadAllLinesAsync(cancellationToken))
                        {
                            var trimmedLine = line.Content.TrimStart();
                            if (trimmedLine.StartsWith("frame=", StringComparison.InvariantCulture))
                            {
                                ioService.WriteProgress(trimmedLine);
                                continue;
                            }

                            //an output that grows with the video, as a warning at each frame, doesn't fill the memory
                            lastLines.Enqueue(line.Content);
                            if (lastLines.Count > MaxReportedOutputLines)
                            {
                                lastLines.Dequeue();
                                omittedLinesCount++;
                            }

                            if (duration is null)
                            {
                                var durationMatch = DurationRegex().Match(trimmedLine);
                                if (durationMatch.Success)
                                {
                                    //FFmpeg writes the hours without a limit, a TimeSpan reads them up to 23
                                    duration = TimeSpan.FromHours(
                                        int.Parse(durationMatch.Groups["h"].Value, CultureInfo.InvariantCulture),
                                        long.Parse(durationMatch.Groups["m"].Value, CultureInfo.InvariantCulture),
                                        long.Parse(durationMatch.Groups["s"].Value, CultureInfo.InvariantCulture),
                                        long.Parse(durationMatch.Groups["c"].Value, CultureInfo.InvariantCulture) * 10);
                                }
                            }
                        }

                        return (duration, lastLines, omittedLinesCount);
                    },
                    cancellationToken);

                // Validate result.
                if (exitStatus.ExitCode != 0)
                    throw new InvalidOperationException(
                        $"Command failed with exit code {exitStatus.ExitCode}: {string.Join(
                            Environment.NewLine,
                            output.omittedLinesCount == 0 ?
                                output.lastLines :
                                output.lastLines.Prepend($"[first lines omitted: {output.omittedLinesCount}]"))}");

                duration = output.duration ??
                    throw new InvalidOperationException($"Didn't identify duration from ffmpeg outputs");

                // Complete the encoding, for the next run.
                //written last: an output without its completion was not completed. Written whole, also when the run is
                //canceled: a completion cut short would make the next run encode the video again
                if (inputStates is not null)
                    await File.WriteAllTextAsync(
                        completionFilePath,
                        JsonSerializer.Serialize(
                            new EncodingCompletionDto
                            {
                                Args = args.ToArray(),
                                Duration = duration,
                                InputStates = inputStates
                            },
                            EncodingCompletionJsonSerializerContext.Default.EncodingCompletionDto),
                        CancellationToken.None);
            }

            switch (outputType)
            {
                case VideoType.Dash:
                    throw new NotImplementedException();
                case VideoType.Hls:
                {
                    //from the master playlist, which lists the streams with the audio rendition they share
                    var masterFile = await uFileProvider.BuildLocalFileAsync(
                        masterPlaylistPath ?? throw new InvalidOperationException("Master playlist path can't be null here"),
                        cancellationToken);
                    var masterPlaylist = await hlsService.TryParseHlsMasterPlaylistFromFileAsync(masterFile, cancellationToken) ??
                                         throw new InvalidDataException($"{masterPlaylistPath} is not a master playlist");
                    return await hlsService.ParseVideoEncodingFromHlsMasterPlaylistFileAsync(
                        masterFile,
                        null,
                        masterPlaylist,
                        NoStreamResolutions,
                        chunkStore,
                        cancellationToken);
                }
                case VideoType.Mp4:
                {
                    List<SingleFileVideoVariant> variants = [];
                    foreach (var varRef in outputVariantRefs)
                    {
                        var variantFile = await uFileProvider.BuildLocalFileAsync(varRef.filePath, cancellationToken);
                        variants.Add(new SingleFileVideoVariant(variantFile, varRef.height, varRef.width));
                    }
                    return new Mp4VideoEncoding(
                        duration,
                        outputDirectoryPath,
                        variants.ToArray());
                }
                default:
                    throw new InvalidOperationException($"Can't encode to {outputType}");
            }
        }
        
        public async Task<string> ExtractThumbnailAsync(
            VideoVariantBase inputVideoVariant,
            SourceDirectory outputDirectory,
            CancellationToken cancellationToken)
        {
            ioService.WriteLine($"Extract random thumbnail");

            // Run FFmpeg command.
            var outputThumbnailFilePath = Path.Combine(
                outputDirectory.CreateDirectory().FullName,
                $"input_{inputVideoVariant.Width}x{inputVideoVariant.Height}.jpg");
            //the frame a run before extracted is overwritten
            var inputUri = inputVideoVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri;
            string[] args = [
                .. GetPlaylistInputOptions(inputUri),
                "-i", inputUri,
                "-vf", "select='eq(pict_type\\,I)',random",
                "-vframes", "1",
                "-y",
                outputThumbnailFilePath
            ];
            var result = await RunCommandAsync(
                await GetFFmpegBinaryPathAsync(),
                args,
                process => process.ReadAllTextAsync(cancellationToken),
                cancellationToken);

            // Inspect and print result.
            if (result.ExitStatus.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Command failed with exit code {result.ExitStatus.ExitCode}: {result.Output.StandardError}");

            return outputThumbnailFilePath;
        }

        public string GetAv1BitrateArg(int height, int width) =>
            (int)Math.Round(GetH264Bitrate(height, width) * Av1BitrateFactor) + "k";

        public async Task<string> GetFFmpegBinaryPathAsync() =>
            ffMpegBinaryPath ??= await VerifyBinaryVersionAsync(
                await TryFindBinaryPathAsync(
                     options.CustomFFmpegFolderPath,
                     CommonConsts.DefaultFFmpegFolder,
                     CommonConsts.FFmpegBinaryName,
                     "-version") ??
                throw new InvalidOperationException($"{CommonConsts.FFmpegBinaryName} not found"));

        public async Task<string> GetFFprobeBinaryPathAsync() =>
            ffProbeBinaryPath ??= await VerifyBinaryVersionAsync(
                await TryFindBinaryPathAsync(
                    options.CustomFFmpegFolderPath,
                    CommonConsts.DefaultFFmpegFolder,
                    CommonConsts.FFprobeBinaryName,
                    "-version") ??
                throw new InvalidOperationException($"{CommonConsts.FFprobeBinaryName} not found"));

        public string GetH264BitrateArg(int height, int width) =>
            GetH264Bitrate(height, width) + "k";

        public string[] GetHlsEncodingSettings(int[] outputHeights)
        {
            ArgumentNullException.ThrowIfNull(outputHeights);

            //a video of every output height, with audio
            var inputHeight = outputHeights.Max();
            return BuildHlsFFmpegCommandArgs(
                ["-i", "input"],
                inputHeight,
                inputHeight * 16 / 9,
                "0:a:0",
                30,
                null,
                outputHeights,
                "output",
                out _,
                out _).ToArray();
        }

        public Task<FFProbeResultDto> GetStreamsInfoAsync(
            string videoFileAbsoluteUri,
            CancellationToken cancellationToken) =>
            ProbeAsync(
                ["-show_entries", "stream=codec_name,codec_type,field_order,pix_fmt"],
                videoFileAbsoluteUri,
                cancellationToken);

        public async Task<FFProbeResultDto> GetVideoInfoAsync(
            string videoFileAbsoluteUri,
            CancellationToken cancellationToken)
        {
            var ffProbeResult = await ProbeAsync(
                [
                    "-show_entries", "format=duration",
                    "-show_entries", "stream=width,height"
                ],
                videoFileAbsoluteUri,
                cancellationToken);

            /*
             * ffProbe return even an empty element in Streams
             * Take the right resolution with OrderByDescending
             */
            ffProbeResult.Streams = new[] { ffProbeResult.Streams.OrderByDescending(s => s.Height).First() };

            return ffProbeResult;
        }

        /// <summary>
        /// The major version of libavformat in the output of -version of FFmpeg or FFprobe, null when it is missing
        /// </summary>
        internal static int? TryReadLibavformatMajorVersion(string versionOutput)
        {
            var match = LibavformatVersionRegex().Match(versionOutput);
            return match.Success ? int.Parse(match.Groups["major"].Value, CultureInfo.InvariantCulture) : null;
        }

        // Helpers.
        private async Task<FFProbeResultDto> ProbeAsync(
            string[] entriesArgs,
            string fileAbsoluteUri,
            CancellationToken cancellationToken)
        {
            var result = await RunCommandAsync(
                await GetFFprobeBinaryPathAsync(),
                ["-v", "error", .. GetPlaylistInputOptions(fileAbsoluteUri), .. entriesArgs, "-of", "json", fileAbsoluteUri],
                process => process.ReadAllTextAsync(cancellationToken),
                cancellationToken);

            // Inspect result.
            if (result.ExitStatus.ExitCode != 0)
                throw new InvalidOperationException(
                    $"ffprobe command failed with exit code {result.ExitStatus.ExitCode}: {result.Output.StandardError}");

            return JsonSerializer.Deserialize(
                       result.Output.StandardOutput.Trim(),
                       FFProbeJsonSerializerContext.Default.FFProbeResultDto)
                   ?? throw new InvalidDataException($"FFProbe result have an invalid json");
        }

        [SuppressMessage("ReSharper", "AppendToCollectionExpression")]
        private List<string> BuildHlsFFmpegCommandArgs(
            IEnumerable<string> inputArgs,
            int inputHeight,
            int inputWidth,
            string? inputAudioStream,
            double inputFrameRate,
            decimal? coverPictureDuration,
            int[] outputHeights,
            string outputDirectory,
            out string masterPlaylistPath,
            out (string filePath, int height, int width)[] outputVariantRefs)
        {
            // Define resolutions.
            var resolutionRatio = (decimal)inputWidth / inputHeight;
            var outputResolutions = outputHeights
                .Where(height => height <= inputHeight) //don't upscale
                .Select(height =>
                {
                    var scaledWidth = (int)Math.Round(height * resolutionRatio, 0);
                    switch (scaledWidth % 4)
                    {
                        case 1: scaledWidth--; break;
                        case 2: scaledWidth += 2; break;
                        case 3: scaledWidth++; break;
                    }

                    return (height, width: scaledWidth);
                }).ToArray();
            
            // Define streams.
            //the AV1 variants, and the H.264 fallback for the players that can't decode AV1, at the highest
            //resolution up to its maximum height: the players choose among them by the CODECS of the master playlist
            var fallbackResolution = outputResolutions.Any(res => res.height <= HlsFallbackMaxHeight) ?
                outputResolutions.Where(res => res.height <= HlsFallbackMaxHeight).MaxBy(res => res.height) :
                outputResolutions.MinBy(res => res.height);
            (string name, int height, int width, bool isFallback)[] outputStreams =
            [
                .. outputResolutions.Select(res => ($"{res.height}p", res.height, res.width, false)),
                ($"{HlsFallbackStreamNamePrefix}{fallbackResolution.height}p", fallbackResolution.height, fallbackResolution.width, true)
            ];

            // Report references.
            masterPlaylistPath = Path.Combine(outputDirectory, HlsMasterPlaylistName);
            outputVariantRefs = outputResolutions.Select(res => (
                Path.Combine(outputDirectory, $"{res.height}p", HlsStreamPlaylistName),
                res.height,
                res.width)).ToArray();

            // Build FFmpeg args.
            List<string> args = [];

            args.AddRange(inputArgs);                                                               //inputs

            //a key frame at the same times in every stream, the start of each segment among them, so that a
            //player switches between the streams at the boundary of a segment
            args.Add("-force_key_frames"); args.Add($"expr:gte(t,n_forced*{HlsKeyframeIntervalSeconds})");

            //no frame rate over the one SVT-AV1 takes, which refuses a source over it
            args.Add("-fpsmax:v"); args.Add(Av1MaxFrameRate.ToString(CultureInfo.InvariantCulture));

            if (inputAudioStream is not null)                                                       //map input to streams
            {
                args.Add("-map"); args.Add(inputAudioStream);
            }
            foreach (var _ in outputStreams)
            {
                args.Add("-map"); args.Add("0:v:0");
            }

            //the audio is encoded once, in a rendition that every stream refers to, and that plays alone
            List<string> streamMap = inputAudioStream is not null ?
                [$"a:0,agroup:audio,default:yes,name:{HlsAudioRenditionName}"] :
                [];

            //no other key frame from the GOP length of the encoders. At least 2 frames: on a GOP of one FFmpeg asks
            //SVT-AV1 to take forced key frames in its own mode, which it refuses with a target bitrate
            var gopLength = Math.Max(2, (int)Math.Round(inputFrameRate * HlsKeyframeIntervalSeconds));
            for (int i = 0; i < outputStreams.Length; i++)                                          //build output streams
            {
                var stream = outputStreams[i];
                streamMap.Add(inputAudioStream is not null ?
                    $"v:{i},agroup:audio,name:{stream.name}" :
                    $"v:{i},name:{stream.name}");
                if (coverPictureDuration is not null)
                {
                    //the picture, and its copies after it up to the end of the audio: a playlist of the frame alone
                    //would last that frame, and FFmpeg would leave its stream out of the master playlist
                    var copiesDuration = Math.Max(0, Math.Ceiling(coverPictureDuration.Value) - 1);
                    args.Add($"-filter:v:{i}");
                    args.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"fps={CoverPictureFrameRate},tpad=stop_mode=clone:stop_duration={copiesDuration}"));
                }
                args.Add($"-s:v:{i}"); args.Add($"{stream.width}x{stream.height}");
                if (stream.isFallback)
                {
                    args.Add($"-c:v:{i}"); args.Add("libx264");
                    args.Add($"-preset:v:{i}"); args.Add(options.Preset.ToString().ToLowerInvariant());
                    args.Add($"-b:v:{i}"); args.Add(GetH264BitrateArg(stream.height, stream.width));
                }
                else
                {
                    args.Add($"-c:v:{i}"); args.Add("libsvtav1");
                    args.Add($"-preset:v:{i}"); args.Add(Av1Preset.ToString(CultureInfo.InvariantCulture));
                    args.Add($"-b:v:{i}"); args.Add(GetAv1BitrateArg(stream.height, stream.width));
                }
                args.Add($"-g:v:{i}"); args.Add(gopLength.ToString(CultureInfo.InvariantCulture));
            }
            if (inputAudioStream is not null)
            {
                args.Add("-c:a"); args.Add("aac");                                                  //audio codec
            }
            args.Add("-f"); args.Add("hls");                                                        //hls format
            args.Add("-hls_time"); args.Add(HlsSegmentDurationSeconds.ToString(CultureInfo.InvariantCulture)); //segment duration
            args.Add("-hls_list_size"); args.Add("0");                                              //keep all segments
            args.Add("-hls_playlist_type"); args.Add("vod");                                        //video on demand

            //fragmented MP4, since MPEG-TS carries no AV1. FFmpeg numbers the initialization section of each stream
            //(init_<n>.mp4), in the directory of its playlist
            args.Add("-hls_segment_type"); args.Add("fmp4");
            args.Add("-hls_fmp4_init_filename"); args.Add("init.mp4");

            //every segment starts with a key frame: the playlists of the video streams declare that it decodes alone
            args.Add("-hls_flags"); args.Add("independent_segments");
            args.Add("-hls_segment_filename"); args.Add(Path.Combine(outputDirectory, "%v/%d.m4s")); //segments filename

            args.Add("-var_stream_map"); args.Add(string.Join(' ', streamMap));                     //map output streams
            args.Add("-master_pl_name"); args.Add(HlsMasterPlaylistName);                           //master playlist name

            //FFmpeg lists each stream playlist in the master one with the separator this pattern has after
            //the output directory: a playlist is read as a url, so it is '/' on every system
            args.Add(Path.Combine(outputDirectory, $"%v/{HlsStreamPlaylistName}"));                 //stream playlist names
            
            return args;
        }

        /// <summary>
        /// Build FFmpeg command args to encode current source video
        /// </summary>
        /// <param name="inputArgs">The args of the inputs of FFmpeg</param>
        /// <param name="inputVariant">Input video variant</param>
        /// <param name="outputHeights">Required output video heights</param>
        /// <param name="outputDirectory">The destination directory for encoded files</param>
        /// <param name="outputVariantRefs">Output video variant references</param>
        /// <returns>FFmpeg args list</returns>
        private List<string> BuildMp4FFmpegCommandArgs(
            IEnumerable<string> inputArgs,
            VideoVariantBase inputVariant,
            int[] outputHeights,
            string outputDirectory,
            out (string filePath, int height, int width)[] outputVariantRefs)
        {
            // Define resolutions.
            var resolutionRatio = (decimal)inputVariant.Width / inputVariant.Height;
            var outputResolutions = outputHeights
                .Where(height => height <= inputVariant.Height) //don't upscale
                .Select(height =>
                {
                    var scaledWidth = (int)Math.Round(height * resolutionRatio, 0);
                    switch (scaledWidth % 4)
                    {
                        case 1: scaledWidth--; break;
                        case 2: scaledWidth += 2; break;
                        case 3: scaledWidth++; break;
                    }

                    return (height, width: scaledWidth);
                }).ToArray();
            
            // Build FFmpeg args.
            var args = new List<string>();
            var outputVariantRefsList = new List<(string filePath, int height, int width)>();
            
            args.AddRange(inputArgs);                                                          //inputs

            //all output variants
            foreach (var (height, width) in outputResolutions)
            {
                args.Add("-c:a"); args.Add("aac");                                             //audio codec
                args.Add("-c:v"); args.Add("libx264");                                         //video codec
                args.Add("-preset"); args.Add(options.Preset.ToString().ToLowerInvariant());   //preset
                args.Add("-movflags"); args.Add("faststart");                                  //flags
                args.Add("-vf");                                                               //filters
                {
                    string[] filters = [$"scale=w={width}:h={height}"];
                    args.Add($"{filters.Aggregate((r, f) => $"{r},{f}")}");
                }
                var outputFilePath = Path.Combine(outputDirectory, $"{height}.mp4"); //output
                args.Add(outputFilePath);

                // Add output info.
                outputVariantRefsList.Add((outputFilePath, height, width));
            }

            // Return values.
            outputVariantRefs = outputVariantRefsList.ToArray();
            return args;
        }

        /// <summary>
        /// The bitrate of an H.264 stream in kbps, from the HLS authoring table of Apple, reduced by the options
        /// </summary>
        /// <param name="height">The height of the stream</param>
        /// <param name="width">The width of the stream</param>
        /// <returns>The bitrate in kbps</returns>
        private int GetH264Bitrate(int height, int width)
        {
            var area = height * width;
            var maxKey = HlsBitrateByArea.Keys.Max();

            int bitrate;
            if (HlsBitrateByArea.TryGetValue(area, out int value)) //exact match, take it
                bitrate = value;
            else if (maxKey < area) //bigger than any in table, extend bitrate proportionally with last value
                bitrate = (int)((long)area * HlsBitrateByArea[maxKey] / maxKey);
            else //create linear interpolation between prev and next value
            {
                var floorKey = HlsBitrateByArea.Keys.OrderDescending().First(k => k < area);
                var ceilingKey = HlsBitrateByArea.Keys.Order().First(k => k > area);

                bitrate = (int)(((long)HlsBitrateByArea[ceilingKey] - HlsBitrateByArea[floorKey]) * (area - floorKey) /
                    (ceilingKey - floorKey) + HlsBitrateByArea[floorKey]);
            }

            return bitrate / (int)options.BitrateReduction;
        }

        /// <summary>
        /// The options that FFmpeg and FFprobe need to read an input that is a local HLS playlist, whatever the names of
        /// its files. By default they refuse a segment with an extension that they don't know, or that is not the one of
        /// its format: it keeps the playlist of another host away from the local files, while a local one is of the user,
        /// or written by the importer for the copies of a video on Swarm
        /// </summary>
        private static string[] GetPlaylistInputOptions(string inputAbsoluteUri)
        {
            if (!File.Exists(inputAbsoluteUri))
                return [];

            using var stream = File.OpenRead(inputAbsoluteUri);
            var header = new byte[HlsPlaylistHeader.Length];
            return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
                   header.AsSpan().SequenceEqual(HlsPlaylistHeader) ?
                ["-allowed_extensions", "ALL", "-extension_picky", "0"] :
                [];
        }

        /// <summary>
        /// Run a command to its end, reading what it writes. Its standard input is empty: FFmpeg asks there whether
        /// to overwrite an output that exists, finds no answer and ends with an error, and no command takes the
        /// input of the program. A cancellation of the run kills the command, which has ended when the cancellation
        /// is thrown, and so does the end of the program, where the system ties a process to the one that started it
        /// </summary>
        /// <param name="executable">The binary to run</param>
        /// <param name="args">The args of the binary</param>
        /// <param name="readOutputAsync">The reading of the output and of the errors of the command, up to their end</param>
        /// <param name="cancellationToken">The cancellation token</param>
        /// <returns>How the command ended, and what was read of its output</returns>
        private static async Task<(ProcessExitStatus ExitStatus, TOutput Output)> RunCommandAsync<TOutput>(
            string executable,
            IEnumerable<string> args,
            Func<Process, Task<TOutput>> readOutputAsync,
            CancellationToken cancellationToken)
        {
            using var emptyInput = File.OpenNullHandle();
            var startInfo = new ProcessStartInfo(executable, args)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardInputHandle = emptyInput
            };
            //macOS has no way to tie it
            if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
                startInfo.KillOnParentExit = true;

            using var process = Process.Start(startInfo) ??
                                throw new InvalidOperationException($"Can't start {executable}");
            try
            {
                var output = await readOutputAsync(process);
                return (await process.WaitForExitStatusAsync(cancellationToken), output);
            }
            catch
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
        }

        /// <summary>
        /// Check for existing binary file from custom folder, fallback folder or global path
        /// </summary>
        /// <param name="customFolderPath">Optional custom folder path</param>
        /// <param name="fallbackFolderPath">A default fallback folder path</param>
        /// <param name="binaryName">Binary file to check</param>
        /// <param name="binaryTestArgs">Optional binary args to test with global invoke</param>
        /// <returns>The binary path, null if it doesn't exist</returns>
        private static async Task<string?> TryFindBinaryPathAsync(
            string? customFolderPath,
            string fallbackFolderPath,
            string binaryName,
            params string[] binaryTestArgs)
        {
            // If present, take custom folder and ignore others.
            if (customFolderPath is not null)
            {
                var customBinaryPath = Path.Combine(customFolderPath, binaryName);
                return File.Exists(customBinaryPath) ?
                    customBinaryPath : null;
            }
            
            // Else, test fallback folder.
            var fallbackBinaryPath = Path.Combine(fallbackFolderPath, binaryName);
            if (File.Exists(fallbackBinaryPath))
                return fallbackBinaryPath;

            // Test for global binary.
            try
            {
                var result = await RunCommandAsync(
                    binaryName,
                    binaryTestArgs,
                    process => process.ReadAllTextAsync(),
                    CancellationToken.None);
                if (result.ExitStatus.ExitCode == 0)
                    return binaryName;
            }
            catch (Win32Exception) { }

            // Not found.
            return null;
        }

        /// <summary>
        /// Read a frame rate as FFprobe writes it, a fraction
        /// </summary>
        /// <param name="frameRate">The fraction</param>
        /// <returns>The frame rate, null when it is not a positive number, as the 0/0 of a stream without one</returns>
        private static double? TryParseFrameRate(string? frameRate)
        {
            if (frameRate?.Split('/') is not [var numeratorText, var denominatorText] ||
                !int.TryParse(numeratorText, NumberStyles.None, CultureInfo.InvariantCulture, out var numerator) ||
                !int.TryParse(denominatorText, NumberStyles.None, CultureInfo.InvariantCulture, out var denominator) ||
                numerator == 0 ||
                denominator == 0)
                return null;
            return (double)numerator / denominator;
        }

        /// <summary>
        /// Refuse a binary older than FFmpeg 9. The version is the one of its libavformat, since a build from git
        /// reports no release number
        /// </summary>
        /// <param name="binaryPath">The binary of FFmpeg or FFprobe</param>
        /// <returns>The binary</returns>
        private static async Task<string> VerifyBinaryVersionAsync(string binaryPath)
        {
            string versionOutput;
            try
            {
                var result = await RunCommandAsync(
                    binaryPath,
                    ["-version"],
                    process => process.ReadAllTextAsync(),
                    CancellationToken.None);
                if (result.ExitStatus.ExitCode != 0)
                    throw new InvalidOperationException(
                        $"{binaryPath} -version failed with exit code {result.ExitStatus.ExitCode}: {result.Output.StandardError}");

                versionOutput = result.Output.StandardOutput;
            }
            catch (Win32Exception e)
            {
                throw new InvalidOperationException($"Can't run {binaryPath}", e);
            }

            if (TryReadLibavformatMajorVersion(versionOutput) is not { } majorVersion ||
                majorVersion < MinLibavformatMajorVersion)
            {
                var versionMatch = VersionRegex().Match(versionOutput);
                throw new InvalidOperationException(
                    $"FFmpeg 9 or newer is required, {binaryPath} is version " +
                    (versionMatch.Success ? versionMatch.Groups["version"].Value : "unknown"));
            }

            return binaryPath;
        }

    }
}
