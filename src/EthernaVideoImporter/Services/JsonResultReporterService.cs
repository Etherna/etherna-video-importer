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
using Etherna.VideoImporter.Models.Domain;
using Etherna.VideoImporter.Models.ResultDtos;
using Etherna.VideoImporter.Options;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace Etherna.VideoImporter.Services
{
    /// <summary>
    /// Writes the results as JSON Lines, a line for each result, as soon as it is reported: appended to the file
    /// of the results, which is closed after each line, or written on the standard output as data of the program,
    /// apart from the log.
    /// </summary>
    internal sealed class JsonResultReporterService : IResultReporterService
    {
        // Fields.
        private readonly IIoService ioService;
        private readonly JsonResultReporterOptions options;

        // Constructor.
        public JsonResultReporterService(
            IIoService ioService,
            IOptions<JsonResultReporterOptions> options)
        {
            ArgumentNullException.ThrowIfNull(ioService);
            ArgumentNullException.ThrowIfNull(options);

            this.ioService = ioService;
            this.options = options.Value;
        }

        // Methods.
        public Task ReportResultAsync(VideoImportResultBase importResult)
        {
            ArgumentNullException.ThrowIfNull(importResult);

            return options.OutputFilePath is null ?
                Task.CompletedTask :
                WriteResultAsync(new VideoResultDto(importResult));
        }

        public Task ReportResultAsync(VideoRemovalResult removalResult)
        {
            ArgumentNullException.ThrowIfNull(removalResult);

            return options.OutputFilePath is null ?
                Task.CompletedTask :
                WriteResultAsync(new VideoResultDto(removalResult));
        }

        /// <summary>
        /// Create the file of the results, or empty it: it keeps the results of this run alone, also when the
        /// run ends before its first result
        /// </summary>
        public Task StartReportAsync() =>
            options.OutputFilePath is null or JsonResultReporterOptions.StandardOutputPath ?
                Task.CompletedTask :
                File.WriteAllTextAsync(options.OutputFilePath, "");

        // Helpers.
        private Task WriteResultAsync(VideoResultDto result)
        {
            var line = JsonSerializer.Serialize(result, VideoResultJsonSerializerContext.Default.VideoResultDto);

            if (options.OutputFilePath == JsonResultReporterOptions.StandardOutputPath)
            {
                ioService.WriteDataLine(line);
                return Task.CompletedTask;
            }

            return File.AppendAllTextAsync(options.OutputFilePath!, line + "\n");
        }
    }
}
