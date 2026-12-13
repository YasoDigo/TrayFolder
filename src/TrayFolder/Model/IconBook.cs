using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace TrayFolder
{
    /// <summary>
    /// What is remembered about the items' icons, and the user's corrections to it (the "Simgeler" page).
    /// </summary>
    internal static class IconBook
    {
        /// <summary>
        /// "This one is wrong": everything learned is forgotten and will be learned again. If the linked
        /// icon belongs to another program, that program is also never linked to this item again; if it is
        /// the item's own, only the pictures were wrong. Returns whose icon was refused, or null.
        /// </summary>
        public static string? Wrong(Settings s, ItemDef d, TrayItem? linked)
        {
            string? refused = null;
            if (linked != null)
            {
                LiveIcons.Forget(linked);
                bool known = d.Exe != null || d.App != null;             // else the icon is all we have of it
                if (known && Running.Score(d.Exe, d.App, linked.Exe) < 3)
                {
                    string key = Catalog.OwnerKey(linked);
                    d.NotTray ??= new();
                    if (!d.NotTray.Contains(key)) d.NotTray.Add(key);
                    refused = linked.Exe != null ? Path.GetFileName(linked.Exe) : linked.Name;
                }
                if (known) { d.Tray = null; d.TrayExe = null; }
            }
            else if (d.App != null) { d.Tray = null; d.TrayExe = null; }
            if (d.App != null || d.Exe != null) d.TrayChosen = false;
            OwnPicture.Clear(d);
            ForgetLook(s, d);
            Log.Write($"icons: '{d.Title}' learns its icon again{(refused != null ? $", not from {refused}" : "")}");
            return refused;
        }

        /// <summary>The user points at the tray icon that belongs to this item.</summary>
        public static void Choose(Settings s, ItemDef d, TrayItem t)
        {
            d.NotTray?.Remove(Catalog.OwnerKey(t));
            if (d.NotTray?.Count == 0) d.NotTray = null;
            d.Tray = t.Id;
            d.TrayExe = t.Exe;
            d.TrayChosen = true;
            ForgetLook(s, d);
            Log.Write($"icons: '{d.Title}' linked by hand to {t.Exe ?? t.Name}");
        }

        /// <summary>The way the icon looks now is how it looks with nothing new.</summary>
        public static bool NowIsNormal(Settings s, ItemDef d, TrayItem? t)
        {
            if (LiveIcons.For(t) is not LiveIcon li) return false;
            s.SeenIcon[d.Id] = li.Sig;
            s.DismissedIcon.Remove(d.Id);
            return true;
        }

        static void ForgetLook(Settings s, ItemDef d)
        {
            s.SeenIcon.Remove(d.Id);
            s.DismissedIcon.Remove(d.Id);
            s.DismissedName.Remove(d.Id);
        }

        /// <summary>The remembered normal look as a 16×16 picture.</summary>
        public static Bitmap? Picture(string? sig)
        {
            if (sig == null || !LiveIcons.IsSig(sig)) return null;
            var px = Convert.FromBase64String(sig);
            var b = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
            // Stored on black, without its transparency: the brightest channel stands in for it, so soft
            // edges do not show up as a dark rim. Black parts are lost against the background either way.
            for (int i = 0; i < 256; i++)
            {
                int r = px[i * 3], g = px[i * 3 + 1], bl = px[i * 3 + 2], a = Math.Max(r, Math.Max(g, bl));
                if (a > 0) b.SetPixel(i % 16, i / 16, Color.FromArgb(a, r * 255 / a, g * 255 / a, bl * 255 / a));
            }
            return b;
        }
    }

    /// <summary>A picture the user chose for an item.</summary>
    internal static class OwnPicture
    {
        const int Kept = 64;

        /// <summary>Takes the picture out of a program, shortcut, .ico or image file. False when there is none in it.</summary>
        public static bool Set(ItemDef d, string file)
        {
            try
            {
                using var pic = IsProgram(file) ? AppCatalog.Icon(file, Kept) : Contain(file);
                if (pic == null) return false;
                using var ms = new MemoryStream();
                pic.Save(ms, ImageFormat.Png);
                d.Picture = "file"; d.PictureFile = file; d.PictureData = Convert.ToBase64String(ms.ToArray());
                return true;
            }
            catch (Exception ex) { Log.Write($"icons: no picture in {file}: {ex.Message}"); return false; }
        }

        public static void Clear(ItemDef d) { d.Picture = null; d.PictureFile = null; d.PictureData = null; }

        public static Bitmap? Load(ItemDef d, int px)
        {
            try
            {
                if (d.PictureFile != null && IsProgram(d.PictureFile) && File.Exists(d.PictureFile) && AppCatalog.Icon(d.PictureFile, px) is Bitmap sharp) return sharp;
                if (d.PictureData == null) return null;
                using var ms = new MemoryStream(Convert.FromBase64String(d.PictureData));
                using var img = Image.FromStream(ms);
                return Theme.Fit(img, px);
            }
            catch { return null; }
        }

        static bool IsProgram(string file) => Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".lnk" or ".ico";

        /// <summary>The whole image in a square, its proportions kept.</summary>
        static Bitmap Contain(string file)
        {
            using var ms = new MemoryStream(File.ReadAllBytes(file));      // the file stays free
            using var img = Image.FromStream(ms);
            float k = Math.Min(Kept / (float)img.Width, Kept / (float)img.Height);
            int w = Math.Max(1, (int)(img.Width * k)), h = Math.Max(1, (int)(img.Height * k));
            var b = new Bitmap(Kept, Kept, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(b);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, (Kept - w) / 2, (Kept - h) / 2, w, h);
            return b;
        }
    }
}
