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
using Etherna.SwarmSdk.Exceptions;
using System;
using System.Collections.Generic;
using System.Net.Http;
using Xunit;

namespace Etherna.VideoImporter.Core.Extensions
{
    public class ExceptionExtensionsTest
    {
        // Consts.
        private static readonly EthernaSessionEndedException SessionEndedException =
            new("The session is over, sign in again");

        // Data.
        public static TheoryData<Exception> ExceptionsFromTheEndOfTheSession =>
        [
            SessionEndedException,
            new SwarmChunksNotFoundException([], "chunks not found", SessionEndedException),
            new SwarmChunksNotFoundException(
                [],
                "chunks not found",
                new AggregateException(new HttpRequestException("node unavailable"), SessionEndedException))
        ];

        // Tests.
        [Theory]
        [MemberData(nameof(ExceptionsFromTheEndOfTheSession))]
        public void FindSessionEnded_FindsTheEndOfTheSessionAlsoInTheExceptionsItCauses(Exception exception)
        {
            // Action.
            var result = exception.FindSessionEnded();

            // Assert.
            Assert.Same(SessionEndedException, result);
        }

        [Fact]
        public void FindSessionEnded_IsNullForAnExceptionThatDoesNotComeFromIt()
        {
            // Setup.
            var exception = new SwarmChunksNotFoundException(
                [],
                "chunks not found",
                new AggregateException(new HttpRequestException("node unavailable"), new KeyNotFoundException()));

            // Action.
            var result = exception.FindSessionEnded();

            // Assert.
            Assert.Null(result);
        }
    }
}
