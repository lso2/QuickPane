// TextFile.cs
// Purpose: writes a small file as a whole: the contents go into a new file, which then takes the old one's place.
// Reason: a crash or a full disk during the write leaves the old file intact.
// Defines: TextFile.
// Doc: docs/notes/QuickPane/Services/TextFile.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace QuickPane.Services
{
    internal static class TextFile
    {
        private const int Tries = 5;

        public static void Replace(string file, IEnumerable<string> lines)
        {
            var text = new StringBuilder();
            foreach (var line in lines) text.AppendLine(line);
            Replace(file, new UTF8Encoding(false).GetBytes(text.ToString()));
        }

        /// <summary>A backup or antivirus program can have the file open for a moment, and the write is tried again
        /// for up to a second. Throws after that.</summary>
        public static void Replace(string file, byte[] contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var tmp = file + ".tmp";
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.WriteAllBytes(tmp, contents);
                    if (File.Exists(file)) File.Replace(tmp, file, null);
                    else File.Move(tmp, file);
                    return;
                }
                catch (Exception ex) when (attempt < Tries && (ex is IOException || ex is UnauthorizedAccessException))
                {
                    Thread.Sleep(100 * attempt);
                }
            }
        }
    }
}
