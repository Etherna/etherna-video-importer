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

using Etherna.Authentication.Native;
using System;
using System.Linq;

namespace Etherna.VideoImporter.Core.Extensions
{
    internal static class ExceptionExtensions
    {
        /// <summary>
        /// Find the end of the session of the user in an exception: the exception itself, or one it wraps, also
        /// among the failures of an aggregate, like the failed reads that a chunk not found reports. Once the session
        /// is over no request of the user can succeed, until the user signs in again: a retry can't help
        /// </summary>
        /// <param name="exception">The exception</param>
        /// <returns>The end of the session, or null when the exception doesn't come from it</returns>
        public static EthernaSessionEndedException? FindSessionEnded(this Exception exception) =>
            exception switch
            {
                EthernaSessionEndedException sessionEnded => sessionEnded,
                AggregateException aggregate => aggregate.InnerExceptions
                    .Select(e => e.FindSessionEnded())
                    .FirstOrDefault(e => e is not null),
                _ => exception.InnerException?.FindSessionEnded()
            };
    }
}
