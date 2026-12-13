using System;
using System.Drawing;
using System.Threading;

namespace TrayFolder
{
    /// <summary>
    /// What the clicked program does with one click on its icon: opens a menu, shows a window, or nothing.
    /// Only that program counts (a menu opened elsewhere on the desktop meanwhile does not), and its menu
    /// is moved to where the user clicked our tile. Fed by <see cref="ShellEvents"/> (its thread), read by
    /// the worker.
    /// </summary>
    internal sealed class ClickWatch
    {
        readonly string? _exe;
        readonly bool _right;
        readonly Point _at;
        readonly DateTime _born = DateTime.Now;
        bool _placed;
        volatile bool _popup;

        IntPtr _menu, _window;
        long _menuAt;
        volatile bool _menuEnded;

        /// <param name="exe">The clicked icon's program; null when unknown (then anything that is not explorer counts).</param>
        public ClickWatch(string? exe, bool right, Point at) { _exe = exe; _right = right; _at = at; }

        public bool MenuSeen => Volatile.Read(ref _menu) != IntPtr.Zero;

        /// <summary>The program's own window that appeared after the click (Steam's drawn menu, a pop-up panel).</summary>
        public IntPtr Window => Volatile.Read(ref _window);

        public bool Reacted => MenuSeen || Window != IntPtr.Zero;

        /// <summary>The menu the program draws itself (.NET programs announce theirs as a classic menu too, but end it at once).</summary>
        public bool PopupOpen => _popup && FlyoutCloak.IsOpen(Window);

        public bool MenuOpen
        {
            get
            {
                IntPtr m = Volatile.Read(ref _menu);
                if (m == IntPtr.Zero || _menuEnded || !Native.IsWindow(m)) return false;
                // It is announced a moment before it is drawn.
                return Native.IsWindowVisible(m) || Environment.TickCount64 - Interlocked.Read(ref _menuAt) < 400;
            }
        }

        // ------------------------------------------------------------ events

        /// <summary>A classic menu opened somewhere.</summary>
        public void OnMenuStart(IntPtr hwnd)
        {
            if (MenuSeen || (DateTime.Now - _born).TotalSeconds > 5) return;       // a sub menu, or far too late
            if (!Belongs(Native.PidOf(hwnd), allowExplorer: true)) { Log.Write("a menu of another program opened: ignored"); return; }
            Interlocked.Exchange(ref _menuAt, Environment.TickCount64);
            Volatile.Write(ref _menu, hwnd);
            Place(hwnd, "menu");
        }

        public void OnMenuEnd(IntPtr hwnd) { if (hwnd != IntPtr.Zero && hwnd == Volatile.Read(ref _menu)) _menuEnded = true; }

        /// <summary>A window was shown somewhere.</summary>
        public void OnShow(IntPtr hwnd)
        {
            if (Window != IntPtr.Zero || hwnd == IntPtr.Zero || Native.GetAncestor(hwnd, 2) != hwnd) return;   // top-level only
            if (!Native.IsWindowVisible(hwnd) || !Native.GetWindowRect(hwnd, out var r)) return;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w < 40 || h < 40) return;                                                                      // helper windows
            string cls = Native.ClassOf(hwnd);
            if (cls is "tooltips_class32" or "#32768" or "SysShadow") return;
            bool frame = (Native.GetWindowLong(hwnd, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION;
            // Right click: a menu drawn by a helper process is taken too, as long as it looks like one.
            if (!Belongs(Native.PidOf(hwnd), allowExplorer: false) && !(_right && !frame && _exe != null && Native.PidOf(hwnd) != Native.ExplorerPid())) return;
            _popup = !frame && ((Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0 || _right);
            Volatile.Write(ref _window, hwnd);
            // After a left click it is the program's window or panel: it stays where the program puts it.
            if (_right && !frame && w <= 900 && h <= 1000) Place(hwnd, "popup");
        }

        bool Belongs(uint pid, bool allowExplorer)
        {
            if (pid == 0 || pid == Environment.ProcessId) return false;
            if (pid == Native.ExplorerPid()) return allowExplorer && (_exe == null || _exe.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase));
            if (_exe == null || pid == Native.PidOf(Native.GetForegroundWindow())) return true;
            return Running.Score(_exe, null, Native.ProcessPath(pid)) > 0;
        }

        /// <summary>Moves the menu so that it opens at the click, inside the working area.</summary>
        void Place(IntPtr hwnd, string what)
        {
            if (_placed || Native.PidOf(hwnd) == Native.ExplorerPid() || !Native.GetWindowRect(hwnd, out var r)) return;
            _placed = true;
            _placedWindow = hwnd;
            var to = Spot(r);
            Native.SetWindowPos(hwnd, IntPtr.Zero, to.X, to.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            Log.Write($"moved the app's {what} ({Native.ClassOf(hwnd)}) from {r.Left},{r.Top} to {to.X},{to.Y}");
        }
        IntPtr _placedWindow;

        /// <summary>
        /// A menu moved to a screen with another scale grows or shrinks, and goes elsewhere while doing so:
        /// put it back to the click. Called a moment after it opened.
        /// </summary>
        public void Replace()
        {
            IntPtr hwnd = _placedWindow;
            if (!FlyoutCloak.IsOpen(hwnd) || !Native.GetWindowRect(hwnd, out var r)) return;
            var to = Spot(r);
            if (to.X != r.Left || to.Y != r.Top) Native.SetWindowPos(hwnd, IntPtr.Zero, to.X, to.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        Point Spot(Native.RECT r)
        {
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            var wa = System.Windows.Forms.Screen.FromPoint(_at).WorkingArea;
            int x = _at.X + w > wa.Right ? _at.X - w : _at.X;
            int y = _at.Y + h > wa.Bottom ? _at.Y - h : _at.Y;
            return new Point(Math.Max(wa.Left, Math.Min(x, wa.Right - w)), Math.Max(wa.Top, Math.Min(y, wa.Bottom - h)));
        }
    }
}
