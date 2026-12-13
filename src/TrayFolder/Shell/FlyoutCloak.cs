using System;
using System.Diagnostics;

namespace TrayFolder
{
    /// <summary>
    /// Windows' hidden-icons (^) menu made invisible and click-through while we read or click in it, and
    /// given its normal look back afterwards. The window belongs to explorer and outlives us, so a look
    /// we left on it would stay: <see cref="Guard"/> cleans up when this app dies in the middle.
    /// </summary>
    internal static class FlyoutCloak
    {
        public const string FlyoutClass = "TopLevelWindowForOverflowXamlIsland";
        const int OurBits = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT;

        public static void Conceal(IntPtr hwnd)
        {
            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            if ((ex & OurBits) != OurBits) Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, ex | OurBits);
            Native.SetLayeredWindowAttributes(hwnd, 0, 0, Native.LWA_ALPHA);
        }

        /// <summary>Is our transparency on it? (The menu never has these bits on its own: ex 0x200088.)</summary>
        public static bool Concealed(IntPtr hwnd) =>
            Native.IsWindow(hwnd) && (Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & OurBits) != 0;

        public static bool Reveal(IntPtr hwnd)
        {
            if (!Concealed(hwnd)) return false;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & ~OurBits);
            return true;
        }

        public static bool IsOpen(IntPtr hwnd) => hwnd != IntPtr.Zero && Native.IsWindow(hwnd) && Native.IsWindowVisible(hwnd);

        /// <summary>
        /// Tells the menu's input window that Escape was pressed. The message goes to that window alone;
        /// the keyboard, and the program the user is in, notice nothing.
        /// </summary>
        public static void PostEscape(IntPtr flyout)
        {
            Native.EnumWindowsProc cb = (h, _) =>
            {
                if (Native.ClassOf(h) != "Windows.UI.Input.InputSite.WindowClass") return true;
                Native.PostMessage(h, 0x100 /* WM_KEYDOWN */, new IntPtr(0x1B), new IntPtr(0x00010001));
                Native.PostMessage(h, 0x101 /* WM_KEYUP */, new IntPtr(0x1B), new IntPtr(0xC0010001));
                return true;
            };
            Native.EnumChildWindows(flyout, cb, IntPtr.Zero);
            GC.KeepAlive(cb);
        }

        /// <summary>Explorer keeps one such window and only hides it when the menu closes.</summary>
        public static IntPtr Find(uint explorerPid)
        {
            IntPtr found = IntPtr.Zero;
            if (explorerPid == 0) return found;
            Native.EnumWindowsProc cb = (h, _) =>
            {
                if (Native.ClassOf(h) != FlyoutClass) return true;
                found = h;
                return false;
            };
            try
            {
                using var p = Process.GetProcessById((int)explorerPid);
                foreach (ProcessThread t in p.Threads)
                {
                    Native.EnumThreadWindows((uint)t.Id, cb, IntPtr.Zero);
                    if (found != IntPtr.Zero) break;
                }
            }
            catch { }
            GC.KeepAlive(cb);
            return found;
        }
    }
}
