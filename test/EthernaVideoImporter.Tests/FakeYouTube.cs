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

using Etherna.VideoImporter.Utilities;
using Moq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using YoutubeExplode;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// A YouTube answering from memory to the requests of a real <see cref="YoutubeClient"/>, without network
    /// </summary>
    internal sealed class FakeYouTube : HttpMessageHandler
    {
        // Consts.
        public const string ChannelId = "UC0123456789abcdefghijkl";

        // Fields.
        private readonly Dictionary<string, string> channelPages = [];
        private readonly Dictionary<string, string> playerResponses = [];
        private readonly Dictionary<string, string> playlistResponses = [];
        private readonly Dictionary<string, byte[]> resources = [];
        private readonly Dictionary<string, string> watchPages = [];

        // Constructor.
        public FakeYouTube()
        {
            Client = new YoutubeClient(new HttpClient(this));
        }

        // Properties.
        public YoutubeClient Client { get; }
        public List<Uri> RequestedUris { get; } = [];

        // Methods.
        /// <summary>
        /// Add a channel with its uploads, reachable by its id and by the given routes (as "@handle", "c/slug"
        /// or "user/name")
        /// </summary>
        public void AddChannel(string channelId, string title, string[] uploadedVideoIds, params string[] routes)
        {
            var channelPage =
                $"""
                 <html>
                 <head>
                 <meta property="og:url" content="https://www.youtube.com/channel/{channelId}">
                 <meta property="og:title" content="{title}">
                 <meta property="og:image" content="https://yt3.fake/logo=s900">
                 </head>
                 <body></body>
                 </html>
                 """;
            foreach (var route in routes.Append($"channel/{channelId}"))
                channelPages["/" + route] = channelPage;

            //the uploads of a channel are a playlist, whose id derives from the one of the channel
            AddPlaylist("UU" + channelId[2..], $"Uploads from {title}", uploadedVideoIds);
        }

        public void AddPlaylist(string playlistId, string title, string[] videoIds) =>
            playlistResponses[playlistId] = JsonSerializer.Serialize(new
            {
                contents = new
                {
                    twoColumnWatchNextResults = new
                    {
                        playlist = new
                        {
                            playlist = new
                            {
                                contents = videoIds.Select((videoId, i) => new
                                {
                                    playlistPanelVideoRenderer = new
                                    {
                                        lengthSeconds = "10",
                                        longBylineText = new
                                        {
                                            runs = new[]
                                            {
                                                new
                                                {
                                                    navigationEndpoint = new { browseEndpoint = new { browseId = ChannelId } },
                                                    text = "My channel"
                                                }
                                            }
                                        },
                                        navigationEndpoint = new { watchEndpoint = new { index = i } },
                                        title = new { simpleText = $"Video {videoId}" },
                                        videoId
                                    }
                                }),
                                title
                            }
                        }
                    }
                },
                responseContext = new { visitorData = "visitor-data" }
            }, TestData.ReflectionJsonSerializerOptions);

        public void AddUnavailableVideo(string videoId) =>
            watchPages[videoId] = """<html><head></head><body><div id="player"></div></body></html>""";

        /// <summary>
        /// Add a video, with its video only stream when its file is given, and with its audio only stream when
        /// the file of the audio is given too. A caption track has two captions with its text, and none without
        /// </summary>
        public void AddVideo(
            string videoId,
            string title,
            string description,
            string channelTitle,
            int? durationSeconds,
            int thumbnailWidth = 1280,
            int thumbnailHeight = 720,
            string? videoStreamFilePath = null,
            int videoStreamWidth = 640,
            int videoStreamHeight = 360,
            string? audioStreamFilePath = null,
            IEnumerable<(string LanguageCode, string LanguageName, bool IsAutoGenerated, string? Text)>? captionTracks = null)
        {
            var thumbnailUrl = GetThumbnailUrl(videoId);
            var playerResponse = new Dictionary<string, object?>
            {
                ["playabilityStatus"] = new { status = "OK" },
                ["videoDetails"] = new
                {
                    author = channelTitle,
                    channelId = ChannelId,
                    keywords = Array.Empty<string>(),
                    lengthSeconds = durationSeconds?.ToString(CultureInfo.InvariantCulture),
                    shortDescription = description,
                    thumbnail = new
                    {
                        thumbnails = new[] { new { height = thumbnailHeight, url = thumbnailUrl, width = thumbnailWidth } }
                    },
                    title,
                    videoId,
                    viewCount = "42"
                }
            };

            if (videoStreamFilePath is not null)
            {
                var videoStreamUrl = $"https://streams.fake/{videoId}/video";
                resources[videoStreamUrl] = File.ReadAllBytes(videoStreamFilePath);
                List<object> adaptiveFormats =
                [
                    new
                    {
                        bitrate = 1_000_000,
                        contentLength = resources[videoStreamUrl].Length.ToString(CultureInfo.InvariantCulture),
                        fps = 10,
                        height = videoStreamHeight,
                        itag = 134,
                        mimeType = "video/mp4; codecs=\"avc1.4d401e\"",
                        qualityLabel = $"{videoStreamHeight}p",
                        url = videoStreamUrl,
                        width = videoStreamWidth
                    }
                ];

                if (audioStreamFilePath is not null)
                {
                    var audioStreamUrl = $"https://streams.fake/{videoId}/audio";
                    resources[audioStreamUrl] = File.ReadAllBytes(audioStreamFilePath);
                    adaptiveFormats.Add(new
                    {
                        audioSampleRate = "44100",
                        bitrate = 128_000,
                        contentLength = resources[audioStreamUrl].Length.ToString(CultureInfo.InvariantCulture),
                        itag = 140,
                        mimeType = "audio/mp4; codecs=\"mp4a.40.2\"",
                        url = audioStreamUrl
                    });
                }

                playerResponse["streamingData"] = new { adaptiveFormats };
            }

            if (captionTracks is not null)
            {
                List<object> captionTracksData = [];
                foreach (var (languageCode, languageName, isAutoGenerated, text) in captionTracks)
                {
                    var captionTrackUrl = $"https://captions.fake/{videoId}/{languageCode}";
                    resources[captionTrackUrl] = Encoding.UTF8.GetBytes(
                        $"<timedtext format=\"3\"><body>" +
                        (text is null ? "" :
                            $"<p t=\"0\" d=\"800\">{text}</p>" +
                            $"<p t=\"1000\" d=\"800\">{text} again</p>") +
                        $"</body></timedtext>");
                    captionTracksData.Add(new
                    {
                        baseUrl = captionTrackUrl,
                        languageCode,
                        name = new { simpleText = languageName },
                        vssId = (isAutoGenerated ? "a." : ".") + languageCode
                    });
                }

                playerResponse["captions"] = new
                {
                    playerCaptionsTracklistRenderer = new { captionTracks = captionTracksData }
                };
            }

            var playerResponseJson = JsonSerializer.Serialize(playerResponse, TestData.ReflectionJsonSerializerOptions);
            playerResponses[videoId] = playerResponseJson;
            watchPages[videoId] =
                $"""
                 <html>
                 <head>
                 <meta property="og:url" content="https://www.youtube.com/watch?v={videoId}">
                 <meta itemprop="uploadDate" content="2020-01-01T00:00:00+00:00">
                 </head>
                 <body>
                 <div id="player"></div>
                 <script>var ytInitialPlayerResponse = {playerResponseJson};</script>
                 </body>
                 </html>
                 """;
        }

        public void AddResource(string url, byte[] content) => resources[url] = content;

        public IYoutubeDownloader BuildDownloader()
        {
            var youtubeDownloaderMock = new Mock<IYoutubeDownloader>();
            youtubeDownloaderMock.SetupGet(d => d.YoutubeClient).Returns(Client);
            return youtubeDownloaderMock.Object;
        }

        /// <summary>
        /// Build a factory of http clients served by this fake, as the one the application reads thumbnails with
        /// </summary>
        public IHttpClientFactory BuildHttpClientFactory()
        {
            var httpClientFactoryMock = new Mock<IHttpClientFactory>();
            httpClientFactoryMock
                .Setup(f => f.CreateClient(It.IsAny<string>()))
                .Returns(() => new HttpClient(this, disposeHandler: false));
            return httpClientFactoryMock.Object;
        }

        public static string GetThumbnailUrl(string videoId) => $"https://i.ytimg.com/vi/{videoId}/custom.jpg";

        // Protected methods.
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Client.Dispose();
            base.Dispose(disposing);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var requestUri = request.RequestUri!;
            RequestedUris.Add(requestUri);
            var query = HttpUtility.ParseQueryString(requestUri.Query);

            // YouTube pages and apis.
            if (requestUri.Host == "www.youtube.com")
                switch (requestUri.AbsolutePath)
                {
                    case "/sw.js_data":
                        //the visitor data are the 14th value of a nested unstructured blob
                        return BuildResponse(
                            request,
                            ")]}'\n[[null,null,[[[" + string.Concat(Enumerable13Nulls()) + "\"visitor-data\"]]]]]",
                            "application/json");

                    case "/watch":
                        if (query["v"] is { } watchVideoId &&
                            watchPages.TryGetValue(watchVideoId, out var watchPage))
                            return BuildResponse(request, watchPage, "text/html");
                        break;

                    case "/youtubei/v1/browse":
                        //the full data of a playlist are not available: the client falls back to the next ones
                        return BuildResponse(request, "{}", "application/json");

                    case "/youtubei/v1/next":
                        using (var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)))
                        {
                            if (body.RootElement.GetProperty("playlistId").GetString() is { } playlistId &&
                                playlistResponses.TryGetValue(playlistId, out var playlistResponse))
                                return BuildResponse(request, playlistResponse, "application/json");
                        }
                        return BuildResponse(request, "{}", "application/json");

                    case "/youtubei/v1/player":
                        using (var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)))
                        {
                            if (body.RootElement.GetProperty("videoId").GetString() is { } playerVideoId &&
                                playerResponses.TryGetValue(playerVideoId, out var playerResponse))
                                return BuildResponse(request, playerResponse, "application/json");
                        }
                        break;

                    default:
                        if (channelPages.TryGetValue(Uri.UnescapeDataString(requestUri.AbsolutePath), out var channelPage))
                            return BuildResponse(request, channelPage, "text/html");
                        break;
                }

            // Streams and other resources, also by a range of bytes.
            else if (resources.TryGetValue(requestUri.GetLeftPart(UriPartial.Path), out var resource))
            {
                var content = resource;
                if (query["range"] is { } range)
                {
                    var bounds = range.Split('-');
                    var from = (int)Math.Min(long.Parse(bounds[0], CultureInfo.InvariantCulture), resource.Length);
                    var to = (int)Math.Min(long.Parse(bounds[1], CultureInfo.InvariantCulture), resource.Length - 1);
                    content = resource[from..(to + 1)];
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(content),
                    RequestMessage = request
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        }

        // Helpers.
        private static HttpResponseMessage BuildResponse(HttpRequestMessage request, string content, string mediaType) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, mediaType),
                RequestMessage = request
            };

        private static IEnumerable<string> Enumerable13Nulls()
        {
            for (var i = 0; i < 13; i++)
                yield return "null,";
        }
    }
}
