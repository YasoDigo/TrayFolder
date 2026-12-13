using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TrayFolder
{
    /// <summary>One tray icon Windows remembers in HKCU\Control Panel\NotifyIconSettings.</summary>
    internal sealed class TrayEntry
    {
        public string Key = "";
        public string ExePath = "";
        public string Tooltip = "";
        public bool Promoted;          // shown on the taskbar (not in the ^ menu)
        public byte[]? IconPng;        // Windows' own snapshot of the icon (PNG), decoded only when drawn
        Image? _icon;
        public Image? Icon
        {
            get
            {
                lock (this)                         // asked for by the window and the worker
                {
                    if (_icon == null && IconPng != null)
                    {
                        try { _icon = Image.FromStream(new MemoryStream(IconPng)); } catch { }
                        IconPng = null;
                    }
                    return _icon;
                }
            }
            set => _icon = value;
        }

        public string ExeStem => Path.GetFileNameWithoutExtension(ExePath);
        public string DisplayName => Tooltip.Length > 0 ? FirstLine(Tooltip)
            : ExeStem.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? Lang.T("Windows icon", "Windows simgesi")   // volume, network, USB… store no name
            : ExeStem;

        static string FirstLine(string s)
        {
            int i = s.IndexOfAny(new[] { '\r', '\n' });
            return (i < 0 ? s : s.Substring(0, i)).Trim();
        }
    }

    internal static class TrayRegistry
    {
        const string KeyPath = @"Control Panel\NotifyIconSettings";

        static readonly object Gate = new();
        static List<TrayEntry>? _last;
        static long _lastAt;

        /// <summary>
        /// Tray icons of programs that are running right now. Several parts ask within the same moment, so
        /// an answer younger than 1.5 s is given again. The list is shared: do not change it.
        /// </summary>
        public static IReadOnlyList<TrayEntry> ReadRunning()
        {
            lock (Gate)
            {
                if (_last == null || Environment.TickCount64 - _lastAt > 1500) { _last = Read(); _lastAt = Environment.TickCount64; }
                return _last;
            }
        }

        static List<TrayEntry> Read()
        {
            var running = RunningPaths();
            var list = new List<TrayEntry>();
            using var root = Registry.CurrentUser.OpenSubKey(KeyPath);
            if (root == null) return list;
            foreach (string name in root.GetSubKeyNames())
            {
                // Windows keeps an entry for every program that ever had a tray icon; an entry's program
                // never changes, so its path is read once and only running programs' entries are opened.
                string? path;
                lock (PathOf)
                    if (!PathOf.TryGetValue(name, out path))
                    {
                        using var pk = root.OpenSubKey(name);
                        PathOf[name] = path = pk == null ? "" : ResolvePath(pk.GetValue("ExecutablePath") as string ?? "");
                    }
                if (path.Length == 0 || !running.Contains(path)) continue;
                using var k = root.OpenSubKey(name);
                if (k == null) continue;
                var e = new TrayEntry
                {
                    Key = name,
                    ExePath = path,
                    Tooltip = k.GetValue("InitialTooltip") as string ?? "",
                    Promoted = k.GetValue("IsPromoted") is int p && p == 1,
                };
                if (k.GetValue("IconSnapshot") is byte[] png && png.Length > 8) e.IconPng = png;
                list.Add(e);
            }
            return list;
        }

        /// <summary>Does Windows still know this tray icon?</summary>
        public static bool Exists(string key)
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath + "\\" + key);
            return k != null;
        }

        /// <summary>Paths are stored with a known-folder GUID in front, e.g. {6D809377-...}\App\app.exe.</summary>
        internal static string ResolvePath(string raw)
        {
            var m = Regex.Match(raw, @"^\{([0-9A-Fa-f\-]{36})\}(.*)$");
            if (!m.Success) return raw;
            string? folder = Native.KnownFolder(new Guid(m.Groups[1].Value));
            return folder == null ? "" : folder + m.Groups[2].Value;
        }

        static readonly Dictionary<string, string> PathOf = new();

        [System.Runtime.InteropServices.DllImport("psapi.dll")] static extern bool EnumProcesses([System.Runtime.InteropServices.Out] uint[] ids, int size, out int needed);

        /// <summary>All running processes. EnumProcesses gives only the ids (Process.GetProcesses also gathers
        /// every thread of every process, which costs far more).</summary>
        public static IEnumerable<uint> ProcessIds()
        {
            var ids = new uint[4096];
            if (!EnumProcesses(ids, ids.Length * 4, out int bytes)) yield break;
            for (int i = 0; i < bytes / 4; i++) if (ids[i] != 0) yield return ids[i];
        }

        static HashSet<string> RunningPaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (uint id in ProcessIds()) if (Native.ProcessPath(id) is string path) set.Add(path);
            return set;
        }
    }
}
