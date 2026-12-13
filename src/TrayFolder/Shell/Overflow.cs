using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using Interop.UIAutomationClient;

namespace TrayFolder
{
    /// <summary>A tray icon's button, in the ^ menu or on the taskbar.</summary>
    internal sealed class OverflowButton
    {
        public string Name = "";
        public Rectangle Rect;
        public IUIAutomationElement El = null!;

        public Rectangle LiveRect()
        {
            try { var r = El.CurrentBoundingRectangle; return Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom); } catch { return Rect; }
        }

        public void Press() => ((IUIAutomationInvokePattern)El.GetCurrentPattern(Uia.InvokePattern)).Invoke();
    }

    /// <summary>UI Automation's numbers.</summary>
    internal static class Uia
    {
        public const int BoundingRectangle = 30001, ControlType = 30003, Name = 30005, AutomationId = 30011, ClassName = 30012;
        public const int Button = 50000, InvokePattern = 10000;
    }

    /// <summary>
    /// Drives Windows' own ^ menu without showing it: opens it through UI Automation, makes it transparent
    /// and click-through the moment it appears, then presses the real icon inside it or takes its picture.
    /// Everything runs as jobs on one worker thread.
    ///
    /// The one rule that keeps the user's windows alive: after a click nothing here takes the front.
    /// Pressing ^ to close the menu did: Windows closes it by itself about half a second after a program
    /// came to the front, a press in that gap opened it again, and the pop-up the user had just opened
    /// lost the focus and closed.
    /// </summary>
    internal sealed class Overflow : IDisposable
    {
        readonly ShellEvents _events = new();
        readonly BlockingCollection<Action> _jobs = new();
        CUIAutomation _uia = null!;
        TaskbarIcons _bar = null!;
        IntPtr _flyout;
        volatile bool _hurry, _busy;

        public Overflow()
        {
            var worker = new Thread(WorkerLoop) { IsBackground = true, Name = "overflow" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        /// <summary>True while a job is running or waiting.</summary>
        public bool Busy => _busy || _jobs.Count > 0;

        /// <summary>
        /// The user did something new (opened a folder, clicked an item): a job that is only waiting
        /// (for an app's menu to close) stops waiting and tidies up now, so the next job can run.
        /// </summary>
        public void Hurry() { if (_busy) _hurry = true; }

        public void Run(Action job) { if (!_jobs.IsAddingCompleted) _jobs.Add(job); }

        void WorkerLoop()
        {
            _uia = new CUIAutomation();
            _bar = new TaskbarIcons(_uia);
            foreach (var job in _jobs.GetConsumingEnumerable())
            {
                _busy = true;
                _hurry = false;
                try
                {
                    _events.FollowExplorer();
                    _events.JobRunning = true;
                    job();
                }
                catch (Exception ex) { Log.Write("job failed: " + ex); }
                finally
                {
                    _events.Disarm();
                    _events.JobRunning = false;
                    // Never leave the user's own ^ menu invisible. If it is still open, it gets its look
                    // back the moment it closes (ShellEvents).
                    IntPtr h = _events.Flyout;
                    if (!FlyoutCloak.IsOpen(h)) FlyoutCloak.Reveal(h);
                    _busy = false;
                }
            }
        }

        // ------------------------------------------------------------ opening ^ unseen

        List<OverflowButton>? OpenHidden(Stopwatch sw)
        {
            IntPtr last = _events.Flyout;
            if (FlyoutCloak.IsOpen(last))
            {
                // Already open: pressing ^ would close it.
                FlyoutCloak.Conceal(_flyout = last);
                Log.Write("^ was already open, using it");
            }
            else
            {
                var chevron = FindChevron();
                if (chevron == null) { Log.Write("^ button not found"); return null; }
                // Known (hidden) window: make it transparent before it shows, so not even one frame is seen.
                if (last != IntPtr.Zero && Native.IsWindow(last)) FlyoutCloak.Conceal(last);
                _events.Arm();
                chevron.Press();
                bool shown = _events.FlyoutShown.Wait(1500);
                _events.Disarm();
                if (!shown) { Log.Write("^ did not open"); return null; }
                _flyout = _events.Flyout;
            }

            // XAML fills the buttons in a moment after the window exists.
            var root = _uia.ElementFromHandle(_flyout);
            var cond = _uia.CreatePropertyCondition(Uia.ControlType, Uia.Button);
            for (int i = 0; i < 40; i++)
            {
                var arr = root.FindAll(TreeScope.TreeScope_Descendants, cond);
                if (arr.Length > 0)
                {
                    var list = new List<OverflowButton>(arr.Length);
                    for (int j = 0; j < arr.Length; j++)
                    {
                        var b = new OverflowButton { El = arr.GetElement(j) };
                        b.Name = (b.El.CurrentName ?? "").Trim();
                        b.Rect = b.LiveRect();
                        list.Add(b);
                    }
                    Log.Write($"^ opened unseen: {list.Count} icons, {sw.ElapsedMilliseconds} ms");
                    return list;
                }
                Thread.Sleep(15);
            }
            Log.Write("^ has no buttons");
            CloseFlyout();
            return null;
        }

        OverflowButton? FindChevron()
        {
            IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return null;
            var cond = _uia.CreateAndCondition(
                _uia.CreatePropertyCondition(Uia.ClassName, "SystemTray.NormalButton"),
                _uia.CreatePropertyCondition(Uia.AutomationId, "SystemTrayIcon"));
            var el = _uia.ElementFromHandle(tray).FindFirst(TreeScope.TreeScope_Descendants, cond);
            return el == null ? null : new OverflowButton { El = el };
        }

        // ------------------------------------------------------------ closing it again

        bool FlyoutOpen => FlyoutCloak.IsOpen(_flyout);

        /// <summary>
        /// Closes ^ and leaves the front as it is (see the class comment): the menu's own window is told
        /// that Escape was pressed. Only if it does not listen, and no program is in front, ^ is pressed.
        /// </summary>
        void CloseFlyout()
        {
            var w = Stopwatch.StartNew();
            for (int attempt = 0; attempt < 3 && FlyoutOpen; attempt++)
            {
                FlyoutCloak.PostEscape(_flyout);
                WaitClosed(400);
            }
            string how = "quietly";
            if (FlyoutOpen && !Native.AppInFront() && FindChevron() is OverflowButton chevron)
            {
                how = "with ^";
                _events.Arm();                     // had it closed just now, this opens it again: unseen
                chevron.Press();
                WaitClosed(700);
                _events.Disarm();
            }
            Log.Write(FlyoutOpen ? "^ stays open unseen for now" : $"^ closed {how} ({w.ElapsedMilliseconds} ms)");
        }

        void WaitClosed(int ms)
        {
            var w = Stopwatch.StartNew();
            while (FlyoutOpen && w.ElapsedMilliseconds < ms) Thread.Sleep(15);
        }

        /// <summary>^ stayed open unseen (see <see cref="CloseFlyout"/>).</summary>
        public bool LeftOver => !Busy && FlyoutCloak.IsOpen(_events.Flyout) && FlyoutCloak.Concealed(_events.Flyout);

        /// <summary>A job: tries again to put such a left-over menu away.</summary>
        public void TidyLeftOver()
        {
            _flyout = _events.Flyout;
            if (FlyoutOpen && FlyoutCloak.Concealed(_flyout)) CloseFlyout();
        }

        // ------------------------------------------------------------ jobs: reading

        public List<string>? ListNames()
        {
            var buttons = OpenHidden(Stopwatch.StartNew());
            if (buttons == null) return null;
            CloseFlyout();
            return buttons.ConvertAll(b => b.Name);
        }

        public List<string> TaskbarNames() => _bar.Buttons().ConvertAll(b => b.Name);

        /// <summary>The taskbar icons as they look now, by button name. Nothing opens.</summary>
        public Dictionary<string, Bitmap> CaptureTaskbar(out List<string> names)
        {
            var result = new Dictionary<string, Bitmap>();
            names = _bar.Capture(result);
            return result;
        }

        /// <summary>The icons inside ^ as they look now, by button name.</summary>
        /// <param name="userHere">The user is in our own panel and waits for fresh pictures: their mouse
        /// moving there is no reason to stop, only a click (Hurry) is.</param>
        /// <param name="ready">Gets the pictures and the names (null when ^ could not be read) as soon as
        /// they are there, before the last tidying up.</param>
        public void CaptureHidden(bool userHere, Action<Dictionary<string, Bitmap>, List<string>?> ready)
        {
            var sw = Stopwatch.StartNew();
            var result = new Dictionary<string, Bitmap>();
            // Never while the user has ^ open: it would turn invisible under their mouse.
            IntPtr open = _events.Flyout;
            if (FlyoutCloak.IsOpen(open) && !FlyoutCloak.Concealed(open)) { ready(result, null); return; }

            IntPtr before = Native.GetForegroundWindow();
            var popups = LeftTooltip.Popups();
            var buttons = OpenHidden(sw);
            if (buttons != null)
            {
                // The user touched the mouse or keyboard while ^ opened: give the keyboard back at once;
                // the pictures can wait for the next quiet moment.
                if (userHere || Native.IdleMilliseconds() >= sw.ElapsedMilliseconds)
                    IconCapture.Stable(_flyout, buttons, result, firstWait: 250, stop: () => _hurry);
                else Log.Write("the user came back while ^ was open: closed it without pictures");
                CloseFlyout();
            }
            // Give the front back only if Windows' tray still has it (a window the user went to meanwhile
            // keeps it), and only to a window that is still there (our panel may be gone).
            if (before != IntPtr.Zero && Native.GetForegroundWindow() != before && Native.ExplorerInFront() && Native.IsWindowVisible(before))
                Native.SetForegroundWindow(before);
            if (buttons != null) Log.Write($"took {result.Count} hidden icons in {sw.ElapsedMilliseconds} ms");
            ready(result, buttons?.ConvertAll(b => b.Name));
            if (FindChevron() is OverflowButton c) LeftTooltip.PutAway(popups, c.LiveRect(), () => _hurry);
        }

        // ------------------------------------------------------------ jobs: clicking

        /// <summary>Clicks the real icon inside ^.</summary>
        /// <param name="pick">Chooses the button from the names now in the menu (-1 = none).</param>
        /// <param name="at">Where the user clicked: the app's menu is moved there.</param>
        /// <param name="exe">The icon's program, when known.</param>
        public (bool ok, List<string>? names) Activate(Func<List<string>, int> pick, bool right, Point at, string? exe)
        {
            var sw = Stopwatch.StartNew();
            var buttons = OpenHidden(sw);
            if (buttons == null) return (false, null);
            var names = buttons.ConvertAll(b => b.Name);
            bool ok = Click(buttons, pick(names), right, at, exe, sw);
            CloseFlyout();
            return (ok, names);
        }

        /// <summary>Clicks an icon that is shown on the taskbar itself: ^ is not needed.</summary>
        public bool ActivateOnTaskbar(Func<List<string>, int> pick, bool right, Point at, string? exe)
        {
            _flyout = IntPtr.Zero;
            var buttons = _bar.Buttons();
            return Click(buttons, pick(buttons.ConvertAll(b => b.Name)), right, at, exe, Stopwatch.StartNew());
        }

        /// <summary>Presses the button and stays until the program's answer (menu, window) needs ^ no more.</summary>
        bool Click(List<OverflowButton> buttons, int idx, bool right, Point at, string? exe, Stopwatch sw)
        {
            if (idx < 0) { Log.Write("the icon is not among: " + string.Join(" ; ", buttons.ConvertAll(b => Catalog.FirstLine(b.Name)))); return false; }
            var target = buttons[idx];
            var click = new ClickWatch(exe, right, at);
            _events.Begin(click);
            try
            {
                Native.AllowSetForegroundWindow(0xFFFFFFFF);          // the program may bring its window to the front
                if (!right) target.Press();
                else
                {
                    // Focus the icon (verified, so the key cannot land in another window) and press the menu key.
                    target.El.SetFocus();
                    Thread.Sleep(60);
                    if (_uia.CompareElements(_uia.GetFocusedElement(), target.El) == 0) { Log.Write("focus did not reach the icon; menu key not sent"); return false; }
                    MousePin.Hold(target.LiveRect(), () => click.Reacted);
                    Native.TapKey(0x5D);                              // VK_APPS
                }
                Log.Write($"{(right ? "right" : "left")} click on '{Catalog.FirstLine(target.Name)}' at {sw.ElapsedMilliseconds} ms");
                Follow(click, right);
                return true;
            }
            finally { _events.End(); }
        }

        /// <summary>
        /// Waits for the program's answer. A classic menu hangs on ^: closing ^ would close it, so it is
        /// waited out. A window only has to be in front; what comes later comes without our help.
        /// </summary>
        void Follow(ClickWatch click, bool right)
        {
            bool inFlyout = _flyout != IntPtr.Zero;
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < (right ? 1500 : 700) && !_hurry && !click.Reacted && !(inFlyout && (!FlyoutOpen || Native.AppInFront()))) Thread.Sleep(15);
            // A program may take the front a moment before its menu is announced.
            if (!click.Reacted) { w.Restart(); while (w.ElapsedMilliseconds < 200 && !_hurry && !click.MenuSeen) Thread.Sleep(15); }

            if (click.Reacted && right) { Thread.Sleep(60); click.Replace(); }
            if (click.MenuSeen)
            {
                _events.StopWatchingWindows();
                w.Restart();
                while (w.ElapsedMilliseconds < 120_000 && !_hurry && (click.MenuOpen || click.PopupOpen)) Thread.Sleep(40);
                Log.Write($"the app's menu closed after {w.ElapsedMilliseconds} ms{(_hurry ? " (the user clicked something else)" : "")}");
                return;
            }
            IntPtr win = click.Window;
            if (win == IntPtr.Zero) { Log.Write(Native.AppInFront() ? "a program came to the front" : "no menu or window seen"); return; }
            Log.Write($"the app showed a window ({Native.ClassOf(win)})");
            // It usually takes the front itself. One that did not would never notice a click outside it.
            w.Restart();
            while (w.ElapsedMilliseconds < 250 && !_hurry && Native.ExplorerInFront()) Thread.Sleep(15);
            bool activates = (Native.GetWindowLong(win, Native.GWL_EXSTYLE) & Native.WS_EX_NOACTIVATE) == 0;
            if (Native.ExplorerInFront() && FlyoutCloak.IsOpen(win) && activates && !_hurry)
                Log.Write("brought it to the front: " + Native.SetForegroundWindow(win));
        }

        public void Dispose()
        {
            _hurry = true;
            _jobs.CompleteAdding();
            Native.ClipCursor(IntPtr.Zero);
            _events.Dispose();
        }
    }
}
