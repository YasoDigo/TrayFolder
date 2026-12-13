using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>
    /// Window events from explorer and the clicked program, on a thread of their own: the ^ menu is made
    /// invisible the moment it appears even while our own windows are busy drawing. Follows explorer when
    /// it restarts.
    /// </summary>
    internal sealed class ShellEvents : IDisposable
    {
        readonly Thread _thread;
        readonly ManualResetEventSlim _ready = new(false);
        readonly Native.WinEventProc _proc;
        readonly List<IntPtr> _hooks = new();
        SynchronizationContext _ctx = null!;
        ApplicationContext _loop = null!;
        IntPtr _showHook, _menuHook;
        uint _explorer;

        volatile IntPtr _flyout;
        volatile bool _armed;
        volatile ClickWatch? _click;

        /// <summary>Set when ^ appears while armed (already made invisible).</summary>
        public readonly ManualResetEventSlim FlyoutShown = new(false);

        /// <summary>The ^ menu's window (it exists all the time, mostly hidden), or zero.</summary>
        public IntPtr Flyout => _flyout;

        /// <summary>True while a job is using the menu: its look is then the job's business.</summary>
        public volatile bool JobRunning;

        public ShellEvents()
        {
            _proc = OnEvent;
            _thread = new Thread(Loop) { IsBackground = true, Name = "shell events" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.Wait();
        }

        void Loop()
        {
            _ctx = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(_ctx);
            _loop = new ApplicationContext();
            Attach();
            _ready.Set();
            Application.Run(_loop);
            foreach (var h in _hooks) Native.UnhookWinEvent(h);
            SetClickHooks(false);
        }

        void Attach()
        {
            foreach (var h in _hooks) Native.UnhookWinEvent(h);
            _hooks.Clear();
            _explorer = Native.ExplorerPid();
            _flyout = FlyoutCloak.Find(_explorer);
            if (_flyout != IntPtr.Zero && !JobRunning && FlyoutCloak.Reveal(_flyout)) Log.Write("repaired a ^ menu left invisible by an earlier run");
            if (_explorer != 0)
                _hooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_CREATE, Native.EVENT_OBJECT_HIDE, IntPtr.Zero, _proc, _explorer, 0, Native.WINEVENT_OUTOFCONTEXT));
        }

        /// <summary>Called before each job: explorer may have restarted since (its windows and process are new then).</summary>
        public void FollowExplorer()
        {
            uint now = Native.ExplorerPid();
            if (now == 0 || now == _explorer) return;
            Log.Write("explorer restarted: watching the new one");
            _ctx.Send(_ => Attach(), null);
        }

        // ------------------------------------------------------------ ^ is about to open

        public void Arm() { FlyoutShown.Reset(); _armed = true; }
        public void Disarm() => _armed = false;

        // ------------------------------------------------------------ one click

        /// <summary>Start watching what a program does with a click. The hooks see every program, so they exist only now.</summary>
        public void Begin(ClickWatch click)
        {
            _click = click;
            _ctx.Send(_ => SetClickHooks(true), null);
        }

        /// <summary>The click was answered: windows that appear from now on are not its answer.</summary>
        public void StopWatchingWindows() => _ctx.Post(_ => { if (_showHook != IntPtr.Zero) { Native.UnhookWinEvent(_showHook); _showHook = IntPtr.Zero; } }, null);

        public void End()
        {
            _click = null;
            _ctx.Post(_ => { if (_click == null) SetClickHooks(false); }, null);
        }

        void SetClickHooks(bool on)
        {
            if (_showHook != IntPtr.Zero) Native.UnhookWinEvent(_showHook);
            if (_menuHook != IntPtr.Zero) Native.UnhookWinEvent(_menuHook);
            _showHook = _menuHook = IntPtr.Zero;
            if (!on) return;
            const uint flags = Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS;
            _showHook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, 0, 0, flags);
            _menuHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_MENUPOPUPSTART, Native.EVENT_SYSTEM_MENUPOPUPEND, IntPtr.Zero, _proc, 0, 0, flags);
        }

        // ------------------------------------------------------------ events (this thread)

        void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hook == _menuHook)
            {
                if (ev == Native.EVENT_SYSTEM_MENUPOPUPSTART) _click?.OnMenuStart(hwnd); else _click?.OnMenuEnd(hwnd);
                return;
            }
            if (idObject != 0 || hwnd == IntPtr.Zero) return;
            if (hook == _showHook) { _click?.OnShow(hwnd); return; }

            if (Native.ClassOf(hwnd) != FlyoutCloak.FlyoutClass) return;
            _flyout = hwnd;                              // remembered even when the user opened it
            if (ev == Native.EVENT_OBJECT_HIDE || !_armed)
            {
                // Closed, or opened by the user: nothing of ours may be left on it (a running job puts
                // its own traces away when it ends).
                if (!JobRunning) FlyoutCloak.Reveal(hwnd);
                return;
            }
            FlyoutCloak.Conceal(hwnd);
            FlyoutShown.Set();
        }

        public void Dispose()
        {
            _ctx.Post(_ => _loop.ExitThread(), null);
            _thread.Join(1000);
            FlyoutCloak.Reveal(_flyout);
        }
    }
}
