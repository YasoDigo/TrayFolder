using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace TrayFolder
{
    /// <summary>
    /// A double click on a tile: bring the program's window up without ever starting a second copy of it.
    /// </summary>
    internal static class Opener
    {
        public enum How
        {
            /// <summary>It is in the Start menu: starting it there is how Windows itself reopens it (Steam, Epic, Discord show their window).</summary>
            StartMenu,
            /// <summary>It has a window: bring that to the front.</summary>
            Window,
            /// <summary>Neither: click its tray icon, the program knows what to do.</summary>
            Icon,
        }

        /// <param name="target">What to start, for <see cref="How.StartMenu"/>.</param>
        public static How Choose(PanelItem p, out string? target, out IntPtr window)
        {
            window = IntPtr.Zero;
            string? exe = p.Exe ?? p.Tray?.Exe;
            // Not running: start it, whatever kind of item it is.
            if (p.Tray == null && p.App != null) { target = p.App; return How.StartMenu; }
            target = OnlyByCommandLine(exe) ? null : StartMenuTarget(p.App, exe, AppCatalog.Known);
            if (target != null) return How.StartMenu;
            window = exe == null ? IntPtr.Zero : Running.WindowOf(exe);
            return window != IntPtr.Zero ? How.Window : How.Icon;
        }

        /// <summary>
        /// The Start menu entry of a program: the item's own, the one for this exe, or one for another exe
        /// in the same folder (Ubisoft's icon belongs to upc.exe, its entry starts UbisoftConnect.exe).
        /// </summary>
        internal static string? StartMenuTarget(string? app, string? exe, IReadOnlyList<AppInfo> known)
        {
            if (app != null && app.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return app;
            if (string.IsNullOrEmpty(exe)) return null;
            string? dir = Path.GetDirectoryName(exe);
            return known.FirstOrDefault(a => Running.Score(a.Exe, a.Target, exe) == 3)?.Target
                ?? known.FirstOrDefault(a => a.Exe != null && string.Equals(Path.GetDirectoryName(a.Exe), dir, StringComparison.OrdinalIgnoreCase)
                                             && Running.Score(a.Exe, null, exe) == 1)?.Target;
        }

        // ------------------------------------------------------------ programs that are only hosts

        static readonly Dictionary<string, bool> Hosts = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The exe alone is not the program: it was started with a file to run (AutoHotkey with a script,
        /// pythonw with a .py), or it is a part of Windows. Starting the bare exe would do something else.
        /// </summary>
        public static bool OnlyByCommandLine(string? exe)
        {
            if (string.IsNullOrEmpty(exe)) return false;
            lock (Hosts)
            {
                if (Hosts.TryGetValue(exe, out bool host)) return host;
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                host = exe.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase);
                if (!host)
                {
                    if (Running.PidOf(exe) is not uint pid) return false;             // not running: ask again another time
                    host = RunsAFile(CommandLine(pid), exe);
                }
                if (host) Log.Write($"'{Path.GetFileName(exe)}' runs something else (a script or a part of Windows): never started on its own");
                return Hosts[exe] = host;
            }
        }

        /// <summary>One of the arguments is an existing script-like file ("…\AutoHotkey64.exe" "D:\tools\x.ahk").</summary>
        internal static bool RunsAFile(string? commandLine, string exe, Func<string, bool>? exists = null)
        {
            if (string.IsNullOrEmpty(commandLine)) return false;
            exists ??= File.Exists;
            foreach (var arg in Split(commandLine).Skip(1))
            {
                if (arg.Length < 4 || arg[0] == '-' || arg[0] == '/' || !Path.HasExtension(arg)) continue;
                if (string.Equals(arg, exe, StringComparison.OrdinalIgnoreCase)) continue;
                // Relative names are seen from the script's own folder, which we do not know: the ending decides.
                string ext = Path.GetExtension(arg).ToLowerInvariant();
                if (ext is ".ahk" or ".ah2" or ".py" or ".pyw" or ".js" or ".mjs" or ".ps1" or ".jar" or ".vbs" or ".au3" or ".lua" or ".dll") return true;
                if (Path.IsPathRooted(arg) && exists(arg) && ext is not (".json" or ".ini" or ".log" or ".cfg" or ".conf" or ".xml")) return true;
            }
            return false;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string line, out int count);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        static string[] Split(string line)
        {
            IntPtr p = CommandLineToArgvW(line, out int n);
            if (p == IntPtr.Zero) return Array.Empty<string>();
            try { return Enumerable.Range(0, n).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * IntPtr.Size)) ?? "").ToArray(); }
            finally { LocalFree(p); }
        }

        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr buffer, int size, out int needed);

        static string? CommandLine(uint pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);                        // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            IntPtr buf = IntPtr.Zero;
            try
            {
                NtQueryInformationProcess(h, 60 /* ProcessCommandLineInformation */, IntPtr.Zero, 0, out int size);
                if (size <= 0 || size > 1 << 20) return null;
                buf = Marshal.AllocHGlobal(size);
                if (NtQueryInformationProcess(h, 60, buf, size, out _) != 0) return null;
                int bytes = (ushort)Marshal.ReadInt16(buf);                            // UNICODE_STRING: length, maximum, pointer
                return Marshal.PtrToStringUni(Marshal.ReadIntPtr(buf, IntPtr.Size), bytes / 2);
            }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); Native.CloseHandle(h); }
        }
    }
}
