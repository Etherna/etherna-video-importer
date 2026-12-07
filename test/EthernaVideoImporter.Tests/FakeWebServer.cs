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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Moq;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// A web server on the loopback interface, serving the files of a local directory. FFmpeg and FFprobe read
    /// a url by themselves, so what they read can't be served from memory to a client of the tests
    /// </summary>
    internal sealed class FakeWebServer : IDisposable
    {
        // Fields.
        private readonly WebApplication application;
        private readonly TempDirectory tempDirectory = new();

        // Constructor and dispose.
        public FakeWebServer()
        {
            //an empty builder: the server reads no configuration, and logs nowhere
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
            {
                WebRootPath = tempDirectory.DirPath
            });
            builder.WebHost
                .UseKestrelCore()
                .ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0)); //on a free port

            application = builder.Build();
            application.UseStaticFiles(new StaticFileOptions { ServeUnknownFileTypes = true });
            application.Start();

            BaseUrl = application.Urls.Single() + '/';
        }

        public void Dispose()
        {
            ((IDisposable)application).Dispose();
            tempDirectory.Dispose();
        }

        // Properties.
        /// <summary>The url of the served directory, with its trailing slash</summary>
        public string BaseUrl { get; }

        /// <summary>The path of the served directory</summary>
        public string DirPath => tempDirectory.DirPath;

        // Methods.
        /// <summary>
        /// Build a provider of files that reads the local ones, and the online ones with real http clients
        /// </summary>
        public static IUFileProvider BuildUFileProvider()
        {
            var httpClientFactoryMock = new Mock<IHttpClientFactory>();
            httpClientFactoryMock
                .Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient());
            return new UFileProvider(httpClientFactoryMock.Object);
        }
    }
}
