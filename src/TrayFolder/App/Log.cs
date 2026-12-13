using System;
using System.Collections.Generic;
using System.IO;

namespace TrayFolder
{
    internal static class Log
    {
        static readonly object Gate = new();
        public static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "log.txt");

        static readonly HashSet<string> Once = new();

        /// <summary>Writes the message the first time this key is seen (for things found again on every look).</summary>
        public static void WriteOnce(string key, string msg)
        {
            lock (Once) if (!Once.Add(key)) return;
            Write(msg);
        }

        public static void Write(string msg)
        {
            lock (Gate)
            {
                try
                {
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                    File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} {msg}{Environment.NewLine}");
                }
                catch { }
            }
        }
    }
}
