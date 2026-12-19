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

using Etherna.CliHelper.Commands.Models;
using System;

namespace Etherna.VideoImporter.Commands.Evi.Import
{
    internal sealed class JsonCommandArguments : CommandArgumentsBase
    {
        // Consts.
        private const string ListFormatHelp =
            """
              The list is a JSON file with the following structure:

              [
                  {
                      "Id": "myId1",
                      "Title": "First video title",
                      "Description": "My first video description",
                      "Source": "path/to/your/video1.mp4",
                      "ThumbnailFilePath": "path/to/your/optional/thumbnail1.jpg",
                      "OldIds": [
                          "optionalOldId1",
                          "optionalOldId2"
                      ]
                  },
                  {
                      "Id": "myId2",
                      "Title": "Second video title",
                      "Description": "My second video description",
                      "Source": "http://example.com/stream.m3u8",
                      "ThumbnailFilePath": "path/to/your/optional/thumbnail2.jpg"
                  },
                  {
                      "Id": "myId3",
                      "Title": "Optional title, in place of the YouTube one",
                      "Description": "Optional description, in place of the YouTube one",
                      "Source": "https://www.youtube.com/watch?v=xxxxxxxxxxx",
                      "ThumbnailFilePath": "path/to/your/optional/thumbnail3.jpg"
                  },
                  ...
              ]

              Id field is mandatory, and is needed to trace same video through different executions. Each Id needs to be unique.
              Source field is mandatory too. It is the path, the url or the Swarm address (bzz://REFERENCE[/PATH]) of a video file, or the url of a YouTube video.
              Title and Description are mandatory with a video file.
              A YouTube video is imported with its subtitles. It keeps its YouTube title, description and thumbnail where the list doesn't give them.

            """;

        // Arguments.
        public CommandArgument<string> ListUri { get; } = new("LIST_URI", "Path or url of the json list of the videos to import");

        // Protected methods.
        /// <summary>
        /// The help of the list goes on with its format, under a header of its own
        /// </summary>
        protected override void AppendHelp(HelpBuilder help)
        {
            ArgumentNullException.ThrowIfNull(help);

            base.AppendHelp(help);
            help.AppendHeader("Json list format:").AppendLine();
            help.AppendLine(ListFormatHelp);
        }
    }
}
