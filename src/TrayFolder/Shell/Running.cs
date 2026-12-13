using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TrayFolder
{
    /// <summary>
    /// Which programs the user would call "open": one with a tray icon (checked by the caller) or with
    /// a window on screen (minimized counts). Background helpers with no window (EA's service, updaters)
    /// do not count.
    /// </summary>
    internal static class Running
    {
        static HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
        static long _at;

        [DllImport("user32.dll")] static extern bool EnumWindows(Native.EnumWindowsProc proc, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
        const uint GW_OWNER = 4;
        const int DWMWA_CLOAKED = 14;

        static bool IsMain(IntPtr h) =>
            Native.IsWindowVisible(h) && GetWindow(h, GW_OWNER) == IntPtr.Zero && GetWindowTextLength(h) > 0
            // Suspended Store apps and other virtual-desktop tricks keep "visible" but cloaked windows.
            && !(DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0);

        /// <summary>Exe paths of processes that own a visible top-level window (cached for a second).</summary>
        public static HashSet<string> WindowPaths()
        {
            if (Environment.TickCount64 - _at < 1000) return _paths;
            var pids = new HashSet<uint>();
            EnumWindows((h, _) =>
            {
                if (!IsMain(h)) return true;
                Native.GetWindowThreadProcessId(h, out uint pid);
                if (pid != 0) pids.Add(pid);
                return true;
            }, IntPtr.Zero);
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pid in pids)
                if (Native.ProcessPath(pid) is string p) set.Add(p);
            _paths = set;
            _at = Environment.TickCount64;
            return set;
        }

        /// <summary>
        /// Open = its tray icon was seen, it has a window, or it is running and Windows lists a tray icon
        /// for it. The last one does not depend on our reading of the taskbar or ^ (an icon the user just
        /// dragged between them is not seen anywhere until the next read), and it leaves out window-less
        /// helpers that never show a tray icon (services, updaters).
        /// </summary>
        public static bool IsOpen(PanelItem p)
        {
            if (p.Tray != null || Matches(p, WindowPaths())) return true;
            foreach (var run in TrayPaths()) if (Score(p.Exe, p.App, run) == 3) return true;
            return false;
        }

        static HashSet<string> _tray = new(StringComparer.OrdinalIgnoreCase);
        static long _trayAt = -100_000;

        /// <summary>Exe paths of running programs that have a tray icon registered with Windows (cached 2 s).</summary>
        public static HashSet<string> TrayPaths()
        {
            if (Environment.TickCount64 - _trayAt < 2000) return _tray;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var e in TrayRegistry.ReadRunning()) if (e.ExePath.Length > 0) set.Add(e.ExePath); } catch { }
            _tray = set;
            _trayAt = Environment.TickCount64;
            return set;
        }

        /// <summary>A running process of this exe, or null.</summary>
        public static uint? PidOf(string exe)
        {
            foreach (uint pid in TrayRegistry.ProcessIds())
                if (string.Equals(Native.ProcessPath(pid), exe, StringComparison.OrdinalIgnoreCase)) return pid;
            return null;
        }

        /// <summary>The program's main window (titled, on the taskbar, minimized counts), or zero.</summary>
        public static IntPtr WindowOf(string exe)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                if (!IsMain(h) || (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if (!string.Equals(Native.ExeOf(h), exe, StringComparison.OrdinalIgnoreCase)) return true;
                found = h;                                     // the topmost one comes first
                return false;
            }, IntPtr.Zero);
            return found;
        }

        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        public static void BringToFront(IntPtr window)
        {
            if (IsIconic(window)) Native.ShowWindow(window, 9 /* SW_RESTORE */);
            Native.SetForegroundWindow(window);
        }

        /// <summary>Does one of these running exe paths belong to the item?</summary>
        internal static bool Matches(PanelItem p, IEnumerable<string> paths)
        {
            foreach (var run in paths) if (Score(p.Exe, p.App, run) > 0) return true;
            return false;
        }

        /// <summary>
        /// How surely a running exe belongs to an item that is known by its exe and/or launch target:
        /// 3 = the same program (path, version-free key, Store package), 2 = its app id names the exe
        /// ("ElectronicArts.EADesktop" ↔ EADesktop.exe), 1 = it lives in the item's own folder and is by the
        /// same maker (a launcher that starts the real program from a sub folder, Squirrel's "app-1.2.3"),
        /// 0 = no. A program of somebody else down there (Wallpaper Engine in Steam's library) is not it.
        /// Also used to find an item's tray icon, so it works however the item was added.
        /// </summary>
        internal static int Score(string? exe, string? app, string? run)
        {
            if (string.IsNullOrEmpty(run)) return 0;
            string? target = app;
            if (target != null && target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase)) target = target.Substring(17);
            if (target != null && target.StartsWith("{")) target = TrayRegistry.ResolvePath(target);
            string? targetPath = target != null && target.Contains('\\') ? target : null;   // a file, not an app id
            string? aumid = target != null && targetPath == null ? target : null;
            if (targetPath != null && targetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) targetPath = Shortcut.Target(targetPath) ?? targetPath;

            string key = Catalog.AppKey(run);
            foreach (var f in new[] { exe, targetPath })
                if (f != null && (run.Equals(f, StringComparison.OrdinalIgnoreCase) || Catalog.AppKey(f) == key)) return 3;
            if (aumid != null && Notifications.SamePackage(aumid, run)) return 3;                   // Store app (Xbox)
            if (aumid != null)
            {
                string stem = Path.GetFileNameWithoutExtension(run);
                if (stem.Length >= 5)
                    foreach (var part in aumid.Split('.', '!', '_'))
                        if (part.Equals(stem, StringComparison.OrdinalIgnoreCase)) return 2;
            }
            foreach (var f in new[] { exe, targetPath })
                if (f != null && Path.GetDirectoryName(f) is string d && Deep(d) && run.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                    && SameMaker(f, run)) return 1;
            return 0;
        }

        /// <summary>
        /// Two programs of one folder tree belong together: same file name, or the same company in the file
        /// details. Where a file does not say, only a neighbour in the very same folder counts.
        /// </summary>
        static bool SameMaker(string own, string run)
        {
            if (Path.GetFileName(own).Equals(Path.GetFileName(run), StringComparison.OrdinalIgnoreCase)) return true;
            string a = Maker(own), b = Maker(run);
            if (a.Length > 0 && b.Length > 0) return a == b;
            return string.Equals(Path.GetDirectoryName(own), Path.GetDirectoryName(run), StringComparison.OrdinalIgnoreCase);
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Makers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>First word of the company name ("Rockstar Games" and "Rockstar Games, Inc." are one); "" = not stated.</summary>
        static string Maker(string exe) => Makers.GetOrAdd(exe, f =>
        {
            try { return Catalog.FirstWord(CompanyOf(f) ?? ""); } catch { return ""; }
        });

        /// <summary>Replaced by the tests.</summary>
        internal static Func<string, string?> CompanyOf = f => System.Diagnostics.FileVersionInfo.GetVersionInfo(f).CompanyName;

        /// <summary>A program's own folder, not a shared root like "C:\Program Files" or "…\WindowsApps".</summary>
        static bool Deep(string dir)
        {
            string d = dir.TrimEnd('\\');
            if (d.Split('\\').Length < 3) return false;
            string name = Path.GetFileName(d);
            return !(name.Equals("Program Files", StringComparison.OrdinalIgnoreCase) || name.Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase)
                     || name.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase) || name.Equals("Programs", StringComparison.OrdinalIgnoreCase)
                     || name.Equals("Local", StringComparison.OrdinalIgnoreCase) || name.Equals("Roaming", StringComparison.OrdinalIgnoreCase)
                     || name.Equals("System32", StringComparison.OrdinalIgnoreCase) || name.Equals("Windows", StringComparison.OrdinalIgnoreCase));
        }
    }
}
