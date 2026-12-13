using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

namespace TrayFolder
{
    /// <summary>
    /// Cuts the icons out of a picture of the ^ menu or the taskbar. Windows' registry snapshot is taken
    /// once and never updated (Kaspersky stays "unsafe", Steam's unread dot never shows), so this is the
    /// only way to see the icons as they look now.
    /// </summary>
    internal static class IconCapture
    {
        /// <summary>
        /// Icons move while the menu opens (fade/slide) and when an app's icon is added or removed (all
        /// the others slide one place). A picture taken then is not the icon's real look, so shots are
        /// repeated until two in a row are identical; an icon that never settles is left out this time.
        /// </summary>
        public static void Stable(IntPtr hwnd, List<OverflowButton> buttons, Dictionary<string, Bitmap> into, int firstWait, Func<bool> stop)
        {
            if (firstWait > 0) Thread.Sleep(firstWait);
            var prev = Shoot(hwnd, buttons);
            for (int k = 0; k < 6; k++)
            {
                Thread.Sleep(120);
                if (stop())
                {
                    // The user clicked: their click goes first, the pictures wait for the next look.
                    Log.Write("pictures left for later: the user clicked");
                    return;
                }
                var cur = Shoot(hwnd, buttons);
                var moving = cur.Where(kv => !prev.TryGetValue(kv.Key, out var p) || !p.Argb.AsSpan().SequenceEqual(kv.Value.Argb)).Select(kv => kv.Key).ToList();
                prev = cur;
                if (moving.Count == 0) break;
                if (k == 5)
                {
                    Log.Write("icons still moving, left out: " + string.Join(", ", moving.Select(Catalog.FirstLine)));
                    foreach (var n in moving) cur.Remove(n);
                }
            }
            foreach (var (name, p) in prev) if (!into.ContainsKey(name)) into[name] = p.ToBitmap();
        }

        static Dictionary<string, Pixels> Shoot(IntPtr hwnd, List<OverflowButton> buttons)
        {
            var found = new Dictionary<string, Pixels>();
            using var bmp = Pixels.Print(hwnd, out var wr);
            if (bmp == null) return found;
            var shot = Pixels.From(bmp);
            int dpi = (int)Native.GetDpiForWindow(hwnd);
            if (dpi <= 0) dpi = 96;
            // Read the rects now (rects listed before layout are empty). All icon buttons have one size;
            // some report a bigger box (Fluxer: 177×57), so every button gets the common size.
            var rects = buttons.ConvertAll(b => { var r = b.LiveRect(); r.Offset(-wr.Left, -wr.Top); return r; });
            var sizes = rects.Where(r => r.Width >= 8 && r.Height >= 8).Select(r => r.Size).ToList();
            if (sizes.Count == 0) return found;
            var common = sizes.GroupBy(s => s).OrderByDescending(g => g.Count()).First().Key;
            for (int k = 0; k < buttons.Count; k++)
            {
                if (rects[k].Width < 8 || rects[k].Height < 8 || found.ContainsKey(buttons[k].Name)) continue;
                if (Cut(shot, new Rectangle(rects[k].Location, common), dpi) is Pixels icon) found[buttons[k].Name] = icon;
            }
            return found;
        }

        /// <summary>
        /// Cuts the icon out of a button (its centre, small-icon size at the window's scale) and makes the
        /// button's plain background transparent, so focus outlines and hover shades are left behind.
        /// </summary>
        static Pixels? Cut(Pixels shot, Rectangle button, int dpi)
        {
            int px = (int)Math.Round(16 * dpi / 96.0);
            if (button.Width < px || button.Height < px) return null;
            var r = new Rectangle(button.Left + (button.Width - px) / 2, button.Top + (button.Height - px) / 2, px, px);
            var all = new Rectangle(0, 0, shot.Width, shot.Height);
            var inner = Rectangle.Intersect(Rectangle.Inflate(button, -3, -3), all);   // inside focus outlines
            if (inner.Width < px || inner.Height < px) return null;
            // Background = the most common colour on the button's border ring just outside the icon.
            var counts = new Dictionary<int, int>();
            void Count(int x, int y) { if (inner.Contains(x, y)) { int c = shot.Argb[y * shot.Width + x]; counts[c] = counts.GetValueOrDefault(c) + 1; } }
            for (int i = -2; i < px + 2; i++) { Count(r.Left + i, r.Top - 2); Count(r.Left + i, r.Bottom + 1); Count(r.Left - 2, r.Top + i); Count(r.Right + 1, r.Top + i); }
            if (counts.Count == 0) return null;
            var bg = Color.FromArgb(counts.OrderByDescending(kv => kv.Value).First().Key);
            int Off(Color c) => Math.Max(Math.Abs(c.R - bg.R), Math.Max(Math.Abs(c.G - bg.G), Math.Abs(c.B - bg.B)));
            // Centre the cut on what is actually drawn (some icons sit a pixel off the button's centre).
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int y = inner.Top; y < inner.Bottom; y++)
                for (int x = inner.Left; x < inner.Right; x++)
                {
                    if (Off(shot[x, y]) <= 3) continue;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            if (maxX < 0) return null;
            r = new Rectangle((minX + maxX + 1) / 2 - px / 2, (minY + maxY + 1) / 2 - px / 2, px, px);
            if (!all.Contains(r)) return null;
            var icon = new Pixels(px, px);
            bool any = false;
            for (int y = 0; y < px; y++)
                for (int x = 0; x < px; x++)
                {
                    var c = shot[r.Left + x, r.Top + y];
                    int d = Off(c);
                    if (d <= 3) continue;                              // background → transparent
                    any = true;
                    // Soft edges were blended onto the background: give them partial transparency and take
                    // the background back out of their colour (c = a·icon + (1−a)·bg), so they look right on
                    // any background, also when the taskbar is light and the panel dark.
                    int a = Math.Min(255, d * 4);
                    if (a >= 255) { icon[x, y] = c; continue; }
                    float fa = a / 255f;
                    int Un(int cc, int bb) => Math.Clamp((int)Math.Round((cc - (1 - fa) * bb) / fa), 0, 255);
                    icon[x, y] = Color.FromArgb(a, Un(c.R, bg.R), Un(c.G, bg.G), Un(c.B, bg.B));
                }
            return any ? icon : null;
        }
    }
}
