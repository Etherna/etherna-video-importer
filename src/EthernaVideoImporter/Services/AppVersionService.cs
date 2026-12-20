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
using Etherna.VideoImporter.Models.GitHubDto;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    internal sealed class AppVersionService(
        IHttpClientFactory httpClientFactory,
        IIoService ioService,
        TimeProvider timeProvider)
        : IAppVersionService
    {
        // Consts.
        private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(10);
        private const string ReleasesUrl = "https://api.github.com/repos/Etherna/etherna-video-importer/releases";

        // Properties.
        [SuppressMessage("Design", "CA1065:Do not raise exceptions in unexpected locations")]
        public Version CurrentVersion => field ??= new Version(
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ??
            throw new InvalidOperationException("Invalid assembly version"));

        // Methods.
        public async Task<bool> CheckNewVersionAsync(CancellationToken cancellationToken)
        {
            // Get last version from GitHub releases.
            //a timeout shorter than the one of the client: an unreachable GitHub must not hold the command
            using var timeout = new CancellationTokenSource(CheckTimeout, timeProvider);
            using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                timeout.Token,
                cancellationToken);
            try
            {
                using var httpClient = httpClientFactory.CreateClient();
                httpClient.DefaultRequestHeaders.Add("User-Agent", "EthernaImportClient");
                var gitReleaseVersionsDto = await httpClient.GetFromJsonAsync(
                    ReleasesUrl,
                    GitHubJsonSerializerContext.Default.ListGitReleaseVersionDto,
                    checkCancellation.Token);

                if (gitReleaseVersionsDto is null)
                    return false;

                //only the published stable releases, whose tag is a version
                var lastVersion = gitReleaseVersionsDto
                    .Where(git => git is { Draft: false, Prerelease: false })
                    .Select(git => new
                    {
                        Version = Version.TryParse(git.Tag_name.TrimStart('v', 'V'), out var version) ? version : null,
                        Url = git.Html_url
                    })
                    .Where(v => v.Version is not null)
                    .OrderByDescending(v => v.Version)
                    .FirstOrDefault();

                if (lastVersion is null)
                    return false;

                if (lastVersion.Version > CurrentVersion)
                {
                    ioService.WriteLine(
                        $"""
                         A new release is available: {lastVersion.Version}
                         Upgrade now, or check out the release page at:
                           {lastVersion.Url}
                         """, false);
                    return true;
                }

                return false;
            }
#pragma warning disable CA1031
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                var error = ex is OperationCanceledException && timeout.IsCancellationRequested
                    ? $"GitHub didn't answer within {CheckTimeout.TotalSeconds} seconds"
                    : ex.Message;
                ioService.WriteErrorLine(
                    $"""
                     Unable to check last version on GitHub
                     Error: {error}
                     """);
                return false;
            }
        }
    }
}
