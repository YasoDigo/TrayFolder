using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace TrayFolder
{
    /// <summary>
    /// Pressing ^ from code can leave its tooltip ("Gizli simgeleri göster") on screen as if the mouse
    /// rested there. A taskbar tooltip that appeared during the job, next to ^, is put away. Only after
    /// reading the icons, never after a click of the user.
    /// </summary>
    internal static class LeftTooltip
    {
        /// <summary>Explorer's visible XAML popups (the taskbar's tooltips are these).</summary>
        public static HashSet<IntPtr> Popups()
        {
            var set = new HashSet<IntPtr>();
            uint explorer = Native.ExplorerPid();
            IntPtr w = IntPtr.Zero;
            while ((w = Native.FindWindowEx(IntPtr.Zero, w, "Xaml_WindowedPopupClass", null)) != IntPtr.Zero)
                if (Native.IsWindowVisible(w) && Native.PidOf(w) == explorer) set.Add(w);
            return set;
        }

        public static void PutAway(HashSet<IntPtr> before, Rectangle chevron, Func<bool> stop)
        {
            var near = Rectangle.Inflate(chevron, 300, 120);
            // The mouse is on ^: the tooltip may be the user's own.
            if (Native.GetCursorPos(out var p) && Rectangle.Inflate(chevron, 4, 4).Contains(p.X, p.Y)) return;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 1500 && !stop())       // the tooltip shows after a short delay
            {
                foreach (var w in Popups())
                {
                    if (before.Contains(w) || !Native.GetWindowRect(w, out var r)) continue;
                    if (!near.IntersectsWith(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom))) continue;
                    Native.ShowWindow(w, 0);
                    return;
                }
                Thread.Sleep(15);
            }
        }
    }
}
