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
using Moq;
using System.Linq;

namespace Etherna.VideoImporter.Core
{
    internal static class IoServiceMockExtensions
    {
        /// <summary>
        /// Get the data written on a mocked io service, apart from its log, in the order they were written. A help
        /// is data, written in parts, its headers and names in their colors
        /// </summary>
        public static string GetWrittenData(this Mock ioServiceMock) =>
            string.Concat(ioServiceMock.Invocations
                .Where(i => i.Method.Name == nameof(IIoService.WriteData))
                .Select(i => (string?)i.Arguments[0]));
    }
}
