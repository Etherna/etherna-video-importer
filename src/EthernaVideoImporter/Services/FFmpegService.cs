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
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.FFmpeg;
using Etherna.VideoImporter.Options;
using Medallion.Shell;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.ComponentModel;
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
        /// The long side, in pixels, of the copy of an image that its blurhash is computed on
        /// </summary>
        private const int BlurhashImageSide = 32;
        [GeneratedRegex(@"\s*Duration: (?<h>\d+):(?<m>\d{2}):(?<s>\d{2})\.(?<c>\d{2})")]
        private static partial Regex DurationRegex();

        /// <summary>
        /// The file of a video encoding written in its output directory when it completes
        /// </summary>
        public const string EncodingCompletionFileName = "encoding-completion.json";
        private readonly Dictionary<int, int> HlsBitrateByArea;
        private const string HlsMasterPlaylistName = "master.m3u8";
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
            IOptions<FFmpegServiceOptions> options,
            IUFileProvider uFileProvider)
        {
            this.chunkStore = new SwarmClientChunkStore(beeClient);
            this.hlsService = hlsService;
            this.ioService = ioService;
            this.options = options.Value;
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
            SwarmAddress? swarmAddress = null)
        {
            ArgumentNullException.ThrowIfNull(mainFileUri);

            var mainFileAbsoluteUri = mainFileUri.ToAbsoluteUri();
            var mainFile = await uFileProvider.BuildFileAsync(mainFileAbsoluteUri, swarmAddress, chunkStore);
            var ffProbeResult = await GetVideoInfoAsync(mainFileAbsoluteUri.OriginalUri);
            var duration = TimeSpan.FromTicks((long)(ffProbeResult.Format.Duration * TimeSpan.TicksPerSecond));
            
            // Get main file directory.
            var masterFileDirectory = mainFileUri.TryGetParentDirectoryAsAbsoluteUri();
            if (masterFileDirectory is null)
                throw new InvalidOperationException($"Can't get parent directory of {mainFileUri.OriginalUri}");
            
            switch (Path.GetExtension(mainFile.FileName).ToLowerInvariant())
            {
                //hls
                case ".m3u8":
                {
                    var masterPlaylist = await hlsService.TryParseHlsMasterPlaylistFromFileAsync(mainFile);
                    
                    //if is a master playlist
                    if (masterPlaylist is not null) 
                        return await hlsService.ParseVideoEncodingFromHlsMasterPlaylistFileAsync(
                            duration,
                            mainFile,
                            swarmAddress,
                            masterPlaylist,
                            chunkStore);
                    
                    //else, this is a single stream playlist
                    var variant = await hlsService.ParseVideoVariantFromHlsStreamPlaylistFileAsync(
                        mainFile,
                        swarmAddress,
                        ffProbeResult.Streams.First(s => s.Height != 0).Height,
                        ffProbeResult.Streams.First(s => s.Height != 0).Width,
                        chunkStore);
                    return new HlsVideoEncoding(
                        duration,
                        masterFileDirectory.OriginalUri,
                        null,
                        [variant],
                        []);
                }
                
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
            string outputDirectory)
        {
            Directory.CreateDirectory(outputDirectory);
            
            // Extract and encode sub tracks.
            List<SubtitleFile> encodedSubFiles = new List<SubtitleFile>();
            for (int i = 0; i < subtitleTracks.Length; i++)
            {
                var outputFilePath = Path.Combine(outputDirectory, $"{i}.vtt");
                
                var args = new []
                {
                    "-i", inputVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri,
                    "-map", $"0:s:{i}",
                    outputFilePath
                };
                
                // Run command, waiting until its end.
                var result = await WaitInterruptibleCommandAsync(
                    Command.Run(await GetFFmpegBinaryPathAsync(), args));

                // Inspect and print result.
                if (!result.Success)
                    throw new InvalidOperationException($"Command failed with exit code {result.ExitCode}: {result.StandardError}");
                
                encodedSubFiles.Add(await SubtitleFile.BuildNewAsync(
                    uFileProvider.BuildNewUFile(
                        new BasicUUri(outputFilePath, UUriKind.Local)),
                        subtitleTracks[i].Language.Name,
                        subtitleTracks[i].Language.Code));
            }

            return encodedSubFiles.ToArray();
        }

        [SuppressMessage("Performance", "CA1814:Prefer jagged arrays over multidimensional",
            Justification = "Blurhash.Core encodes a multidimensional array of pixels")]
        public async Task<ThumbnailFile[]> EncodeThumbnailsAsync(
            BasicUUri inputImageUri,
            int[] outputWidths,
            string outputDirectory)
        {
            ArgumentNullException.ThrowIfNull(inputImageUri);
            ArgumentNullException.ThrowIfNull(outputWidths);

            Directory.CreateDirectory(outputDirectory);

            var inputImageAbsoluteUri = inputImageUri.ToAbsoluteUri().OriginalUri;
            var inputImage = (await GetVideoInfoAsync(inputImageAbsoluteUri)).Streams.First();
            var aspectRatio = (float)inputImage.Width / inputImage.Height;

            // Compute the blurhash, once for all the thumbnails.
            //on a copy of the image with its long side of a few pixels, which give its 4x4 components as the whole image
            var (pixelsWidth, pixelsHeight) = inputImage.Width >= inputImage.Height ?
                (BlurhashImageSide, Math.Max(1, (int)Math.Round(BlurhashImageSide / aspectRatio))) :
                (Math.Max(1, (int)Math.Round(BlurhashImageSide * aspectRatio)), BlurhashImageSide);
            using var pixelsStream = new MemoryStream();
            var pixelsResult = await WaitInterruptibleCommandAsync(
                Command.Run(
                        await GetFFmpegBinaryPathAsync(),
                        "-i", inputImageAbsoluteUri,
                        "-vf", $"scale={pixelsWidth}:{pixelsHeight}:flags=area",
                        "-frames:v", "1",
                        "-f", "rawvideo",
                        "-pix_fmt", "rgb24",
                        "-")
                    .RedirectTo(pixelsStream));
            if (!pixelsResult.Success)
                throw new InvalidOperationException($"Command failed with exit code {pixelsResult.ExitCode}: {pixelsResult.StandardError}");

            var rgbBytes = pixelsStream.ToArray();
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
                var outputFilePath = Path.Combine(outputDirectory, $"{height}.jpg");

                //a thumbnail that exists is refused here: FFmpeg refuses it too with -n, which keeps it from asking
                //on its input whether to overwrite, but up to its version 8 it exits with success
                if (File.Exists(outputFilePath))
                    throw new IOException($"The thumbnail {outputFilePath} already exists");

                var result = await WaitInterruptibleCommandAsync(
                    Command.Run(
                        await GetFFmpegBinaryPathAsync(),
                        "-i", inputImageAbsoluteUri,
                        "-vf", $"scale={width}:{height}",
                        "-frames:v", "1",
                        "-q:v", ThumbnailJpegQuantizer.ToString(CultureInfo.InvariantCulture),
                        "-n",
                        outputFilePath));
                if (!result.Success)
                    throw new InvalidOperationException($"Command failed with exit code {result.ExitCode}: {result.StandardError}");

                thumbnailFiles.Add(await ThumbnailFile.BuildNewAsync(
                    uFileProvider.BuildNewUFile(new BasicUUri(outputFilePath, UUriKind.Local)),
                    blurhash,
                    height,
                    ImageType.Jpeg,
                    width));
            }

            return thumbnailFiles.ToArray();
        }

        public async Task<VideoEncodingBase> EncodeVideoAsync(
            VideoVariantBase inputVideoVariant,
            int[] outputHeights,
            VideoType outputType,
            string outputDirectory)
        {
            // Encode at its own height a source lower than every output one.
            //made even: H.264 takes no odd height with the chroma subsampling of most sources
            if (outputHeights.All(height => height > inputVideoVariant.Height))
                outputHeights = [inputVideoVariant.Height - inputVideoVariant.Height % 2];

            // Compose FFmpeg command args.
            List<string> args;
            string? masterPlaylistPath = null;
            (string filePath, int height, int width)[] outputVariantRefs;
            switch (outputType)
            {
                case VideoType.Dash: throw new NotImplementedException();
                case VideoType.Hls:
                {
                    // Find if the input has an audio stream to encode.
                    //a probe that fails is not an input without audio
                    var audioProbeCommand = Command.Run(
                        await GetFFprobeBinaryPathAsync(),
                        "-v", "error",
                        "-select_streams", "a:0",
                        "-show_entries", "stream=index",
                        "-of", "csv=p=0",
                        inputVideoVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri);
                    var audioProbeResult = await audioProbeCommand.Task;
                    if (!audioProbeResult.Success)
                        throw new InvalidOperationException(
                            $"ffprobe command failed with exit code {audioProbeResult.ExitCode}: {audioProbeResult.StandardError}");

                    args = BuildHlsFFmpegCommandArgs(
                        inputVideoVariant,
                        !string.IsNullOrWhiteSpace(audioProbeResult.StandardOutput),
                        outputHeights,
                        outputDirectory,
                        out masterPlaylistPath,
                        out outputVariantRefs);
                    break;
                }
                case VideoType.Mp4:
                    args = BuildMp4FFmpegCommandArgs(
                        inputVideoVariant,
                        outputHeights,
                        outputDirectory,
                        out outputVariantRefs);
                    break;
                default:
                    throw new InvalidOperationException($"Can't encode to {outputType}");
            }

            // Reuse the encoding of the same command that a run before completed in the output directory, with its
            // input unchanged.
            //only a local input is known unchanged, by its size and the time it was last written
            var inputUri = inputVideoVariant.EntryFile.UUri.ToAbsoluteUri();
            var inputFile = inputUri.UriKind == UUriKind.LocalAbsolute ? new FileInfo(inputUri.OriginalUri) : null;
            var completionFilePath = Path.Combine(outputDirectory, EncodingCompletionFileName);
            EncodingCompletionDto? completion = null;
            if (inputFile is not null && File.Exists(completionFilePath))
            {
                //a completion that can't be read is not one
                try
                {
                    completion = JsonSerializer.Deserialize(
                        await File.ReadAllTextAsync(completionFilePath),
                        EncodingCompletionJsonSerializerContext.Default.EncodingCompletionDto);
                }
                catch (JsonException) { }
            }

            var outputHeightsText = outputVariantRefs.Select(o => o.height.ToString(CultureInfo.InvariantCulture))
                .Aggregate((a, h) => $"{a}, {h}");
            TimeSpan duration;
            if (completion is not null &&
                completion.Args.SequenceEqual(args) &&
                completion.InputLastWriteTimeUtc == inputFile!.LastWriteTimeUtc &&
                completion.InputLength == inputFile.Length)
            {
                ioService.WriteLine($"Variants [{outputHeightsText}] already encoded by a run before");
                duration = completion.Duration;
            }
            else
            {
                //the files of an encoding not completed, or of another one, are not kept: FFmpeg doesn't overwrite them
                if (Directory.Exists(outputDirectory))
                    Directory.Delete(outputDirectory, true);
                Directory.CreateDirectory(outputDirectory);

                ioService.WriteLine($"Encoding variants [{outputHeightsText}]...");

                // Run FFmpeg command.
                var command = Command.Run(await GetFFmpegBinaryPathAsync(), args);

                // Print filtered console output, keeping the last of its other lines, and find the duration in them.
                //the output is read only here: a second reader of the same streams would take a part of the lines
                var outputReadingTask = Task.Run(() =>
                {
                    TimeSpan? duration = null;
                    Queue<string> lastLines = new();
                    var omittedLinesCount = 0L;

                    /*
                     * WTF! It works as an async method.
                     * The enumerable is built on top of a "while(true)" that ends when the process is stopped.
                     */
                    foreach (var line in command.GetOutputAndErrorLines())
                    {
                        var trimmedLine = line.TrimStart();
                        if (trimmedLine.StartsWith("frame=", StringComparison.InvariantCulture))
                        {
                            ioService.WriteProgress(trimmedLine);
                            continue;
                        }

                        //an output that grows with the video, as a warning at each frame, doesn't fill the memory
                        lastLines.Enqueue(line);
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
                });

                // Waiting until end and stop console output.
                //the command can end before its output is read: what the reading finds is known when it ends
                var result = await WaitInterruptibleCommandAsync(command);
                var output = await outputReadingTask;

                // Validate result.
                if (!result.Success)
                    throw new InvalidOperationException(
                        $"Command failed with exit code {result.ExitCode}: {string.Join(
                            Environment.NewLine,
                            output.omittedLinesCount == 0 ?
                                output.lastLines :
                                output.lastLines.Prepend($"[first lines omitted: {output.omittedLinesCount}]"))}");

                duration = output.duration ??
                    throw new InvalidOperationException($"Didn't identify duration from ffmpeg outputs");

                // Complete the encoding, for the next run.
                //written last: an output without its completion was not completed
                if (inputFile is not null)
                    await File.WriteAllTextAsync(
                        completionFilePath,
                        JsonSerializer.Serialize(
                            new EncodingCompletionDto
                            {
                                Args = args.ToArray(),
                                Duration = duration,
                                InputLastWriteTimeUtc = inputFile.LastWriteTimeUtc,
                                InputLength = inputFile.Length
                            },
                            EncodingCompletionJsonSerializerContext.Default.EncodingCompletionDto));
            }

            switch (outputType)
            {
                case VideoType.Dash:
                    throw new NotImplementedException();
                case VideoType.Hls:
                {
                    List<HlsVideoVariant> variants = [];
                    foreach (var varRef in outputVariantRefs)
                    {
                        var streamPlaylistFile = await uFileProvider.BuildLocalFileAsync(varRef.filePath);
                        variants.Add(await hlsService.ParseVideoVariantFromHlsStreamPlaylistFileAsync(
                            streamPlaylistFile,
                            null,
                            varRef.height,
                            varRef.width,
                            chunkStore));
                    }
                    return new HlsVideoEncoding(
                        duration,
                        outputDirectory,
                        await uFileProvider.BuildLocalFileAsync(
                            masterPlaylistPath ?? throw new InvalidOperationException("Master playlist path can't be null here")),
                        variants.ToArray(),
                        []);
                }
                case VideoType.Mp4:
                {
                    List<SingleFileVideoVariant> variants = [];
                    foreach (var varRef in outputVariantRefs)
                    {
                        var variantFile = await uFileProvider.BuildLocalFileAsync(varRef.filePath);
                        variants.Add(new SingleFileVideoVariant(variantFile, varRef.height, varRef.width));
                    }
                    return new Mp4VideoEncoding(
                        duration,
                        outputDirectory,
                        variants.ToArray());
                }
                default:
                    throw new InvalidOperationException($"Can't encode to {outputType}");
            }
        }
        
        public async Task<string> ExtractThumbnailAsync(
            VideoVariantBase inputVideoVariant,
            ProjectDirectory projectDirectory)
        {
            ioService.WriteLine($"Extract random thumbnail");

            // Run FFmpeg command.
            var outputThumbnailFilePath = Path.Combine(
                projectDirectory.DirPath,
                $"input_{inputVideoVariant.Width}x{inputVideoVariant.Height}.jpg");
            //the frame a run before extracted is overwritten
            var args = new[] {
                "-i", inputVideoVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri,
                "-vf", "select='eq(pict_type\\,I)',random",
                "-vframes", "1",
                "-y",
                outputThumbnailFilePath
            };
            var result = await WaitInterruptibleCommandAsync(
                Command.Run(await GetFFmpegBinaryPathAsync(), args.Cast<object>()));

            // Inspect and print result.
            if (!result.Success)
                throw new InvalidOperationException($"Command failed with exit code {result.ExitCode}: {result.StandardError}");

            return outputThumbnailFilePath;
        }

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

        public string GetH264BitrateArg(int height, int width)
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

            return bitrate / (int)options.BitrateReduction + "k";
        }

        public async Task<FFProbeResultDto> GetVideoInfoAsync(string videoFileAbsoluteUri)
        {
            var args = new[] {
                $"-v", "error",
                "-show_entries", "format=duration",
                "-show_entries", "stream=width,height",
                "-of", "json",
                videoFileAbsoluteUri};

            var command = Command.Run(await GetFFprobeBinaryPathAsync(), args.Cast<object>());
            command.Wait();
            var result = command.Result;

            // Inspect result.
            if (!result.Success)
                throw new InvalidOperationException($"ffprobe command failed with exit code {result.ExitCode}: {result.StandardError}");

            var ffProbeResult = JsonSerializer.Deserialize(
                                    result.StandardOutput.Trim(),
                                    FFProbeJsonSerializerContext.Default.FFProbeResultDto)
                                ?? throw new InvalidDataException($"FFProbe result have an invalid json");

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
        [SuppressMessage("ReSharper", "AppendToCollectionExpression")]
        private List<string> BuildHlsFFmpegCommandArgs(
            VideoVariantBase inputVariant,
            bool encodeAudio,
            int[] outputHeights,
            string outputDirectory,
            out string masterPlaylistPath,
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
            
            // Report references.
            masterPlaylistPath = Path.Combine(outputDirectory, HlsMasterPlaylistName);
            outputVariantRefs = outputResolutions.Select(res => (
                Path.Combine(outputDirectory, $"{res.height}p", HlsStreamPlaylistName),
                res.height,
                res.width)).ToArray();
            
            // Build FFmpeg args.
            List<string> args = [];

            args.Add("-i"); args.Add(inputVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri);      //input
            foreach (var _ in outputResolutions)                                                    //map input to streams
            {
                args.Add("-map"); args.Add("0:v:0");
                if (encodeAudio)
                {
                    args.Add("-map"); args.Add("0:a:0");
                }
            }
            for (int i = 0; i < outputResolutions.Length; i++)                                      //build output streams
            {
                args.Add($"-s:v:{i}"); args.Add($"{outputResolutions[i].width}x{outputResolutions[i].height}");
                args.Add($"-b:v:{i}"); args.Add(GetH264BitrateArg(outputResolutions[i].height, outputResolutions[i].width));
            }   
            args.Add("-preset"); args.Add(options.Preset.ToString().ToLowerInvariant());            //preset
            args.Add("-c:a"); args.Add("aac");                                                      //audio codec
            args.Add("-c:v"); args.Add("libx264");                                                  //video codec
            args.Add("-f"); args.Add("hls");                                                        //hls format
            args.Add("-hls_time"); args.Add("6");                                                   //segment duration
            args.Add("-hls_list_size"); args.Add("0");                                              //keep all segments
            args.Add("-hls_playlist_type"); args.Add("vod");                                        //video on demand
            args.Add("-hls_segment_filename"); args.Add(Path.Combine(outputDirectory, "%v/%d.ts")); //segments filename
            args.Add("-var_stream_map");                                                            //map output streams
            args.Add(string.Join(' ', outputResolutions.Select(
                (res, i) => encodeAudio ?
                    $"v:{i},a:{i},name:{res.height}p" :
                    $"v:{i},name:{res.height}p")));
            args.Add("-master_pl_name"); args.Add(HlsMasterPlaylistName);                           //master playlist name

            //FFmpeg lists each stream playlist in the master one with the separator this pattern has after
            //the output directory: a playlist is read as a url, so it is '/' on every system
            args.Add(Path.Combine(outputDirectory, $"%v/{HlsStreamPlaylistName}"));                 //stream playlist names
            
            return args;
        }

        /// <summary>
        /// Build FFmpeg command args to encode current source video
        /// </summary>
        /// <param name="inputVariant">Input video variant</param>
        /// <param name="outputHeights">Required output video heights</param>
        /// <param name="outputDirectory">The destination directory for encoded files</param>
        /// <param name="outputVariantRefs">Output video variant references</param>
        /// <returns>FFmpeg args list</returns>
        private List<string> BuildMp4FFmpegCommandArgs(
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
            
            args.Add("-i"); args.Add(inputVariant.EntryFile.UUri.ToAbsoluteUri().OriginalUri); //input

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
            params object[] binaryTestArgs)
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
                var command = Command.Run(binaryName, binaryTestArgs);
                var result = await command.Task;
                if (result.Success)
                    return binaryName;
            }
            catch (Win32Exception) { }

            // Not found.
            return null;
        }

        /// <summary>
        /// Refuse a binary older than FFmpeg 9. The version is the one of its libavformat, since a build from git
        /// reports no release number
        /// </summary>
        /// <param name="binaryPath">The binary of FFmpeg or FFprobe</param>
        /// <returns>The binary</returns>
        private static async Task<string> VerifyBinaryVersionAsync(string binaryPath)
        {
            CommandResult result;
            try
            {
                result = await Command.Run(binaryPath, "-version").Task;
            }
            catch (Win32Exception e)
            {
                throw new InvalidOperationException($"Can't run {binaryPath}", e);
            }

            if (!result.Success)
                throw new InvalidOperationException(
                    $"{binaryPath} -version failed with exit code {result.ExitCode}: {result.StandardError}");

            if (TryReadLibavformatMajorVersion(result.StandardOutput) is not { } majorVersion ||
                majorVersion < MinLibavformatMajorVersion)
            {
                var versionMatch = VersionRegex().Match(result.StandardOutput);
                throw new InvalidOperationException(
                    $"FFmpeg 9 or newer is required, {binaryPath} is version " +
                    (versionMatch.Success ? versionMatch.Groups["version"].Value : "unknown"));
            }

            return binaryPath;
        }

        /// <summary>
        /// Wait for the end of a command, which an interruption of the run kills in the meantime
        /// </summary>
        /// <param name="command">The running command</param>
        /// <returns>The result of the command</returns>
        private async Task<CommandResult> WaitInterruptibleCommandAsync(Command command)
        {
            //the handler is of this command alone, and is removed with its end: the service outlives its commands
            ConsoleCancelEventHandler killCommand = (_, _) => command.Kill();
            ioService.CancelKeyPress += killCommand;
            try
            {
                return await command.Task;
            }
            finally
            {
                ioService.CancelKeyPress -= killCommand;
            }
        }
    }
}
