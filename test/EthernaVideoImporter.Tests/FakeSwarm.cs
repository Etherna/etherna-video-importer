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
using Etherna.Sdk.Users.Gateway.Services;
using Etherna.SwarmSdk;
using Etherna.SwarmSdk.Hashing;
using Etherna.SwarmSdk.Manifest;
using Etherna.SwarmSdk.Models;
using Etherna.SwarmSdk.Services;
using Etherna.SwarmSdk.Stores;
using Moq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// A Swarm node that keeps in a local directory the chunks uploaded to it, and serves chunks and files from
    /// them to a mocked client: what is read back is exactly what was uploaded
    /// </summary>
    public sealed class FakeSwarm : IDisposable
    {
        // Consts.
        /// <summary>
        /// The depth of the batches of the node, which hold no chunk
        /// </summary>
        private const int BatchDepth = 20;
        public static readonly PostageBatchId BoughtBatchId = PostageBatchId.FromString(new string('b', 64));

        // Fields.
        private readonly ChunkService chunkService = new();
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public FakeSwarm()
        {
            ChunkStore = new LocalDirectoryChunkStore(tempDirectory.DirPath);

            // Mock the client reading from the node.
            ClientMock
                .Setup(c => c.GetChunkAsync(
                    It.IsAny<SwarmHash>(),
                    It.IsAny<SwarmChunkBmt>(),
                    It.IsAny<bool?>(),
                    It.IsAny<long?>(),
                    It.IsAny<string?>(),
                    It.IsAny<string?>(),
                    It.IsAny<CancellationToken>()))
                .Returns((
                    SwarmHash hash,
                    SwarmChunkBmt _,
                    bool? _,
                    long? _,
                    string? _,
                    string? _,
                    CancellationToken cancellationToken) => ChunkStore.GetAsync(hash, cancellationToken));
            ClientMock
                .Setup(c => c.GetFileAsync(
                    It.IsAny<SwarmAddress>(),
                    It.IsAny<bool?>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<RedundancyStrategy?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<string?>(),
                    It.IsAny<int?>(),
                    It.IsAny<long?>(),
                    It.IsAny<string?>(),
                    It.IsAny<string?>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (
                    SwarmAddress address,
                    bool? _,
                    RedundancyLevel? _,
                    RedundancyStrategy? _,
                    bool? _,
                    string? _,
                    int? _,
                    long? _,
                    string? _,
                    string? _,
                    CancellationToken _) =>
                {
                    var content = await ReadFileAsync(address);
                    return new FileResponse(BuildHeaders(content.Length), new MemoryStream(content));
                });
            ClientMock
                .Setup(c => c.TryGetFileHeadersAsync(
                    It.IsAny<SwarmAddress>(),
                    It.IsAny<long?>(),
                    It.IsAny<string?>(),
                    It.IsAny<string?>(),
                    It.IsAny<RedundancyLevel?>(),
                    It.IsAny<RedundancyStrategy?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<string?>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (
                    SwarmAddress address,
                    long? _,
                    string? _,
                    string? _,
                    RedundancyLevel? _,
                    RedundancyStrategy? _,
                    bool? _,
                    bool? _,
                    string? _,
                    CancellationToken _) =>
                {
                    if (FileHeadersRequestedAsync is not null)
                        await FileHeadersRequestedAsync();
                    try { return BuildHeaders((await ReadFileAsync(address)).Length); }
                    catch (KeyNotFoundException) { return null; }
                });

            // Mock the gateway service uploading to the node.
            GatewayServiceMock
                .Setup(g => g.BuyPostageBatchAsync(
                    It.IsAny<BzzValue>(),
                    It.IsAny<int>(),
                    It.IsAny<string?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<ulong?>(),
                    It.IsAny<XDaiValue?>(),
                    It.IsAny<Action?>(),
                    It.IsAny<Action<PostageBatchId>?>(),
                    It.IsAny<Action?>(),
                    It.IsAny<Action?>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((BoughtBatchId, EthTxHash.Zero));
            GatewayServiceMock
                .Setup(g => g.ChunksBulkUploadAsync(
                    It.IsAny<SwarmChunk[]>(),
                    It.IsAny<PostageBatchId>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (SwarmChunk[] chunks, PostageBatchId _, CancellationToken cancellationToken) =>
                {
                    foreach (var chunk in chunks)
                    {
                        await ChunkStore.AddAsync(chunk, cancellationToken);
                        UploadedChunkHashes.Add(chunk.Hash);
                    }
                });
            GatewayServiceMock
                .Setup(g => g.GetChainStateAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChainState(1, 1, BzzValue.FromPlurDecimal(24000), BzzValue.FromInt32(0), 12));
            GatewayServiceMock
                .Setup(g => g.GetPostageBatchBucketsAsync(It.IsAny<PostageBatchId>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PostageBucketsStatus(
                    PostageBatch.BucketDepth,
                    PostageBuckets.PostageBatchDepthToMaxCollisions(BatchDepth),
                    new uint[PostageBuckets.BucketsSize],
                    BatchDepth));
        }

        public void Dispose() => tempDirectory.Dispose();

        // Properties.
        public LocalDirectoryChunkStore ChunkStore { get; }
        public Mock<ISwarmClient> ClientMock { get; } = new();

        /// <summary>
        /// What a test does while the node answers the headers of a file
        /// </summary>
        public Func<Task>? FileHeadersRequestedAsync { get; set; }
        public Mock<IGatewayService> GatewayServiceMock { get; } = new();
        public List<SwarmHash> UploadedChunkHashes { get; } = [];

        // Methods.
        /// <summary>
        /// Build a provider of files that reads the local ones, and the Swarm ones from this node
        /// </summary>
        public IUFileProvider BuildUFileProvider() =>
            new UFileProvider(Mock.Of<IHttpClientFactory>()).UseSwarmUFiles(ClientMock.Object);

        /// <summary>
        /// Put the files of a local directory on the node, with their manifest
        /// </summary>
        public async Task<SwarmReference> AddDirectoryAsync(string directoryPath, string? indexFileName = null) =>
            //with the paths that a manifest has on every system: SwarmSdk takes them with the separator of the system
            (await chunkService.UploadDirectoryAsync(
                Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories)
                    .Select(p => Path.GetRelativePath(directoryPath, p).Replace(Path.DirectorySeparatorChar, '/'))
                    .ToArray(),
                path => File.OpenRead(Path.Combine(directoryPath, path)),
                new Hasher(),
                indexFileName,
                chunkStore: ChunkStore)).Reference;

        /// <summary>
        /// Put files on the node, each at the path of its manifest
        /// </summary>
        public async Task<SwarmReference> AddFilesAsync(IReadOnlyDictionary<string, string> contentsByPath) =>
            (await chunkService.UploadDirectoryAsync(
                contentsByPath.Keys.ToArray(),
                path => new MemoryStream(Encoding.UTF8.GetBytes(contentsByPath[path])),
                new Hasher(),
                chunkStore: ChunkStore)).Reference;

        /// <summary>
        /// Put a file on the node, with the manifest that gives it its name
        /// </summary>
        public async Task<SwarmReference> AddFileAsync(byte[] content, string fileName) =>
            (await chunkService.UploadSingleFileAsync(
                content,
                "application/octet-stream",
                fileName,
                new Hasher(),
                chunkStore: ChunkStore)).Reference;

        // Helpers.
        private static SwarmResponseHeaders BuildHeaders(long contentLength) =>
            new([new("Content-Length", [contentLength.ToString(CultureInfo.InvariantCulture)])]);

        private async Task<byte[]> ReadFileAsync(SwarmAddress address)
        {
            //the node holds every chunk: no need to look for their replicas
            await using var stream = await chunkService.GetFileStreamFromAddressAsync(
                address,
                ManifestPathResolver.BrowserResolver,
                ChunkStore,
                RedundancyLevel.None);
            using var content = new MemoryStream();
            await stream.CopyToAsync(content);
            return content.ToArray();
        }
    }
}
