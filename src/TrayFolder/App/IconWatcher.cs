using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>
    /// What was last read from the taskbar and from ^. Never changed, only replaced by a newer one, and
    /// only the UI thread replaces and reads it: no part can see a half-updated list.
    /// </summary>
    internal sealed record TrayLook(
        List<string>? Hidden,             // button names inside ^, null = not read yet
        HashSet<string>? HiddenKeys,      // hidden registry entries that existed when they were read
        List<string>? Bar)                // and on the taskbar
    {
        public static readonly TrayLook Nothing = new(null, null, null);
    }

    /// <summary>
    /// Decides when the icons are read, and has them read. The taskbar ones: every few seconds (a picture
    /// of the taskbar, nothing opens). The ones inside ^ need the invisible menu opened, which takes the
    /// foreground for a moment: only when nothing owns the screen and the user is away from mouse,
    /// keyboard and controller (see <see cref="Quiet"/>), or when the user opened one of our folders.
    /// </summary>
    internal sealed class IconWatcher : IDisposable
    {
        readonly Overflow _overflow;
        readonly Func<bool> _pause;                    // our own windows are in use
        readonly Func<IReadOnlyList<AppNotes>> _notes;
        readonly Func<List<TrayItem>> _trays;
        readonly Action<Action> _ui;
        readonly Timer _timer;

        public TrayLook Look { get; private set; } = TrayLook.Nothing;
        public event Action? Changed;                  // Look was replaced (UI thread)

        DateTime _readAt = DateTime.MinValue, _triedAt, _newCheckAt, _barAt;
        int _fails;
        string? _quietWhy;

        public IconWatcher(Overflow overflow, Action<Action> ui, Func<bool> pause, Func<IReadOnlyList<AppNotes>> notes, Func<List<TrayItem>> trays)
        {
            _overflow = overflow; _ui = ui; _pause = pause; _notes = notes; _trays = trays;
            _timer = new Timer { Interval = 5000 };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        }

        void Tick()
        {
            _ = Quiet.PadUsedAt;                       // sample the controllers every tick, so no use is missed
            if (_overflow.Busy || _pause()) return;

            // A game, video or anything full screen: do nothing at all (not even read the taskbar, which
            // nobody sees now). Dots catch up when the screen is free again.
            string? taken = Quiet.ScreenTaken();
            if (taken != _quietWhy) { Log.Write(taken != null ? $"background work paused: {taken}" : "background work resumed"); _quietWhy = taken; }
            if (taken != null) return;

            if (_overflow.LeftOver) { _overflow.Run(_overflow.TidyLeftOver); return; }

            string? why = null;
            Cost.Measure("deciding", () => why = Quiet.WhyNotPeek() == null ? Reason() : null);
            if (why != null)
            {
                _triedAt = DateTime.Now;
                // Checked again on the worker, right before the menu would open (the user may be back by then).
                _overflow.Run(() => { if (Quiet.WhyNotPeek() == null) Cost.Measure("hidden icons", () => ReadHidden(why, userHere: false)); });
            }
            // Nobody is there: the taskbar can wait a little too.
            else if (Native.IdleMilliseconds() < 120_000 || (DateTime.Now - _barAt).TotalSeconds > 19)
                _overflow.Run(() => Cost.Measure("taskbar look", ReadBar));
            Cost.MaybeReport();
        }

        // ------------------------------------------------------------ reading (worker thread)

        void ReadBar()
        {
            LiveIcons.Update(_overflow.CaptureTaskbar(out var bar));
            _ui(() =>
            {
                _barAt = DateTime.Now;
                // The list of tray items is rebuilt only when something it is made of changed.
                if (Look.Bar == null || !bar.SequenceEqual(Look.Bar)) Set(Look with { Bar = bar });
            });
        }

        void ReadHidden(string why, bool userHere)
        {
            Log.Write("reading the hidden icons: " + why);
            _overflow.CaptureHidden(userHere, (pictures, names) =>
            {
                LiveIcons.Update(pictures);            // first: linking icons whose names say nothing uses their shapes
                if (names != null) Seen(names);
                else _ui(() => { if (++_fails == 2) Log.Write("^ would not open; trying less often until it works again"); });
            });
        }

        /// <summary>The names inside ^ were just read (also by a click). From any thread.</summary>
        public void Seen(List<string> names)
        {
            var keys = TrayRegistry.ReadRunning().Where(e => !e.Promoted).Select(e => e.Key).ToHashSet();
            _ui(() =>
            {
                _readAt = DateTime.Now;
                _fails = 0;
                Set(Look with { Hidden = names, HiddenKeys = keys });
            });
        }

        void Set(TrayLook look) { Look = look; Changed?.Invoke(); }

        // ------------------------------------------------------------ reading on demand

        /// <summary>Reads everything now, then calls back on the UI thread.</summary>
        public void ReadAll(string why, Action? done = null)
        {
            _triedAt = DateTime.Now;
            _overflow.Run(() =>
            {
                try { ReadBar(); ReadHidden(why, userHere: true); }
                finally { if (done != null) _ui(done); }
            });
        }

        /// <summary>
        /// A folder was just opened: its icons are read again with the panel open, and the tiles change as
        /// soon as the new pictures are in. The user looks at our panel, so the invisible menu interrupts
        /// nothing. False when there is no need.
        /// </summary>
        public bool ReadWhileOpen(Action done)
        {
            if (_overflow.Busy || (DateTime.Now - _readAt).TotalSeconds < 5 || Quiet.ScreenTaken() != null) return false;
            _triedAt = DateTime.Now;
            _overflow.Run(() =>
            {
                try { ReadHidden("the folder was opened", userHere: true); }
                finally { _ui(done); }
            });
            return true;
        }

        // ------------------------------------------------------------ when

        /// <summary>
        /// Why the icons inside ^ should be read now, or null. Opening that menu is the one costly step, so
        /// it follows events instead of a clock: a program with a hidden icon started (its look is taken
        /// once, on first sight), a notification arrived, or the user just left a program whose icon is
        /// hidden (its unread mark is gone, or its normal look is learned). A slow regular look catches
        /// apps that only change their icon.
        /// </summary>
        string? Reason()
        {
            var now = DateTime.Now;
            // A failed try is not repeated at once, and each further failure waits twice as long
            // (up to 30 min): with the screen off ^ does not open, and trying every 30 s all night helps nobody.
            if ((now - _triedAt).TotalSeconds < Math.Min(1800, 30 * Math.Pow(2, Math.Min(_fails, 6)))) return null;
            if (Look.Hidden == null) return "first look";
            double since = (now - _readAt).TotalSeconds;
            if (since < 10) return null;

            if (_notes().Any(n => n.Latest.LocalDateTime > _readAt)) return "a notification arrived";

            var (leftKey, leftAt) = AppActivity.LastLeft;
            if (leftKey != null && leftAt.LocalDateTime > _readAt && (now - leftAt.LocalDateTime).TotalSeconds < 50 + Quiet.IdleBeforePeek / 1000
                && _trays().Any(t => !t.Promoted && Catalog.AppKey(t.Exe) == leftKey))
                return "a program with a hidden icon was just used";

            // New programs: once a minute is enough (the panel itself always lists them when opened).
            if ((now - _newCheckAt).TotalSeconds >= 60 && Look.HiddenKeys != null)
            {
                _newCheckAt = now;
                if (TrayRegistry.ReadRunning().Any(e => !e.Promoted && !Look.HiddenKeys.Contains(e.Key))) return "a program with a hidden icon started";
            }
            return since > (Native.IdleMilliseconds() > 300_000 ? 600 : 120) ? "regular look" : null;
        }

        public void Dispose() => _timer.Dispose();
    }
}
