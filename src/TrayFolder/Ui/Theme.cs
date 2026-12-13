using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>One thing shown in a folder, resolved against what is running now.</summary>
    internal sealed class PanelItem
    {
        public string Id = "";          // ItemDef id, or "auto:<tray id>" for automatic hidden icons
        public ItemDef? Def;            // null for automatic items
        public TrayItem? Tray;          // its tray icon, when one exists now
        public string? App;             // launch target
        public string? Exe;
        public string Name = "";        // what we show (custom label or the app's name)
        public int Badge;               // unseen notifications
        public DateTimeOffset BadgeLatest;

        public string? Aumid => App != null && App.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase) ? App.Substring(17) : null;
        public string? LiveName => Tray?.LiveName;
        public TrayEntry? Entry => Tray?.Entry;

        // Shared by every PanelItem: lists are rebuilt often, the icons should not be.
        static readonly Dictionary<(string, int), Bitmap> Cache = new();
        static readonly Dictionary<(string, int), HashSet<Control>> Pending = new();   // who waits for it
        static readonly Dictionary<int, Bitmap> Blank = new();

        string? ExeIcon => Exe != null ? AppCatalog.IconSourceFor(Exe) : null;

        public string? BadgeWhy;        // what the dot means, for the tooltip
        public bool IconChanged;        // the app's live tray icon differs from when it was last opened
        public bool Open;               // the program is running (tray icon or a window on screen)

        // Sharp sources first: the app's own icon comes at any size with clean edges. A live tray
        // picture is only 16 px drawn onto the menu's background (soft edges carry that background),
        // so it is used only when nothing sharper exists; Windows' stored snapshot (stale: Kaspersky's
        // "unsafe" look) comes last.
        string IconKey => Def?.Picture == "file" && Def.PictureData != null ? "own:" + Def.Id + Def.PictureFile + Def.PictureData.GetHashCode()
            : Def?.App != null ? "app:" + Def.App
            : App != null ? "app:" + App
            : ExeIcon != null ? "exe:" + ExeIcon
            : LiveIcons.For(Tray) is LiveIcon li ? "live:" + li.Print
            : Tray?.Entry?.Icon != null ? "tray:" + Tray.Id
            : "name:" + Name;

        /// <summary>
        /// The icon at exactly px×px, prepared once so painting never rescales. Shell icons take
        /// ~25 ms each; with <paramref name="repaint"/> they load on a background thread (a blank
        /// square is returned meanwhile and the control is repainted when the icon is ready).
        /// </summary>
        public Bitmap IconAt(int px, Control? repaint = null)
        {
            // The program's tray icon as it looks right now (status, unread envelope…), when that picture
            // is exactly this size and still current; else the app's own icon below.
            if (LivePicture(px) is LiveIcon li)
            {
                var lk = ("live:" + li.Print, px);
                lock (Cache)
                {
                    if (!Cache.TryGetValue(lk, out var lb))
                    {
                        // Old looks are not needed again: keep the cache from growing over days.
                        var old = Cache.Keys.Where(k => k.Item1.StartsWith("live:")).ToList();
                        if (old.Count > 60) foreach (var k in old) { Cache[k].Dispose(); Cache.Remove(k); }
                        Cache[lk] = lb = Theme.Fit(li.Image, px);
                    }
                    return lb;
                }
            }
            var key = (IconKey, px);
            lock (Cache) if (Cache.TryGetValue(key, out var b)) return b;
            bool slow = Def?.Picture == "file" || Def?.App != null || App != null || ExeIcon != null;
            if (!slow || repaint == null)
            {
                var b = Load(px);
                lock (Cache) Cache[key] = b;
                return b;
            }
            lock (Cache)
            {
                if (Pending.TryGetValue(key, out var waiting)) waiting.Add(repaint);
                else
                {
                    Pending[key] = waiting = new HashSet<Control> { repaint };
                    IconLoader.Enqueue(() =>
                    {
                        Bitmap? b = null;
                        try { b = Load(px); } catch { }
                        Control[] all;
                        lock (Cache) { if (b != null) Cache[key] = b; Pending.Remove(key); all = waiting.ToArray(); }
                        foreach (var c in all)
                            try { if (c.IsHandleCreated && !c.IsDisposed) c.BeginInvoke(c.Invalidate); } catch { }
                    });
                }
                if (!Blank.TryGetValue(px, out var blank)) Blank[px] = blank = new Bitmap(px, px);
                return blank;
            }
        }

        /// <summary>
        /// The live tray picture, if it may stand for the icon: the program runs, the picture has the
        /// panel's pixel size (no rescaling blur), and the user has not been in the program since it was
        /// taken (then it may show news that was read meanwhile).
        /// </summary>
        LiveIcon? LivePicture(int px)
        {
            if (Def?.Picture != null) return null;                        // the user chose another picture
            if (Tray == null || LiveIcons.For(Tray) is not LiveIcon li) return null;
            if (li.Image.Width != px || li.Image.Height != px) return null;
            var used = AppActivity.Front(Exe ?? Tray.Exe);
            if (used != DateTimeOffset.MinValue && used.LocalDateTime > li.At) return null;
            return li;
        }

        /// <summary>Forgets the prepared pictures of this item (they are made again when drawn).</summary>
        public void ForgetPictures()
        {
            string key = IconKey;
            lock (Cache) foreach (var k in Cache.Keys.Where(k => k.Item1 == key).ToList()) Cache.Remove(k);
        }

        Bitmap Load(int px) =>
            // Same order as IconKey.
            (Def?.Picture == "file" ? OwnPicture.Load(Def, px) : null) ??
            (Def?.App != null ? AppCatalog.Icon(Def.App, px) : null)
            ?? (App != null ? AppCatalog.Icon(App, px) : null)
            ?? (ExeIcon != null ? AppCatalog.Icon(ExeIcon, px) : null)
            ?? (LiveIcons.For(Tray) is LiveIcon li ? Theme.Fit(li.Image, px) : null)
            ?? (Tray?.Entry?.Icon is Image ti ? Theme.Fit(ti, px) : null)
            ?? Theme.Letter(Name, px);
    }

    /// <summary>One background STA thread for slow shell work (icons), newest request first.</summary>
    internal static class IconLoader
    {
        static readonly Stack<Action> Work = new();
        static readonly System.Threading.SemaphoreSlim Signal = new(0);

        static IconLoader()
        {
            var t = new System.Threading.Thread(() =>
            {
                while (true)
                {
                    Signal.Wait();
                    Action? a;
                    lock (Work) a = Work.Count > 0 ? Work.Pop() : null;
                    try { a?.Invoke(); } catch { }
                }
            }) { IsBackground = true, Name = "icons" };
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
        }

        public static void Enqueue(Action a)
        {
            lock (Work) Work.Push(a);
            Signal.Release();
        }
    }

    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(44, 44, 44);
        public static readonly Color BgDeep = Color.FromArgb(32, 32, 32);
        public static readonly Color Hover = Color.FromArgb(61, 61, 61);
        public static readonly Color Pressed = Color.FromArgb(52, 52, 52);
        public static readonly Color Line = Color.FromArgb(58, 58, 58);
        public static readonly Color Text = Color.FromArgb(240, 240, 240);
        public static readonly Color Dim = Color.FromArgb(160, 160, 160);
        public static readonly Color Accent = Color.FromArgb(96, 205, 255);

        public static readonly Color BadgeColor = Color.FromArgb(255, 99, 71);

        /// <summary>Glyphs offered for a folder's tray icon (Segoe Fluent Icons).</summary>
        public static (string Glyph, string Name)[] FolderGlyphs => new (string Glyph, string Name)[]
        {
            ("", Lang.T("Folder", "Klasör")), ("", Lang.T("Games", "Oyun")), ("", Lang.T("Chat", "Sohbet")), ("", Lang.T("People", "Kişiler")),
            ("", Lang.T("Music", "Müzik")), ("", Lang.T("Work", "İş")), ("", Lang.T("Code", "Kod")), ("", Lang.T("Settings", "Ayarlar")),
            ("", Lang.T("Star", "Yıldız")), ("", Lang.T("Heart", "Kalp")), ("", Lang.T("World", "Dünya")), ("", Lang.T("Screen", "Ekran")),
        };

        /// <summary>
        /// A folder's tray icon: its glyph in the taskbar's text colour, plus a red dot in the
        /// top-right corner when something inside has unseen notifications.
        /// </summary>
        public static Icon TrayIcon(string glyph, bool badge, bool lightTaskbar)
        {
            // The taskbar's own scale (it may sit on a monitor with another DPI than this process assumes).
            IntPtr bar = Native.FindWindow("Shell_TrayWnd", null);
            uint dpi = bar != IntPtr.Zero ? Native.GetDpiForWindow(bar) : 0;
            int size = dpi > 0 ? (int)Math.Round(16 * dpi / 96.0) : SystemInformation.SmallIconSize.Width;
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                // Plain anti-aliasing: grid fitting thins Fluent's 1 px strokes into broken grey lines.
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                Color fg = lightTaskbar ? Color.FromArgb(25, 25, 25) : Color.White;
                // Fluent glyphs are drawn for an em of exactly 16 px (or its multiples): that is what
                // keeps their lines on whole pixels, like Windows' own tray icons.
                using var f = new Font("Segoe Fluent Icons", size, GraphicsUnit.Pixel);
                using var br = new SolidBrush(fg);
                using var path = new GraphicsPath();
                path.AddString(glyph, f.FontFamily, (int)FontStyle.Regular, size, new PointF(0, 0), StringFormat.GenericTypographic);
                var bounds = path.GetBounds();
                using (var m = new Matrix())
                {
                    // Centre the glyph's ink on whole pixels.
                    m.Translate((float)Math.Round((size - bounds.Width) / 2 - bounds.Left), (float)Math.Round((size - bounds.Height) / 2 - bounds.Top));
                    path.Transform(m);
                }
                g.FillPath(br, path);
                if (badge)
                {
                    float d = size * 0.44f;
                    var r = new RectangleF(size - d, 0, d, d);
                    // A ring in the taskbar colour keeps the dot readable on top of the glyph.
                    using (var ring = new SolidBrush(lightTaskbar ? Color.FromArgb(243, 243, 243) : Color.FromArgb(28, 28, 28)))
                        g.FillEllipse(ring, RectangleF.Inflate(r, size * 0.06f, size * 0.06f));
                    using var dot = new SolidBrush(BadgeColor);
                    g.FillEllipse(dot, r);
                }
            }
            return ToIcon(bmp);
        }

        /// <summary>
        /// A real 32-bit icon with its alpha kept (Bitmap.GetHicon loses soft edges, which makes thin
        /// glyphs look grey and broken): written as an .ico in memory and read back.
        /// </summary>
        public static Icon ToIcon(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height, maskRow = ((w + 31) / 32) * 4;
            using var ms = new System.IO.MemoryStream();
            using (var bw = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                int pixels = w * h * 4, mask = maskRow * h, image = 40 + pixels + mask;
                bw.Write((short)0); bw.Write((short)1); bw.Write((short)1);                   // ICONDIR
                bw.Write((byte)(w >= 256 ? 0 : w)); bw.Write((byte)(h >= 256 ? 0 : h));
                bw.Write((byte)0); bw.Write((byte)0); bw.Write((short)1); bw.Write((short)32);
                bw.Write(image); bw.Write(6 + 16);                                              // entry
                bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
                bw.Write(0); bw.Write(pixels + mask); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                for (int y = h - 1; y >= 0; y--)                                                // bottom-up BGRA
                    for (int x = 0; x < w; x++) { var c = bmp.GetPixel(x, y); bw.Write(c.B); bw.Write(c.G); bw.Write(c.R); bw.Write(c.A); }
                bw.Write(new byte[mask]);                                                       // alpha decides; mask all "show"
            }
            ms.Position = 0;
            return new Icon(ms, w, h);
        }

        /// <summary>How a running program is marked (Settings.OpenMark).</summary>
        public static string OpenMark = "dim";
        public static (string Key, string Text)[] OpenMarks => new (string Key, string Text)[]
        {
            ("dim", Lang.T("Closed ones dimmed (grey)", "Kapalılar soluk (gri)")), ("dimsoft", Lang.T("Closed ones dimmed (some colour)", "Kapalılar soluk (hafif renkli)")), ("dimfade", Lang.T("Closed ones see-through (in colour)", "Kapalılar saydam (renkli)")),
            ("dimline", Lang.T("Closed ones dimmed + line under running", "Kapalılar soluk + açıklarda çizgi")),
            ("line", Lang.T("Grey line under running", "Açıklarda gri çizgi")), ("accent", Lang.T("Coloured line under running", "Açıklarda renkli çizgi")), ("plate", Lang.T("Plate behind running", "Açıkların arkası dolu")),
        };

        static readonly Dictionary<string, ImageAttributes> Fades = new()
        {
            ["dim"] = MakeFaded(0f, 0.5f, 0.65f), ["dimline"] = MakeFaded(0f, 0.5f, 0.65f),
            ["dimsoft"] = MakeFaded(0.4f, 0.6f, 1f), ["dimfade"] = MakeFaded(1f, 0.38f, 1f),
        };

        /// <summary>
        /// A closed program's look: saturation 0 = grey … 1 = own colours, at this opacity and brightness.
        /// Lowering only saturation leaves a black-and-white icon (Epic, Tailscale) unchanged, and lowering
        /// only opacity leaves white still fairly bright on the dark panel; darkening works for both.
        /// </summary>
        static ImageAttributes MakeFaded(float sat, float alpha, float bright)
        {
            float r = 0.299f * (1 - sat), gg = 0.587f * (1 - sat), b = 0.114f * (1 - sat);
            var m = new ColorMatrix(new[]
            {
                new[] { (r + sat) * bright, r * bright, r * bright, 0f, 0f },
                new[] { gg * bright, (gg + sat) * bright, gg * bright, 0f, 0f },
                new[] { b * bright, b * bright, (b + sat) * bright, 0f, 0f },
                new[] { 0f, 0f, 0f, alpha, 0f }, new[] { 0f, 0f, 0f, 0f, 1f },
            });
            var a = new ImageAttributes();
            a.SetColorMatrix(m);
            return a;
        }

        /// <summary>Windows' accent colour (what the taskbar uses for the active app).</summary>
        public static Color SystemAccent
        {
            get
            {
                try
                {
                    if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int abgr)
                        return Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                }
                catch { }
                return Color.FromArgb(76, 194, 255);
            }
        }

        /// <summary>Draws one tile's icon with the running mark in the chosen style.</summary>
        public static void DrawTile(Graphics g, Rectangle tile, float scale, Bitmap icon, bool open, bool hover)
        {
            int x = tile.Left + (tile.Width - icon.Width) / 2, y = tile.Top + (tile.Height - icon.Height) / 2;
            switch (OpenMark)
            {
                case "plate":
                    if (open && !hover) FillRound(g, Color.FromArgb(54, 54, 54), Rectangle.Inflate(tile, -(int)(3 * scale), -(int)(3 * scale)), (int)(4 * scale));
                    break;
            }
            // A closed program fades; pointing at it shows its real look.
            if (!open && !hover && Fades.TryGetValue(OpenMark, out var fade))
            {
                g.DrawImage(icon, new Rectangle(x, y, icon.Width, icon.Height), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, fade);
                return;
            }
            g.DrawImageUnscaled(icon, x, y);
            if (!open) return;
            switch (OpenMark)
            {
                case "line": case "dimline": DrawOpen(g, tile, scale, 8, Dim); break;
                case "accent": DrawOpen(g, tile, scale, 12, SystemAccent); break;
            }
        }

        public static void DrawOpen(Graphics g, Rectangle tile, float scale, float width, Color color)
        {
            float w = width * scale, h = 2.5f * scale;
            var r = new RectangleF(tile.Left + (tile.Width - w) / 2f, tile.Bottom - h - 2.5f * scale, w, h);
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = new GraphicsPath())
            {
                path.AddArc(r.Left, r.Top, h, h, 90, 180);
                path.AddArc(r.Right - h, r.Top, h, h, 270, 180);
                path.CloseFigure();
                using var b = new SolidBrush(color);
                g.FillPath(b, path);
            }
            g.SmoothingMode = old;
        }

        public static void DrawBadge(Graphics g, Rectangle tile, float scale, int count)
        {
            float d = 8 * scale;
            var r = new RectangleF(tile.Right - d - 4 * scale, tile.Top + 4 * scale, d, d);
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var ring = new SolidBrush(Bg)) g.FillEllipse(ring, RectangleF.Inflate(r, 1.5f * scale, 1.5f * scale));
            using (var b = new SolidBrush(BadgeColor)) g.FillEllipse(b, r);
            g.SmoothingMode = old;
        }

        public static Font Ui(float pt, FontStyle st = FontStyle.Regular) => new("Segoe UI Variable Text", pt, st, GraphicsUnit.Point);
        public static Font Glyphs(float pt) => new("Segoe Fluent Icons", pt, FontStyle.Regular, GraphicsUnit.Point);

        static readonly Dictionary<(string, string, float, int), int> InkShift = new();

        /// <summary>
        /// Text centred by what is seen of it. TextFormatFlags.VerticalCenter centres the font's line, and
        /// in that line letters and Fluent glyphs sit at different heights: side by side they look crooked.
        /// Here the capitals (or the glyph, or the digits) themselves end up in the middle of the rectangle.
        /// </summary>
        public static void DrawCentred(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags flags)
        {
            if (text.Length == 0) return;
            bool glyph = text[0] >= '\uE000' && text[0] <= '\uF8FF';
            string probe = glyph ? text.Substring(0, 1) : "H";      // digits are as tall as capitals
            var key = (probe, font.Name + font.Style, font.SizeInPoints, (int)g.DpiY);
            if (!InkShift.TryGetValue(key, out int dy)) InkShift[key] = dy = MeasureInkShift(g, probe, font);
            TextRenderer.DrawText(g, text, font, new Rectangle(r.X, r.Y + dy, r.Width, r.Height), color, flags | TextFormatFlags.VerticalCenter);
        }

        /// <summary>How far down the drawn part must move to be in the middle (drawn once and looked at).</summary>
        static int MeasureInkShift(Graphics g, string probe, Font font)
        {
            int n = Math.Max(16, (int)(font.GetHeight(g) * 2)) / 2 * 2;
            using var b = new Bitmap(n * 2, n, g);
            using (var bg = Graphics.FromImage(b))
            {
                bg.Clear(Color.White);
                TextRenderer.DrawText(bg, probe, font, new Rectangle(0, 0, n * 2, n), Color.Black,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
            int top = -1, bottom = -1;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n * 2; x++)
                    if (b.GetPixel(x, y).G < 128) { if (top < 0) top = y; bottom = y; break; }
            return top < 0 ? 0 : (int)Math.Round((n - 1 - top - bottom) / 2.0, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Resizes a tray snapshot to px×px. Exact size → copied; integer upscale → nearest neighbour
        /// (stays sharp); anything else → high-quality bicubic.
        /// </summary>
        public static Bitmap Fit(Image src, int px)
        {
            var dst = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(dst);
            g.PixelOffsetMode = PixelOffsetMode.Half;
            bool exactMultiple = px > src.Width && px % src.Width == 0;
            g.InterpolationMode = src.Width == px || exactMultiple ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.CompositingQuality = CompositingQuality.HighQuality;
            using var ia = new ImageAttributes();
            ia.SetWrapMode(WrapMode.TileFlipXY);   // no grey fringe at the edges
            g.DrawImage(src, new Rectangle(0, 0, px, px), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            return dst;
        }

        public static Bitmap Letter(string name, int px)
        {
            var b = new Bitmap(px, px, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(b);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(Color.FromArgb(90, 90, 90)))
            using (var p = Round(new Rectangle(0, 0, px - 1, px - 1), Math.Max(2, px / 5)))
                g.FillPath(br, p);
            string letter = name.Trim().Length > 0 ? name.Trim().Substring(0, 1).ToUpperInvariant() : "?";
            using var f = new Font("Segoe UI Semibold", px * 0.55f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, letter, f, new Rectangle(0, 0, px, px), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return b;
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = Math.Max(1, radius * 2);
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, Rectangle r, int radius)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(c);
            using var p = Round(r, radius);
            g.FillPath(b, p);
            g.SmoothingMode = old;
        }

        /// <summary>Rounded corners, dark frame and a subtle border for a top-level popup.</summary>
        static readonly Dictionary<(bool, int), Icon> AppIcons = new();

        /// <summary>
        /// The app's own icon: a white folder for dark backgrounds, a dark one for light backgrounds. At the
        /// size drawn for px×px, or the nearest one. Kept for the life of the app; not to be disposed.
        /// </summary>
        public static Icon AppIcon(bool lightBackground, int px)
        {
            lock (AppIcons)
            {
                if (AppIcons.TryGetValue((lightBackground, px), out var ico)) return ico;
                using var s = typeof(Theme).Assembly.GetManifestResourceStream(lightBackground ? "folder-dark.ico" : "folder-white.ico")!;
                return AppIcons[(lightBackground, px)] = new Icon(s, px, px);
            }
        }

        public static void StyleWindow(IntPtr h)
        {
            int round = 2; Native.DwmSetWindowAttribute(h, 33, ref round, 4);      // DWMWCP_ROUND
            int dark = 1; Native.DwmSetWindowAttribute(h, 20, ref dark, 4);        // immersive dark
            int border = ColorTranslator.ToWin32(Line); Native.DwmSetWindowAttribute(h, 34, ref border, 4);
        }
    }
}
