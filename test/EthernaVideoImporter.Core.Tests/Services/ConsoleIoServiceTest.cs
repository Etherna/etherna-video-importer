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

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Etherna.VideoImporter.Core.Services
{
    [Collection(ConsoleCollection.Name)]
    public sealed partial class ConsoleIoServiceTest : IDisposable
    {
        // Consts.
        [GeneratedRegex(@"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}\] ")]
        private static partial Regex TimeStampPrefixRegex();

        // Fields.
        private readonly StringWriter error = new() { NewLine = "\n" };
        private readonly ConsoleIoService ioService = new();
        private readonly TextWriter originalError = Console.Error;
        private readonly TextReader originalIn = Console.In;
        private readonly TextWriter originalOut = Console.Out;
        private readonly StringWriter output = new() { NewLine = "\n" };

        // Constructor and dispose.
        public ConsoleIoServiceTest()
        {
            Console.SetOut(output);
            Console.SetError(error);
        }

        public void Dispose()
        {
            Console.SetIn(originalIn);
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            output.Dispose();
            error.Dispose();
        }

        // Tests.
        [Fact]
        public void CancelKeyPress_AddsAndRemovesTheHandler()
        {
            // Setup.
            ConsoleCancelEventHandler handler = (_, _) => { };

            // Action.
            var exception = Record.Exception(() =>
            {
                ioService.CancelKeyPress += handler;
                ioService.CancelKeyPress -= handler;
            });

            // Assert.
            Assert.Null(exception);
        }

        [Fact]
        public void PrintException_ThrowsWithANullException()
        {
            // Assert.
            Assert.Throws<ArgumentNullException>(() => ioService.PrintException(null!));
        }

        [Fact]
        public void PrintException_WritesTypeAndMessageWithoutTimeStamp()
        {
            // Action.
            ioService.PrintException(new InvalidOperationException("something went wrong"));

            // Assert.
            //an exception follows the error it explains, on the standard error
            Assert.Equal("InvalidOperationException: something went wrong\n", error.ToString());
            Assert.Equal("", output.ToString());
        }

        [Fact]
        public void PrintTimeStamp_WritesTheUtcTimeStampWithoutNewLine()
        {
            // Setup.
            var before = DateTime.UtcNow;

            // Action.
            ioService.PrintTimeStamp();

            // Assert.
            var written = output.ToString();
            Assert.Matches(TimeStampPrefixRegex(), written);
            Assert.Equal(26, written.Length);

            var timeStamp = DateTime.ParseExact(
                written[1..24],
                "yyyy-MM-dd HH:mm:ss.fff",
                System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(timeStamp, before.AddMilliseconds(-1), DateTime.UtcNow);
        }

        [Fact]
        public void ReadLine_ReadsALineFromTheConsoleInput()
        {
            // Setup.
            using var input = new StringReader("first line\nsecond line\n");
            Console.SetIn(input);

            // Action.
            var firstLine = ioService.ReadLine();
            var secondLine = ioService.ReadLine();
            var endOfInput = ioService.ReadLine();

            // Assert.
            Assert.Equal("first line", firstLine);
            Assert.Equal("second line", secondLine);
            Assert.Null(endOfInput);
        }

        [Fact]
        public void Write_WritesTheValueAsItIs()
        {
            // Action.
            ioService.Write("no new line");
            ioService.Write(null);

            // Assert.
            Assert.Equal("no new line", output.ToString());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WriteLine_WritesAnEmptyLineWithoutValue(bool addTimeStamp)
        {
            // Action.
            ioService.WriteLine(null, addTimeStamp);

            // Assert.
            var written = output.ToString();
            if (addTimeStamp)
            {
                Assert.Matches(TimeStampPrefixRegex(), written);
                Assert.Equal("\n", TimeStampPrefixRegex().Replace(written, ""));
            }
            else
                Assert.Equal("\n", written);
        }

        [Fact]
        public void WriteLines_AddTheTimeStampByDefault()
        {
            // Action.
            ioService.WriteErrorLine("error");
            ioService.WriteLine("message");
            ioService.WriteSuccessLine("success");

            // Assert.
            //the errors are written on the standard error: a redirected output carries no error
            var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var errorLines = error.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.All(lines, line => Assert.Matches(TimeStampPrefixRegex(), line));
            Assert.All(errorLines, line => Assert.Matches(TimeStampPrefixRegex(), line));
            Assert.Equal(
                ["message", "success"],
                Array.ConvertAll(lines, line => TimeStampPrefixRegex().Replace(line, "")));
            Assert.Equal(
                ["error"],
                Array.ConvertAll(errorLines, line => TimeStampPrefixRegex().Replace(line, "")));
        }

        [Fact]
        public void WriteLines_OfTheCommandsHaveNoTimeStamp()
        {
            // Setup.
            //the commands, their help and the mistakes in the args go through the io service of CliHelper
            CliHelper.Services.IIoService commandsIoService = ioService;

            // Action.
            commandsIoService.WriteErrorLine("mistake");
            commandsIoService.WriteLine("help");
            commandsIoService.WriteLine();

            // Assert.
            Assert.Equal("help\n\n", output.ToString());
            Assert.Equal("mistake\n", error.ToString());
        }

        [Fact]
        public void WriteLines_WriteOnlyTheValueWithoutTimeStamp()
        {
            // Action.
            ioService.WriteErrorLine("error", false);
            ioService.WriteLine("message", false);
            ioService.WriteSuccessLine("success", false);

            // Assert.
            Assert.Equal("message\nsuccess\n", output.ToString());
            Assert.Equal("error\n", error.ToString());
        }

        [Fact]
        public void Writes_WriteTheValueWithoutNewLineNorTimeStamp()
        {
            // Action.
            ioService.WriteError("error");
            ioService.Write("|");
            ioService.WriteSuccess("success");

            // Assert.
            Assert.Equal("|success", output.ToString());
            Assert.Equal("error", error.ToString());
        }
    }
}
