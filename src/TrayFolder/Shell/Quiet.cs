using System;
using System.Runtime.InteropServices;

namespace TrayFolder
{
    /// <summary>
    /// When the app must keep its hands off the desktop. Reading the icons inside ^ opens the hidden
    /// menu, and that takes the foreground for a moment: harmless on a quiet desktop, but it can knock a
    /// full-screen game out of full screen or drop its input. "Mouse and keyboard not touched" is not
    /// enough to call the user away: someone playing with a controller touches neither.
    /// </summary>
    internal static class Quiet
    {
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int max);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        // XInput (Xbox and most PC pads; Steam Input presents PlayStation pads as XInput too).
        [StructLayout(LayoutKind.Sequential)]
        struct XINPUT_STATE { public uint dwPacketNumber; public ushort wButtons; public byte bLeftTrigger, bRightTrigger; public short sThumbLX, sThumbLY, sThumbRX, sThumbRY; }
        [DllImport("xinput1_4.dll")] static extern int XInputGetState(int user, out XINPUT_STATE state);

        static readonly XINPUT_STATE?[] Last = new XINPUT_STATE?[4];
        static readonly object Gate = new();
        static DateTime _padAt = DateTime.MinValue;
        static bool _xinputMissing;

        /// <summary>
        /// Last time a controller was really used: a button, a trigger pulled more than a little or a
        /// stick moved past its dead zone since the last look. Small drift is ignored, so a pad that is
        /// merely plugged in (or a Hall-effect keyboard's controller mode, whose sensors jitter) does
        /// not count as play.
        /// </summary>
        public static DateTime PadUsedAt
        {
            get
            {
                if (_xinputMissing) return _padAt;
                lock (Gate)
                {
                    try
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            if (XInputGetState(i, out var s) != 0) { Last[i] = null; continue; }
                            if (Last[i] is XINPUT_STATE o && Moved(o, s)) _padAt = DateTime.Now;
                            if (Active(s)) _padAt = DateTime.Now;            // held right now (a stick pushed while waiting)
                            Last[i] = s;
                        }
                    }
                    catch (DllNotFoundException) { _xinputMissing = true; }
                    catch (EntryPointNotFoundException) { _xinputMissing = true; }
                    return _padAt;
                }
            }
        }

        const int Stick = 8000, StickStep = 4000, Trigger = 40;
        static bool Active(XINPUT_STATE s) => s.wButtons != 0 || s.bLeftTrigger > Trigger || s.bRightTrigger > Trigger
            || Math.Abs((int)s.sThumbLX) > Stick || Math.Abs((int)s.sThumbLY) > Stick || Math.Abs((int)s.sThumbRX) > Stick || Math.Abs((int)s.sThumbRY) > Stick;
        static bool Moved(XINPUT_STATE a, XINPUT_STATE b) => a.wButtons != b.wButtons
            || Math.Abs(a.bLeftTrigger - b.bLeftTrigger) > Trigger || Math.Abs(a.bRightTrigger - b.bRightTrigger) > Trigger
            || Math.Abs(a.sThumbLX - b.sThumbLX) > StickStep || Math.Abs(a.sThumbLY - b.sThumbLY) > StickStep
            || Math.Abs(a.sThumbRX - b.sThumbRX) > StickStep || Math.Abs(a.sThumbRY - b.sThumbRY) > StickStep;

        /// <summary>
        /// Something owns the screen: the window in front covers its whole monitor, taskbar included
        /// (a full-screen or borderless game or video; a maximized window leaves the taskbar free and
        /// does not count), or the screen is locked, or presentation mode is on.
        /// Windows' own "busy / full screen" state alone is not trusted: Wallpaper Engine and desktop
        /// widgets set it while the user sits at the plain desktop.
        /// </summary>
        public static string? ScreenTaken()
        {
            try
            {
                if (SHQueryUserNotificationState(out int s) == 0)
                    switch (s)
                    {
                        case 1: return "screen locked or screen saver";
                        case 4: return "presentation mode";
                    }
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return null;
                var cls = new System.Text.StringBuilder(64);
                GetClassName(fg, cls, cls.Capacity);
                string c = cls.ToString();
                if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;   // the desktop itself
                // Part of the desktop, whatever program made it: live wallpapers and desktop widgets live
                // inside or under the desktop window, or are windows that never take the keyboard.
                if (DesktopLayer(fg)) return null;
                if (!GetWindowRect(fg, out var r)) return null;
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfo(MonitorFromWindow(fg, 2), ref mi)) return null;
                var m = mi.rcMonitor;
                if (r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom)
                    return "a window covers the whole screen";
                // A full-screen video on one screen while the user types on another: the window in
                // front is not the full-screen one, but opening ^ would still pull the taskbar over it.
                foreach (var sc in System.Windows.Forms.Screen.AllScreens)
                {
                    var b = sc.Bounds;
                    IntPtr w = GetAncestor(Native.WindowFromPoint(new Native.POINT { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 }), 2 /* GA_ROOT */);
                    if (w == IntPtr.Zero || w == fg || !Native.IsWindowVisible(w)) continue;
                    var wc = new System.Text.StringBuilder(64);
                    GetClassName(w, wc, wc.Capacity);
                    if (wc.ToString() is "Progman" or "WorkerW" || DesktopLayer(w)) continue;
                    if (GetWindowRect(w, out var wr) && wr.Left <= b.Left && wr.Top <= b.Top && wr.Right >= b.Right && wr.Bottom >= b.Bottom)
                        return "a window covers a whole screen";
                }
            }
            catch { }
            return null;
        }

        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

        static bool DesktopLayer(IntPtr w)
        {
            const int GWL_EXSTYLE = -20;
            const long WS_EX_NOACTIVATE = 0x08000000;
            if ((GetWindowLongPtr(w, GWL_EXSTYLE).ToInt64() & WS_EX_NOACTIVATE) != 0) return true;
            foreach (var h in new[] { GetAncestor(w, 1 /* GA_PARENT */), GetWindow(w, 4 /* GW_OWNER */) })
            {
                if (h == IntPtr.Zero) continue;
                var cls = new System.Text.StringBuilder(64);
                GetClassName(h, cls, cls.Capacity);
                if (cls.ToString() is "Progman" or "WorkerW") return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the hidden ^ menu may be opened unasked now: nothing owns the screen, the mouse and
        /// keyboard rested for a minute and no controller was used for 2 minutes. Null = yes; else the reason.
        /// </summary>
        /// <summary>
        /// Something that closes when it loses the focus is in front: a menu, or a frameless always-on-top
        /// panel such as a tray program's pop-up. The user may be reading it without touching anything.
        /// </summary>
        static bool PopupInFront()
        {
            if (!Native.AppInFront()) return false;
            if (Native.MenuInFront()) return true;
            IntPtr fg = Native.GetForegroundWindow();
            int ex = Native.GetWindowLong(fg, Native.GWL_EXSTYLE), style = Native.GetWindowLong(fg, Native.GWL_STYLE);
            bool framed = (style & Native.WS_CAPTION) == Native.WS_CAPTION;
            return !framed && (ex & (Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW)) != 0;
        }

        public const int IdleBeforePeek = 60_000;

        public static string? WhyNotPeek()
        {
            if (ScreenTaken() is string s) return s;
            if (PopupInFront()) return "a menu or pop-up is open";
            // Long enough that a pause while writing is not taken for "away": opening ^ takes the
            // keyboard for a moment, and a key pressed then is lost.
            if (Native.IdleMilliseconds() < IdleBeforePeek) return "mouse or keyboard in use";
            if ((DateTime.Now - PadUsedAt).TotalSeconds < 120) return "a controller is in use";
            return null;
        }
    }
}
