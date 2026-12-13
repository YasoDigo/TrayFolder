using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Interop.UIAutomationClient;

namespace TrayFolder
{
    /// <summary>The tray icons shown on the taskbar itself: their names, places and looks, read cheaply (nothing opens).</summary>
    internal sealed class TaskbarIcons
    {
        readonly CUIAutomation _uia;
        IUIAutomationElement? _root;
        DateTime _rootAt;
        string? _print;
        int _forgotten;

        public TaskbarIcons(CUIAutomation uia) { _uia = uia; }

        static IntPtr Bar => Native.FindWindow("Shell_TrayWnd", null);

        /// <summary>
        /// The taskbar's tray buttons. Searching the whole taskbar (every app button too) is costly, so the
        /// part holding the tray buttons is found once a minute; each look then asks explorer once for all
        /// buttons with name and place (a UIA cache request) instead of once per button and property.
        /// </summary>
        public List<OverflowButton> Buttons()
        {
            IntPtr bar = Bar;
            if (bar == IntPtr.Zero) return new();
            var cond = _uia.CreatePropertyCondition(Uia.AutomationId, "NotifyItemIcon");
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (_root == null || (DateTime.Now - _rootAt).TotalSeconds > 60)
                    {
                        _root = FindRoot(bar, cond);
                        _rootAt = DateTime.Now;
                        _print = null;
                    }
                    var req = _uia.CreateCacheRequest();
                    req.AddProperty(Uia.Name);
                    req.AddProperty(Uia.BoundingRectangle);
                    var arr = _root.FindAllBuildCache(TreeScope.TreeScope_Descendants, cond, req);
                    var list = new List<OverflowButton>(arr.Length);
                    for (int j = 0; j < arr.Length; j++)
                    {
                        var el = arr.GetElement(j);
                        var r = el.CachedBoundingRectangle;
                        list.Add(new OverflowButton { El = el, Name = (el.CachedName ?? "").Trim(), Rect = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom) });
                    }
                    if (list.Count > 0 || attempt > 0) return list;
                }
                catch { }                                  // explorer restarted: find the part again
                _root = null;
            }
            return new();
        }

        /// <summary>The smallest part of the taskbar that holds every tray button (the taskbar itself if unsure).</summary>
        IUIAutomationElement FindRoot(IntPtr bar, IUIAutomationCondition cond)
        {
            var top = _uia.ElementFromHandle(bar);
            try
            {
                var all = top.FindAll(TreeScope.TreeScope_Descendants, cond);
                if (all.Length == 0) return top;
                var walker = _uia.ControlViewWalker;
                var node = walker.GetParentElement(all.GetElement(0));
                for (int up = 0; up < 6 && node != null; up++)
                {
                    if (node.FindAll(TreeScope.TreeScope_Descendants, cond).Length == all.Length) return node;
                    node = walker.GetParentElement(node);
                }
            }
            catch { }
            return top;
        }

        /// <summary>Takes the icons' looks; when the icon area is unchanged since the last look, only notes that they were seen.</summary>
        public List<string> Capture(Dictionary<string, Bitmap> into)
        {
            var buttons = Buttons();
            string? print = Print(Bar, buttons);
            int forgotten = LiveIcons.Forgotten;
            if (print != null && print == _print && forgotten == _forgotten) LiveIcons.Touch(buttons.Select(b => b.Name));
            else
            {
                IconCapture.Stable(Bar, buttons, into, firstWait: 0, stop: () => false);
                _print = print;
                _forgotten = forgotten;
            }
            return buttons.ConvertAll(b => b.Name);
        }

        /// <summary>A short hash of the tray icon area as drawn now, plus the names; null when unreadable.</summary>
        static string? Print(IntPtr bar, List<OverflowButton> buttons)
        {
            try
            {
                if (buttons.Count == 0 || !Native.GetWindowRect(bar, out var wr)) return null;
                var window = Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
                var area = Rectangle.Intersect(buttons.Select(b => b.Rect).Aggregate(Rectangle.Union), window);
                if (area.Width <= 0 || area.Height <= 0) return null;
                // The taskbar is on screen: copying just the icon area from the screen is far cheaper than
                // having explorer draw the whole taskbar. Auto-hidden: take the part out of a full picture.
                Pixels part;
                if (System.Windows.Forms.Screen.AllScreens.Any(s => s.Bounds.Contains(window)))
                {
                    using var shot = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                    part = Pixels.From(shot);
                }
                else
                {
                    using var full = Pixels.Print(bar, out _);
                    if (full == null) return null;
                    area.Offset(-wr.Left, -wr.Top);
                    using var cut = full.Clone(area, full.PixelFormat);
                    part = Pixels.From(cut);
                }
                return part.Fingerprint() + "|" + area + "|" + string.Join("\u0001", buttons.Select(b => b.Name));
            }
            catch { return null; }
        }
    }
}
