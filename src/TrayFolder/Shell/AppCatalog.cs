using System.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace TrayFolder
{
    internal sealed class AppInfo
    {
        public string Name = "";
        public string Target = "";      // shell:AppsFolder\<parsing name> or a file path
        public string? Exe;             // resolved exe for desktop apps
        public string? Aumid;           // the parsing name (AppUserModelID for Store apps)
    }

    /// <summary>The Start menu's app list (shell:AppsFolder), app icons, and launching.</summary>
    internal static class AppCatalog
    {
        public static List<AppInfo> List()
        {
            var list = new List<AppInfo>();
            try
            {
                Type? t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) return list;
                dynamic shell = Activator.CreateInstance(t)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic it in folder.Items())
                {
                    string name = it.Name;
                    string parsing = it.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(parsing)) continue;
                    if (name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("Kaldır")) continue;
                    var a = new AppInfo { Name = name, Target = @"shell:AppsFolder\" + parsing, Aumid = parsing };
                    string resolved = TrayRegistry.ResolvePath(parsing);
                    if (resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) a.Exe = resolved;
                    list.Add(a);
                }
            }
            catch (Exception ex) { Log.Write("app list failed: " + ex.Message); }
            list.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static volatile List<AppInfo>? _cache;

        /// <summary>The list as far as it is read (empty before the first read).</summary>
        public static IReadOnlyList<AppInfo> Known => _cache ?? (IReadOnlyList<AppInfo>)Array.Empty<AppInfo>();

        static DateTime _cacheAt;
        static Task<List<AppInfo>>? _loading;
        static readonly object Gate = new();

        /// <summary>
        /// The app list. Reading AppsFolder takes about a second, so it is read on a background thread:
        /// a known list is returned at once (and refreshed in the background when it is old).
        /// </summary>
        public static Task<List<AppInfo>> LoadAsync()
        {
            lock (Gate)
            {
                var known = _cache;
                bool old = known == null || (DateTime.Now - _cacheAt).TotalMinutes > 2;
                if (old && _loading == null)
                {
                    var tcs = new TaskCompletionSource<List<AppInfo>>();
                    var t = new System.Threading.Thread(() =>
                    {
                        var sw = Stopwatch.StartNew();
                        var l = List();
                        Log.Write($"app list: {l.Count} apps in {sw.ElapsedMilliseconds} ms");
                        lock (Gate) { _cache = l; _cacheAt = DateTime.Now; _loading = null; }
                        tcs.SetResult(l);
                    }) { IsBackground = true, Name = "apps" };
                    t.SetApartmentState(System.Threading.ApartmentState.STA);
                    t.Start();
                    _loading = tcs.Task;
                }
                return known != null ? Task.FromResult(known) : _loading!;
            }
        }

        /// <summary>
        /// Where to take a program's icon from. A Store app's exe ("…\WindowsApps\…\WhatsApp.Root.exe")
        /// has no icon of its own (the shell shows a blank window), so its Start menu entry is used.
        /// Null while the app list is not read yet.
        /// </summary>
        public static string? IconSourceFor(string exe)
        {
            if (!exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return exe;
            if (PackageDir(exe) != null) return exe;   // its logo is read from the package (StoreLogo)
            return _cache?.Find(a => a.Aumid != null && Notifications.SamePackage(a.Aumid, exe))?.Target;
        }

        /// <summary>"…\WindowsApps\Pkg_1.2_x64__pub\sub\app.exe" → "…\WindowsApps\Pkg_1.2_x64__pub".</summary>
        static string? PackageDir(string path)
        {
            int i = path.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int start = i + 13, end = path.IndexOf('\\', start);
            string dir = end < 0 ? path : path.Substring(0, end);
            return File.Exists(Path.Combine(dir, "AppxManifest.xml")) ? dir : null;
        }

        static readonly Dictionary<string, string?> LogoBase = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// A Store app's list logo without its tile plate: Square44x44Logo from the manifest, the
        /// "targetsize-N_altform-unplated" file closest above px (the file Windows uses on the taskbar).
        /// </summary>
        static Bitmap? StoreLogo(string target, int px)
        {
            try
            {
                string? dir = null;
                if (target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
                {
                    // "Pkg_pub!App" → the installed folder of that package family.
                    string aumid = target.Substring(17);
                    int bang = aumid.IndexOf('!');
                    if (bang < 0) return null;
                    string family = aumid.Substring(0, bang);
                    int us = family.LastIndexOf('_');
                    if (us <= 0) return null;
                    // WindowsApps cannot be listed without admin rights; ask the package manager instead.
                    dir = new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty, family)
                              .Select(p => { try { return p.InstalledLocation.Path; } catch { return null; } })
                              .FirstOrDefault(p => p != null);
                }
                else dir = PackageDir(target);
                if (dir == null) { Log.Write("store logo: no package folder for " + target); return null; }

                string? logo;
                lock (LogoBase)
                    if (!LogoBase.TryGetValue(dir, out logo))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(dir, "AppxManifest.xml")), "Square44x44Logo=\"([^\"]+)\"");
                        LogoBase[dir] = logo = m.Success ? m.Groups[1].Value : null;
                    }
                if (logo == null) { Log.Write("store logo: no Square44x44Logo in " + dir); return null; }
                string folder = Path.Combine(dir, Path.GetDirectoryName(logo) ?? "");
                string stem = Path.GetFileNameWithoutExtension(logo), ext = Path.GetExtension(logo);
                var best = Directory.EnumerateFiles(folder, stem + ".targetsize-*" + ext)
                    .Select(f => (f, m: System.Text.RegularExpressions.Regex.Match(Path.GetFileName(f), @"targetsize-(\d+)(_altform-(lightunplated|unplated))?" + System.Text.RegularExpressions.Regex.Escape(ext) + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    .Where(x => x.m.Success && x.m.Groups[3].Value.Equals("unplated", StringComparison.OrdinalIgnoreCase))
                    .Select(x => (x.f, size: int.Parse(x.m.Groups[1].Value)))
                    .OrderBy(x => x.size < px ? 10000 - x.size : x.size)   // smallest at least px, else the largest
                    .FirstOrDefault();
                if (best.f == null) { Log.Write($"store logo: none in {folder} for {stem}{ext}"); return null; }
                using var img = Image.FromFile(best.f);
                return Theme.Fit(img, px);
            }
            catch (Exception ex) { Log.Write("store logo failed: " + ex.Message); return null; }
        }

        /// <summary>
        /// What to start for a program known only by its running exe (an item added from its tray icon),
        /// so the item stays in the folder after the program is closed. Store app → its app id (files in
        /// WindowsApps cannot be started directly); Squirrel app ("…\app-1.2.3\Element.exe") → the stub
        /// one folder up, which survives updates; else the exe itself. Null when nothing can be started.
        /// </summary>
        public static string? LaunchTargetFor(string? exe)
        {
            if (string.IsNullOrEmpty(exe)) return null;
            try
            {
                if (exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
                    return _cache?.Find(a => a.Aumid != null && Notifications.SamePackage(a.Aumid, exe))?.Target;
                string? dir = Path.GetDirectoryName(exe);
                if (dir != null && Path.GetFileName(dir).StartsWith("app-", StringComparison.OrdinalIgnoreCase)
                    && Path.GetDirectoryName(dir) is string up && File.Exists(Path.Combine(up, Path.GetFileName(exe))))
                    return Path.Combine(up, Path.GetFileName(exe));
                return File.Exists(exe) ? exe : null;
            }
            catch { return null; }
        }

        /// <summary>Display name for a launch target (never waits for the app list).</summary>
        public static string NameOf(string target, string? title = null)
        {
            if (!string.IsNullOrEmpty(title)) return title;
            if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                var known = _cache?.Find(a => a.Target.Equals(target, StringComparison.OrdinalIgnoreCase))?.Name;
                if (known != null) return known;
                // Until the list is read: "…\steam.exe" → "steam", "Ubisoft.UPC.MainProcess" stays as is.
                string last = target.Substring(target.LastIndexOf('\\') + 1);
                return last.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(last) : last;
            }
            return Path.GetFileNameWithoutExtension(target);
        }

        /// <summary>Starts the app; for an app that is already running this normally brings it to the front.</summary>
        public static void Launch(string target)
        {
            try
            {
                if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                    Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
                else
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(target) ?? "" });
            }
            catch (Exception ex) { Log.Write($"launch '{target}' failed: {ex.Message}"); }
        }

        // ------------------------------------------------------------ icons (IShellItemImageFactory)

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        /// <summary>The shell's own icon for the target at exactly px×px (sharp at any DPI).</summary>
        public static Bitmap? Icon(string target, int px)
        {
            // A Store app: its own unplated logo (the shell's Start menu icon sits on a coloured tile).
            if (target.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) || target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            {
                var logo = StoreLogo(target, px);
                if (logo != null) return logo;
                if (!target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                    target = IconSourceFor(target) ?? target;
            }
            try
            {
                SHCreateItemFromParsingName(target, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var f);
                // SIIGBF_ICONONLY (0x4) | SIIGBF_BIGGERSIZEOK (0x1)
                if (f.GetImage(new SIZE { cx = px, cy = px }, 0x4 | 0x1, out IntPtr hbm) != 0 || hbm == IntPtr.Zero) return null;
                try { return FromHBitmap(hbm, px); }
                finally { DeleteObject(hbm); Marshal.ReleaseComObject(f); }
            }
            catch { return null; }
        }

        /// <summary>HBITMAP with alpha → Bitmap (Image.FromHbitmap drops the alpha channel).</summary>
        static Bitmap FromHBitmap(IntPtr hbm, int px)
        {
            using var src = Image.FromHbitmap(hbm);
            var rect = new Rectangle(0, 0, src.Width, src.Height);
            Bitmap bmpData;
            // Copy raw bits including alpha.
            var dib = new DIBSECTION();
            if (GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), ref dib) != 0 && dib.dsBm.bmBits != IntPtr.Zero && dib.dsBm.bmBitsPixel == 32)
            {
                int stride = dib.dsBm.bmWidthBytes;
                var bits = new byte[stride * src.Height];
                for (int y = 0; y < src.Height; y++)
                {
                    // DIB sections are bottom-up when height is positive.
                    int srcRow = dib.dsBmih.biHeight > 0 ? src.Height - 1 - y : y;
                    Marshal.Copy(dib.dsBm.bmBits + srcRow * stride, bits, y * stride, stride);
                }
                // The shell hands icons over with straight alpha (a half-transparent edge pixel keeps its
                // full colour); thumbnails can be premultiplied. Reading straight alpha as premultiplied
                // blows the edge colours up (bright, jagged outlines), so look: a colour above its alpha
                // only exists in straight alpha.
                bool straight = false;
                for (int i = 0; i < bits.Length && !straight; i += 4)
                    straight = bits[i] > bits[i + 3] || bits[i + 1] > bits[i + 3] || bits[i + 2] > bits[i + 3];
                var fmt = straight ? PixelFormat.Format32bppArgb : PixelFormat.Format32bppPArgb;
                bmpData = new Bitmap(src.Width, src.Height, fmt);
                var d = bmpData.LockBits(rect, ImageLockMode.WriteOnly, fmt);
                for (int y = 0; y < src.Height; y++)
                    Marshal.Copy(bits, y * stride, d.Scan0 + y * d.Stride, Math.Min(stride, d.Stride));
                bmpData.UnlockBits(d);
            }
            else
            {
                bmpData = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(bmpData);
                g.DrawImage(src, rect);
            }
            if (bmpData.Width == px) return bmpData;
            var fit = Theme.Fit(bmpData, px);
            bmpData.Dispose();
            return fit;
        }

        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref DIBSECTION obj);
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [StructLayout(LayoutKind.Sequential)]
        struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint f0, f1, f2; public IntPtr dshSection; public int dsOffset; }
    }
}
