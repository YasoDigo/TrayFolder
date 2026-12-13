using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TrayFolder
{
    /// <summary>
    /// When the user last had each program in front (now, while it is in front). A notification older than that has been seen in
    /// the app itself (WhatsApp keeps its toasts in the Action Center after they are read there).
    /// </summary>
    internal static class AppActivity
    {
        static readonly Dictionary<string, DateTimeOffset> LastFront = new(StringComparer.OrdinalIgnoreCase);
        static IntPtr _hook;
        static string? _current;                // the program in front (as far as the events said)

        /// <summary>The program the user last switched away from (its AppKey) and when.</summary>
        public static (string Key, DateTimeOffset At) LastLeft { get; private set; }
        static Native.WinEventProc? _proc;      // kept alive: the hook calls it
        public static event Action? Changed;

        /// <summary>Starts watching (UI thread: the hook's events arrive on this thread's messages).</summary>
        public static void Start()
        {
            if (_hook != IntPtr.Zero) return;
            _proc = (h, ev, hwnd, idObject, idChild, thread, time) => OnForeground(hwnd);
            _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0,
                                           Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        }

        public static void Stop()
        {
            if (_hook != IntPtr.Zero) { Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        }

        static void OnForeground(IntPtr hwnd)
        {
            string? exe = Native.ExeOf(hwnd);
            if (exe == null) return;
            string key = Catalog.AppKey(exe);
            if (key.Length == 0) return;
            var now = DateTimeOffset.Now;
            lock (LastFront)
            {
                if (_current != null && _current != key)
                {
                    LastFront[_current] = now;                     // the one in front until now: used until now
                    LastLeft = (_current, now);
                }
                LastFront[key] = now;
                _current = key;
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// The last moment the program was in front: now while it is, else when the user left it
        /// (MinValue: not since Tray Folder started).
        /// </summary>
        public static DateTimeOffset Front(string? exe)
        {
            if (exe == null) return DateTimeOffset.MinValue;
            string key = Catalog.AppKey(exe);
            if (key.Length > 0 && Catalog.AppKey(Native.ExeOf(Native.GetForegroundWindow())) == key) return DateTimeOffset.Now;
            lock (LastFront) return LastFront.TryGetValue(key, out var t) ? t : DateTimeOffset.MinValue;
        }

        /// <summary>For tests.</summary>
        public static void MarkFront(string exe, DateTimeOffset at) { lock (LastFront) LastFront[Catalog.AppKey(exe)] = at; }

        // ------------------------------------------------------------ unread counts in tooltips

        static readonly Regex InBrackets = new(@"[\(\[]\s*(\d{1,4})\+?\s*[\)\]]", RegexOptions.CultureInvariant);                // "WhatsApp (3)", "[12]"
        static readonly Regex InWords = new(
            @"(?<![\w.,])(\d{1,4})\+?\s+((unread|new|okunmamış|yeni)\s*($|[^\w\s])|((unread|new|okunmamış|yeni)\s+)?(mesaj|message|notification|bildirim)\w*)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);                                                             // "5 unread", "2 yeni mesaj"

        /// <summary>
        /// The unread count an app writes into its tray tooltip ("WhatsApp (3)", "Discord - 5 unread"), or 0.
        /// A bare number in brackets counts only beside the program's own name: "Monitörler (2)" is a
        /// number of monitors. Versions ("21.27.6.532(c)"), percentages and years are not counts.
        /// </summary>
        /// <param name="program">The program's names (exe name, Start menu name).</param>
        public static int UnreadInName(string? name, params string?[] program)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            int best = 0;
            foreach (Match m in InWords.Matches(name)) best = Math.Max(best, Read(m));
            foreach (Match m in InBrackets.Matches(name))
            {
                if (m.Index > 0 && (char.IsDigit(name[m.Index - 1]) || name[m.Index - 1] == '.')) continue;
                if (IsProgramName(name.Remove(m.Index, m.Length), program)) best = Math.Max(best, Read(m));
            }
            return best;

            static int Read(Match m) => int.TryParse(m.Groups[1].Value, out int n) && n < 1900 ? n : 0;
        }

        /// <summary>Does the text carry one of the program's names ("WhatsApp " ↔ "WhatsApp.Root")?</summary>
        static bool IsProgramName(string text, string?[] program)
        {
            string t = Letters(text);
            foreach (var p in program)
            {
                if (p == null) continue;
                string full = Letters(p), first = Letters(p.Split('.', '-', '_', ' ')[0]);
                if ((full.Length >= 3 && t.Contains(full)) || (first.Length >= 4 && t.Contains(first)) || (t.Length >= 4 && full.Contains(t))) return true;
            }
            return false;
        }

        static string Letters(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }
}
