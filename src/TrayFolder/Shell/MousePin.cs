using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace TrayFolder
{
    /// <summary>
    /// Opening a tray menu from the keyboard makes the mouse jump onto the (invisible) icon, and the user
    /// saw it go there and come back. So the mouse is held where it is until the menu is open, at most
    /// 1.5 s; a move that still gets through is undone.
    /// </summary>
    internal static class MousePin
    {
        public static void Hold(Rectangle icon, Func<bool> opened)
        {
            Native.GetCursorPos(out var start);
            var home = new Point(start.X, start.Y);
            if (icon.IsEmpty || Rectangle.Inflate(icon, 4, 4).Contains(home)) return;
            var pin = new Native.RECT { Left = home.X, Top = home.Y, Right = home.X + 1, Bottom = home.Y + 1 };
            Native.ClipCursor(ref pin);
            new Thread(() =>
            {
                // Windows drops a cursor clip when the window in front changes (^ and then the app's menu
                // take the front), so the clip is put back every millisecond.
                Native.timeBeginPeriod(1);
                var sw = Stopwatch.StartNew();
                long openedAt = -1;
                int undone = 0;
                try
                {
                    while (sw.ElapsedMilliseconds < 1500)
                    {
                        Native.ClipCursor(ref pin);
                        Native.GetCursorPos(out var p);
                        if (p.X != home.X || p.Y != home.Y) { Native.SetCursorPos(home.X, home.Y); undone++; }
                        if (openedAt < 0 && opened()) openedAt = sw.ElapsedMilliseconds;
                        if (openedAt >= 0 && sw.ElapsedMilliseconds - openedAt > 200) break;
                        Thread.Sleep(1);
                    }
                }
                finally
                {
                    Native.ClipCursor(IntPtr.Zero);
                    Native.timeEndPeriod(1);
                }
                if (undone > 0) Log.Write($"mouse held in place while the menu opened ({undone} moves undone)");
            }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "mouse pin" }.Start();
        }
    }
}
