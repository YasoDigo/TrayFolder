using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TrayFolder
{
    /// <summary>A picture's pixels in memory. Reading them one by one with GetPixel locks the bitmap every time.</summary>
    internal sealed class Pixels
    {
        public readonly int Width, Height;
        public readonly int[] Argb;

        public Pixels(int width, int height) { Width = width; Height = height; Argb = new int[width * height]; }

        public Color this[int x, int y]
        {
            get => Color.FromArgb(Argb[y * Width + x]);
            set => Argb[y * Width + x] = value.ToArgb();
        }

        public static Pixels From(Bitmap b)
        {
            var p = new Pixels(b.Width, b.Height);
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < b.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, p.Argb, y * b.Width, b.Width); }
            finally { b.UnlockBits(data); }
            return p;
        }

        public Bitmap ToBitmap()
        {
            var b = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            var data = b.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < Height; y++) Marshal.Copy(Argb, y * Width, data.Scan0 + y * data.Stride, Width); }
            finally { b.UnlockBits(data); }
            return b;
        }

        /// <summary>A short fingerprint of the pixels (to notice when an app changes its icon).</summary>
        public string Fingerprint() =>
            Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(MemoryMarshal.AsBytes(Argb.AsSpan())), 0, 8);

        /// <summary>A window as it looks now, also while it is transparent (PW_RENDERFULLCONTENT: XAML content too).</summary>
        public static Bitmap? Print(IntPtr hwnd, out Native.RECT at)
        {
            if (!Native.GetWindowRect(hwnd, out at)) return null;
            int w = at.Right - at.Left, h = at.Bottom - at.Top;
            if (w <= 0 || h <= 0) return null;
            var shot = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(shot);
            IntPtr hdc = g.GetHdc();
            try { Native.PrintWindow(hwnd, hdc, 2); }
            finally { g.ReleaseHdc(hdc); }
            return shot;
        }
    }
}
