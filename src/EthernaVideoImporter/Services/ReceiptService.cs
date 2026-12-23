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
using Etherna.Sdk.Tools.Video.Models;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Stores;
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.Domain.Directories;
using Etherna.VideoImporter.Models.Receipts;
using Etherna.VideoImporter.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    internal sealed class ReceiptService(
        IEncodingService encodingService,
        IIoService ioService,
        IUFileProvider uFileProvider,
        VideoUploaderServiceOptions uploaderOptions)
        : IReceiptService
    {
        // Consts.
        private const string TemporaryFileExtension = ".tmp";

        // Methods.
        public async Task CompleteContentChunksAsync(
            SourceVideo video,
            string[]? sourceState,
            ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(video);

            if (sourceState is not null)
                await WriteReceiptAsync(
                    BuildVideoReceipt(
                        video,
                        BuildChunksOrigin(sourceState),
                        CountContentChunks(projectDirectory),
                        projectDirectory),
                    projectDirectory.ChunksDirectory.ReceiptPath,
                    ReceiptJsonSerializerContext.Default.VideoReceiptDto);

            DeleteEncodedVideo(projectDirectory);
        }

        public async Task CompleteDownloadAsync(
            DownloadReceiptDto receipt,
            ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(receipt);

            await WriteReceiptAsync(
                receipt,
                projectDirectory.DownloadReceiptPath,
                ReceiptJsonSerializerContext.Default.DownloadReceiptDto);
        }

        public async Task CompleteEncodingAsync(
            SourceVideo video,
            string[]? sourceState,
            ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(video);

            if (sourceState is not null)
                await WriteReceiptAsync(
                    BuildVideoReceipt(video, BuildOrigin(sourceState), null, projectDirectory),
                    projectDirectory.EncodedDirectory.ReceiptPath,
                    ReceiptJsonSerializerContext.Default.VideoReceiptDto);

            projectDirectory.SourceDirectory.DeleteIfExists();
        }

        public async Task SavePostageBatchAsync(
            PostageBatchReceiptDto receipt,
            ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(receipt);

            await WriteReceiptAsync(
                receipt,
                projectDirectory.ChunksDirectory.PostageBatchReceiptPath,
                ReceiptJsonSerializerContext.Default.PostageBatchReceiptDto);
        }

        public Task<DownloadReceiptDto?> TryGetDownloadAsync(ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);

            return TryReadReceiptAsync(
                projectDirectory.DownloadReceiptPath,
                ReceiptJsonSerializerContext.Default.DownloadReceiptDto);
        }

        public async Task<SourceVideo?> TryGetEncodedVideoAsync(
            VideoMetadataBase videoMetadata,
            string[]? sourceState,
            ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(videoMetadata);

            var receipt = await TryReadReceiptAsync(
                projectDirectory.EncodedDirectory.ReceiptPath,
                ReceiptJsonSerializerContext.Default.VideoReceiptDto);
            if (receipt is null ||
                sourceState is null ||
                !receipt.Origin.SequenceEqual(BuildOrigin(sourceState)) ||
                !GetVideoFiles(receipt).Concat(GetOtherFiles(receipt)).All(f => IsFileThere(f, projectDirectory)))
            {
                //the run makes another encoding in its place
                DeleteEncodingReceipt(projectDirectory);
                return null;
            }

            //a run stopped right after its receipt didn't delete them
            projectDirectory.SourceDirectory.DeleteIfExists();

            ioService.WriteLine("Video already encoded by a run before");
            return await BuildVideoAsync(receipt, videoMetadata, projectDirectory);
        }

        public Task<PostageBatchReceiptDto?> TryGetPostageBatchAsync(ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);

            return TryReadReceiptAsync(
                projectDirectory.ChunksDirectory.PostageBatchReceiptPath,
                ReceiptJsonSerializerContext.Default.PostageBatchReceiptDto);
        }

        public async Task<SourceVideo?> TryGetVideoInChunksAsync(
            VideoMetadataBase videoMetadata,
            string[]? sourceState,
            ProjectDirectory projectDirectory)
        {
            ArgumentNullException.ThrowIfNull(projectDirectory);
            ArgumentNullException.ThrowIfNull(videoMetadata);

            //a chunk missing from the ones of the receipt would be missing from the published video
            var receipt = await TryReadReceiptAsync(
                projectDirectory.ChunksDirectory.ReceiptPath,
                ReceiptJsonSerializerContext.Default.VideoReceiptDto);
            if (receipt is null ||
                sourceState is null ||
                !receipt.Origin.SequenceEqual(BuildChunksOrigin(sourceState)) ||
                !projectDirectory.ChunksDirectory.ContentDir.Exists() ||
                receipt.ChunksCount != CountContentChunks(projectDirectory) ||
                !GetOtherFiles(receipt).All(f => IsFileThere(f, projectDirectory)))
            {
                projectDirectory.ChunksDirectory.DeleteIfExists();
                return null;
            }

            //a run stopped right after its receipt didn't delete them
            DeleteEncodedVideo(projectDirectory);

            ioService.WriteLine("Chunks of the video already created by a run before");
            return await BuildVideoAsync(receipt, videoMetadata, projectDirectory);
        }

        // Helpers.
        /// <summary>
        /// What the chunks of the files depend on: the files, and the compaction level, since each one changes the
        /// chunks and the references of the files. The uploader that makes them can't tell it here, as the encoder
        /// does: it takes this service
        /// </summary>
        private string[] BuildChunksOrigin(string[] sourceState) =>
            [.. BuildOrigin(sourceState), $"compact level: {uploaderOptions.CompactLevel}"];

        private string[] BuildOrigin(string[] sourceState) =>
            [.. sourceState, .. encodingService.GetVideoEncodingSettings()];

        private async Task<SourceVideo> BuildVideoAsync(
            VideoReceiptDto receipt,
            VideoMetadataBase videoMetadata,
            ProjectDirectory projectDirectory)
        {
            //the sizes of the encoded video come from the receipt: its files may be deleted. A file that more streams
            //list, as the segments of a variant in its i-frame playlist, is one file for them all, as in the encoding:
            //its chunks are created once, while each time they are created again, compacted, it takes another reference
            Dictionary<string, FileBase> filesByPath = [];
            FileBase BuildFile(ReceiptFileDto file)
            {
                if (!filesByPath.TryGetValue(file.Path, out var builtFile))
                {
                    builtFile = new FileBase(
                        file.ByteSize,
                        Path.GetFileName(file.Path),
                        BuildUFile(file),
                        TryParseReference(file));
                    filesByPath.Add(file.Path, builtFile);
                }
                return builtFile;
            }
            UFile BuildUFile(ReceiptFileDto file) => uFileProvider.BuildNewUFile(
                new BasicUUri(GetFilePath(file, projectDirectory), UUriKind.Local));

            List<SubtitleFile> subtitleFiles = [];
            foreach (var subtitle in receipt.Subtitles)
                subtitleFiles.Add(await SubtitleFile.BuildNewAsync(
                    BuildUFile(subtitle.File),
                    subtitle.Label,
                    subtitle.LanguageCode,
                    TryParseReference(subtitle.File)));

            List<ThumbnailFile> thumbnailFiles = [];
            foreach (var thumbnail in receipt.Thumbnails)
                thumbnailFiles.Add(await ThumbnailFile.BuildNewAsync(
                    BuildUFile(thumbnail.File),
                    thumbnail.Blurhash,
                    thumbnail.Height,
                    thumbnail.ImageType,
                    thumbnail.Width,
                    TryParseReference(thumbnail.File)));

            var renditions = receipt.Renditions.Select(r => new HlsRendition(
                BuildFile(r.Stream.Playlist),
                r.Stream.MediaFiles.Select(BuildFile).ToArray(),
                r.Type,
                r.Name,
                r.Language)).ToArray();

            return new SourceVideo(
                videoMetadata,
                subtitleFiles.ToArray(),
                thumbnailFiles.ToArray(),
                new HlsVideoEncoding(
                    receipt.Duration,
                    projectDirectory.EncodedDirectory.VideoDir.DirPath,
                    BuildFile(receipt.MasterPlaylist),
                    receipt.Variants.Select(v => new HlsVideoVariant(
                        BuildFile(v.Stream.Playlist),
                        v.Stream.MediaFiles.Select(BuildFile).ToArray(),
                        v.Height,
                        v.Width,
                        v.Codecs,
                        v.AudioRendition is null ? null : renditions[v.AudioRendition.Value])).ToArray(),
                    receipt.AudioVariants.Select(v => new HlsAudioVariant(
                        BuildFile(v.Stream.Playlist),
                        v.Stream.MediaFiles.Select(BuildFile).ToArray(),
                        v.Codecs)).ToArray(),
                    renditions,
                    receipt.IFramePlaylists.Select(p => new HlsIFramePlaylist(
                        BuildFile(p.Playlist),
                        p.MediaFiles.Select(BuildFile).ToArray())).ToArray()));
        }

        private static VideoReceiptDto BuildVideoReceipt(
            SourceVideo video,
            string[] origin,
            int? chunksCount,
            ProjectDirectory projectDirectory)
        {
            if (video.VideoEncoding is not HlsVideoEncoding encoding)
                throw new InvalidOperationException("A receipt is of a video encoded to HLS");

            ReceiptFileDto BuildFile(FileBase file, string path) => new()
            {
                ByteSize = file.ByteSize,
                Path = path,
                SwarmReference = file.SwarmReference?.ToString()
            };
            ReceiptFileDto BuildOtherFile(FileBase file) =>
                BuildFile(file, Path.GetRelativePath(projectDirectory.EncodedDirectory.DirPath, file.UUri.OriginalUri));
            //by its path in the encoding, which is all on Swarm when the video is published by reference
            ReceiptFileDto BuildVideoFile(FileBase file) =>
                BuildFile(file, Path.Combine(
                    EncodedVideoDirectory.DirName,
                    Path.GetRelativePath(encoding.EncodingDirectoryPath!, file.UUri.OriginalUri)));
            ReceiptStreamDto BuildStream(FileBase playlist, IEnumerable<FileBase> mediaFiles) => new()
            {
                MediaFiles = mediaFiles.Select(BuildVideoFile).ToArray(),
                Playlist = BuildVideoFile(playlist)
            };

            return new VideoReceiptDto
            {
                AudioVariants = encoding.AudioVariants.Select(v => new ReceiptAudioVariantDto
                {
                    Codecs = v.Codecs,
                    Stream = BuildStream(v.PlaylistFile, v.MediaFiles)
                }).ToArray(),
                ChunksCount = chunksCount,
                Duration = encoding.Duration,
                IFramePlaylists = encoding.IFramePlaylists.Select(p => BuildStream(p.PlaylistFile, p.MediaFiles)).ToArray(),
                MasterPlaylist = BuildFile(
                    encoding.MasterFile,
                    Path.Combine(EncodedVideoDirectory.DirName, encoding.MasterFile.FileName)),
                Origin = origin,
                Renditions = encoding.Renditions.Select(r => new ReceiptRenditionDto
                {
                    Language = r.Language,
                    Name = r.Name,
                    Stream = BuildStream(r.PlaylistFile, r.MediaFiles),
                    Type = r.Type
                }).ToArray(),
                Subtitles = video.SubtitleFiles.Select(s => new ReceiptSubtitleDto
                {
                    File = BuildOtherFile(s),
                    Label = s.Label,
                    LanguageCode = s.LanguageCode
                }).ToArray(),
                Thumbnails = video.ThumbnailFiles.Select(t => new ReceiptThumbnailDto
                {
                    Blurhash = t.Blurhash,
                    File = BuildOtherFile(t),
                    Height = t.Height,
                    ImageType = t.ImageType,
                    Width = t.Width
                }).ToArray(),
                Variants = encoding.Variants.Cast<HlsVideoVariant>().Select(v => new ReceiptVariantDto
                {
                    AudioRendition = v.AudioRendition is null ?
                        null :
                        encoding.Renditions.ToList().IndexOf(v.AudioRendition),
                    Codecs = v.Codecs,
                    Height = v.Height,
                    Stream = BuildStream(v.EntryFile, v.MediaFiles),
                    Width = v.Width
                }).ToArray()
            };
        }

        private static int CountContentChunks(ProjectDirectory projectDirectory) =>
            Directory.EnumerateFiles(
                projectDirectory.ChunksDirectory.ContentDir.DirPath,
                '*' + LocalDirectoryChunkStore.CacFileExtension).Count();

        /// <summary>
        /// Delete the encoded video, once its files are in chunks. The thumbnails and the subtitles stay: they take
        /// no space worth of it, and the SDK reads their sizes from them
        /// </summary>
        private static void DeleteEncodedVideo(ProjectDirectory projectDirectory)
        {
            //the receipt of the encoding first: it says that its files are there
            DeleteEncodingReceipt(projectDirectory);
            projectDirectory.EncodedDirectory.VideoDir.DeleteIfExists();
            projectDirectory.SourceDirectory.DeleteIfExists();
        }

        private static void DeleteEncodingReceipt(ProjectDirectory projectDirectory)
        {
            //the deletion of a file throws without its directory
            if (File.Exists(projectDirectory.EncodedDirectory.ReceiptPath))
                File.Delete(projectDirectory.EncodedDirectory.ReceiptPath);
        }

        private static string GetFilePath(ReceiptFileDto file, ProjectDirectory projectDirectory) =>
            Path.Combine(projectDirectory.EncodedDirectory.DirPath, file.Path);

        private static IEnumerable<ReceiptFileDto> GetOtherFiles(VideoReceiptDto receipt) =>
            receipt.Thumbnails.Select(t => t.File).Concat(receipt.Subtitles.Select(s => s.File));

        private static IEnumerable<ReceiptFileDto> GetVideoFiles(VideoReceiptDto receipt) =>
            receipt.Variants.Select(v => v.Stream)
                .Concat(receipt.AudioVariants.Select(v => v.Stream))
                .Concat(receipt.Renditions.Select(r => r.Stream))
                .Concat(receipt.IFramePlaylists)
                .SelectMany(s => s.MediaFiles.Prepend(s.Playlist))
                .Prepend(receipt.MasterPlaylist);

        private static bool IsFileThere(ReceiptFileDto file, ProjectDirectory projectDirectory)
        {
            var fileInfo = new FileInfo(GetFilePath(file, projectDirectory));
            return fileInfo.Exists && fileInfo.Length == file.ByteSize;
        }

        private static SwarmReference? TryParseReference(ReceiptFileDto file) =>
            file.SwarmReference is null ? (SwarmReference?)null : SwarmReference.FromString(file.SwarmReference);

        private static async Task<TReceipt?> TryReadReceiptAsync<TReceipt>(
            string receiptPath,
            JsonTypeInfo<TReceipt> jsonTypeInfo)
            where TReceipt : class
        {
            if (!File.Exists(receiptPath))
                return null;

            //a receipt that can't be read, as the one of another version of the importer, is not one
            try
            {
                return JsonSerializer.Deserialize(await File.ReadAllTextAsync(receiptPath), jsonTypeInfo);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static async Task WriteReceiptAsync<TReceipt>(
            TReceipt receipt,
            string receiptPath,
            JsonTypeInfo<TReceipt> jsonTypeInfo)
        {
            //in one move: a receipt that is there is complete
            var temporaryPath = receiptPath + TemporaryFileExtension;
            await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(receipt, jsonTypeInfo));
            File.Move(temporaryPath, receiptPath, overwrite: true);
        }
    }
}
