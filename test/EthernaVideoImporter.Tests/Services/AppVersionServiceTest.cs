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
using Microsoft.Extensions.Time.Testing;
using Moq;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Etherna.VideoImporter.Services
{
    public class AppVersionServiceTest
    {
        // Fields.
        private readonly Mock<IHttpClientFactory> httpClientFactoryMock = new();
        private readonly Mock<IIoService> ioServiceMock = new();
        private readonly List<HttpRequestMessage> requests = [];

        // Tests.
        [Fact]
        public async Task CheckNewVersionAsync_AsksGitHubTheReleasesOfTheRepository()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse(BuildRelease("v0.0.1")));

            // Action.
            await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            var request = Assert.Single(requests);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(
                "https://api.github.com/repos/Etherna/etherna-video-importer/releases",
                request.RequestUri!.ToString());
            Assert.NotEmpty(request.Headers.UserAgent); //GitHub refuses the requests without it
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task CheckNewVersionAsync_DoesNotReportADraftOrAPrerelease(bool draft, bool prerelease)
        {
            // Setup.
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse(
                BuildRelease("v999.0.0", draft, prerelease),
                BuildRelease("v0.0.1")));

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            VerifyNoNewReleaseReported();
        }

        [Fact]
        public async Task CheckNewVersionAsync_GivesUpWhenGitHubDoesNotAnswerInTime()
        {
            // Setup.
            var timeProvider = new FakeTimeProvider();
            var appVersionService = BuildAppVersionService(
                async (_, cancellationToken) =>
                {
                    timeProvider.Advance(TimeSpan.FromSeconds(10));
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    throw new InvalidOperationException("The request is not canceled");
                },
                timeProvider);

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(It.Is<string>(e =>
                    e.Contains("Unable to check last version on GitHub") &&
                    e.Contains("Error: GitHub didn't answer within 10 seconds"))),
                Times.Once);
        }

        [Fact]
        public async Task CheckNewVersionAsync_ReportsAFailedRequest()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(
                _ => throw new HttpRequestException("github unreachable"));

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(It.Is<string>(e =>
                    e.Contains("Unable to check last version on GitHub") &&
                    e.Contains("Error: github unreachable"))),
                Times.Once);
        }

        [Fact]
        public async Task CheckNewVersionAsync_ReportsAResponseWithAnErrorStatus()
        {
            // Setup.
            //the answer of GitHub over its rate limit
            var appVersionService = BuildAppVersionService(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(
                    """{"message":"API rate limit exceeded","documentation_url":"https://docs.github.com/rest"}""",
                    Encoding.UTF8,
                    "application/json")
            });

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            ioServiceMock.Verify(
                io => io.WriteErrorLine(It.Is<string>(e =>
                    e.Contains("Unable to check last version on GitHub") &&
                    e.Contains("403"))),
                Times.Once);
        }

        [Fact]
        public async Task CheckNewVersionAsync_ReportsTheLastReleaseWhenItIsNewer()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(
                _ => BuildReleasesResponse(BuildRelease("v0.0.1"), BuildRelease("v999.1.0"), BuildRelease("v999.0.2")));

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.True(result);
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string?>(l =>
                    l != null &&
                    l.Contains("A new release is available: 999.1.0") &&
                    l.Contains(BuildReleaseUrl("v999.1.0"))), false),
                Times.Once);
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CheckNewVersionAsync_ReturnsFalseWithNoReleases()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse());

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            VerifyNoNewReleaseReported();
        }

        [Fact]
        public async Task CheckNewVersionAsync_ReturnsFalseWithoutANewerRelease()
        {
            // Setup.
            var currentTag = "v" + GetAssemblyFileVersion();
            var appVersionService = BuildAppVersionService(
                _ => BuildReleasesResponse(BuildRelease("v0.0.1"), BuildRelease(currentTag)));

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.False(result);
            VerifyNoNewReleaseReported();
        }

        [Fact]
        public async Task CheckNewVersionAsync_SkipsTheTagsThatAreNotAVersion()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse(
                BuildRelease("v999.2.0-rc.1"),
                BuildRelease("nightly"),
                BuildRelease("v999.1.0"),
                BuildRelease("v0.0.1")));

            // Action.
            var result = await appVersionService.CheckNewVersionAsync(TestContext.Current.CancellationToken);

            // Assert.
            Assert.True(result);
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string?>(l => l != null && l.Contains("A new release is available: 999.1.0")), false),
                Times.Once);
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task CheckNewVersionAsync_ThrowsWhenTheRunIsCanceled()
        {
            // Setup.
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse(BuildRelease("v999.0.0")));

            // Assert.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => appVersionService.CheckNewVersionAsync(cancellation.Token));
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public void CurrentVersion_IsTheFileVersionOfTheAssembly()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse());

            // Action.
            var result = appVersionService.CurrentVersion;

            // Assert.
            Assert.Equal(GetAssemblyFileVersion(), result);
        }

        [Fact]
        public void CurrentVersion_ReturnsTheSameInstanceAtEveryRead()
        {
            // Setup.
            var appVersionService = BuildAppVersionService(_ => BuildReleasesResponse());

            // Action.
            var firstResult = appVersionService.CurrentVersion;
            var secondResult = appVersionService.CurrentVersion;

            // Assert.
            Assert.Same(firstResult, secondResult);
        }

        // Helpers.
        /// <summary>
        /// Build the service on a client answering from memory, instead of the GitHub api
        /// </summary>
        private AppVersionService BuildAppVersionService(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> buildResponseAsync,
            TimeProvider timeProvider)
        {
            httpClientFactoryMock
                .Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(new StubHttpMessageHandler((request, cancellationToken) =>
                {
                    requests.Add(request);
                    return buildResponseAsync(request, cancellationToken);
                })));

            return new AppVersionService(
                httpClientFactoryMock.Object,
                ioServiceMock.Object,
                timeProvider);
        }

        private AppVersionService BuildAppVersionService(Func<HttpRequestMessage, HttpResponseMessage> buildResponse) =>
            BuildAppVersionService((request, _) => Task.FromResult(buildResponse(request)), TimeProvider.System);

        /// <summary>
        /// A release as the GitHub api lists it, with the only fields the service reads
        /// </summary>
        private static string BuildRelease(string tag, bool draft = false, bool prerelease = false) =>
            $$"""{"tag_name":"{{tag}}","html_url":"{{BuildReleaseUrl(tag)}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}}}""";

        private static HttpResponseMessage BuildReleasesResponse(params string[] releases) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent("[" + string.Join(",", releases) + "]", Encoding.UTF8, "application/json")
            };

        private static string BuildReleaseUrl(string tag) =>
            $"https://github.com/Etherna/etherna-video-importer/releases/tag/{tag}";

        private static Version GetAssemblyFileVersion() =>
            new(typeof(AppVersionService).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version);

        private void VerifyNoNewReleaseReported()
        {
            ioServiceMock.Verify(
                io => io.WriteLine(It.Is<string?>(l => l != null && l.Contains("A new release is available")), false),
                Times.Never);
            ioServiceMock.Verify(io => io.WriteErrorLine(It.IsAny<string>()), Times.Never);
        }
    }
}
