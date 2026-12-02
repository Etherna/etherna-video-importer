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
using System.Globalization;

namespace Etherna.VideoImporter.Core.Services
{
    /// <summary>
    /// The io service on the system console. It is the one of CliHelper, which writes the output on the standard
    /// output and the errors on the standard error, with the lines of the import, which have a time stamp
    /// </summary>
    public class ConsoleIoService : CliHelper.Services.ConsoleIoService, IIoService
    {
        // Consts.
        private const ConsoleColor SuccessForegroundColor = ConsoleColor.DarkGreen;
        
        // Events.
        public event ConsoleCancelEventHandler? CancelKeyPress 
        {
            add => Console.CancelKeyPress += value;
            remove => Console.CancelKeyPress -= value;
        }

        // Properties.
        public int BufferWidth => Console.BufferWidth;
        public int CursorTop
        {
            get => Console.CursorTop;
            set => Console.CursorTop = value;
        }

        // Methods.
        public void PrintException(Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);

            //an exception follows the error it explains, on the standard error
            Console.Error.WriteLine($"{exception.GetType().Name}: {exception.Message}");
        }

        public void PrintTimeStamp() => Console.Write($"[{GetTimeStamp()}] ");
        
        public void SetCursorPosition(int left, int top) => Console.SetCursorPosition(left, top);

        public void WriteErrorLine(string value, bool addTimeStamp = true) =>
            base.WriteErrorLine(addTimeStamp ? GetLineWithTimeStamp(value) : value);

        public void WriteLine(string? value = null, bool addTimeStamp = true) =>
            base.WriteLine(addTimeStamp ? GetLineWithTimeStamp(value) : value);
        
        public void WriteSuccess(string value)
        {
            Console.ForegroundColor = SuccessForegroundColor;
            Console.Write(value);
            Console.ResetColor();
        }

        public void WriteSuccessLine(string value, bool addTimeStamp = true)
        {
            Console.ForegroundColor = SuccessForegroundColor;
            Console.WriteLine(addTimeStamp ? GetLineWithTimeStamp(value) : value);
            Console.ResetColor();
        }
        
        // Helpers.
        private static string GetTimeStamp() =>
            DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

        private static string GetLineWithTimeStamp(string? value) =>
            $"[{GetTimeStamp()}] {value ?? ""}";
    }
}