using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace TrayFolder
{
    /// <summary>A tray icon that exists right now.</summary>
    internal sealed class TrayItem
    {
        public string Id = "";           // "reg:<key>" or "name:<first word>"
        public TrayEntry? Entry;
        public string? LiveName;         // button name in the ^ menu (hidden icons)
        public string Name = "";
        public bool Promoted;            // shown on the taskbar, not inside ^
        /// <summary>
        /// Windows lists this icon for a running program, but it was not among the icons last read inside ^
        /// (dragged there since, or the program hides its icon at times). Saved items still find it, and a
        /// click looks for it then; automatic folders and the add list leave it out.
        /// </summary>
        public bool Unseen;
        public string? Exe => Entry?.ExePath;
    }

    internal static class Catalog
    {
        /// <summary>
        /// Our own folder icons end their tooltip with this (invisible, zero width), so they are told apart
        /// from a program's icon whatever the user calls a folder ("Steam").
        /// </summary>
        public const string OwnMark = "\u200B\u200B";
        static bool IsOurs(string buttonName) => buttonName.Contains(OwnMark);

        /// <summary>Which registry entry is which button: entry index → button index, for the taskbar and for ^.</summary>
        static (Dictionary<int, int> Bar, Dictionary<int, int> Hidden) Link(List<TrayEntry> running, List<string> bar, List<string> hidden)
        {
            var barOf = new Dictionary<int, int>();
            var hidOf = new Dictionary<int, int>();
            void Pass(Dictionary<int, int> into, List<string> names, Func<TrayEntry, bool> which)
            {
                var es = Enumerable.Range(0, running.Count).Where(i => !barOf.ContainsKey(i) && !hidOf.ContainsKey(i) && which(running[i])).ToList();
                var taken = into.Values.ToHashSet();
                var bs = Enumerable.Range(0, names.Count).Where(b => !taken.Contains(b) && !IsOurs(names[b])).ToList();
                if (es.Count == 0 || bs.Count == 0) return;
                foreach (var (e, b) in Matcher.Assign(es.ConvertAll(i => running[i]), bs.ConvertAll(b => names[b])))
                    into[es[e]] = bs[b];
            }
            // Where Windows says the icon is first. Its "shown on the taskbar" flag can lag behind a drag,
            // so what is left over is then looked for in the other place.
            Pass(barOf, bar, e => e.Promoted);
            Pass(hidOf, hidden, e => !e.Promoted);
            Pass(barOf, bar, e => !e.Promoted);
            Pass(hidOf, hidden, e => e.Promoted);
            ByLook(running, hidOf, hidden, barOf);
            ByLook(running, barOf, bar, hidOf);
            return (barOf, hidOf);
        }

        /// <summary>
        /// The button of a tray icon among the names shown now, or -1. Tooltips change ("AltSnap (Off)" →
        /// "(On)"), so without the exact name the buttons are linked to all running programs again and the
        /// one that belongs to this icon is taken. The first word alone decides only when no other button
        /// shares it and no other program owns it: clicking nothing is better than clicking another program.
        /// </summary>
        public static int ButtonOf(TrayItem tray, List<string> names, bool onTaskbar, List<TrayEntry>? running = null)
        {
            var exact = Enumerable.Range(0, names.Count).Where(i => names[i] == tray.LiveName).ToList();
            if (exact.Count == 1) return exact[0];

            running ??= Entries();
            var none = new List<string>();
            var link = Link(running, onTaskbar ? names : none, onTaskbar ? none : names);
            var of = onTaskbar ? link.Bar : link.Hidden;
            if (tray.Entry != null)
            {
                int e = running.FindIndex(x => x.Key == tray.Entry.Key);
                if (e >= 0 && of.TryGetValue(e, out int b)) return b;
            }
            if (exact.Count > 1) return exact[0];            // two copies of one program: either
            string word = FirstWord(tray.LiveName ?? tray.Name);
            if (word.Length < 3) return -1;
            var same = Enumerable.Range(0, names.Count).Where(i => FirstWord(names[i]) == word).ToList();
            return same.Count == 1 && !of.ContainsValue(same[0]) ? same[0] : -1;
        }

        /// <summary>Running programs' tray entries, without our own.</summary>
        static List<TrayEntry> Entries() =>
            TrayRegistry.ReadRunning().Where(e => !string.Equals(e.ExePath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>
        /// Every tray icon that exists now. Linked to its program where possible; a button whose program is
        /// unknown is kept under its first word.
        /// </summary>
        /// <param name="liveNames">Button names read from ^, null when it was not read yet.</param>
        /// <param name="knownKeys">Hidden registry entries that existed when ^ was read (a newer one is simply not read yet).</param>
        public static List<TrayItem> TrayItems(List<string>? liveNames, List<string>? taskbarNames = null, ICollection<string>? knownKeys = null)
        {
            var running = Entries();
            var items = new List<TrayItem>();
            var bar = taskbarNames ?? new List<string>();
            var (barOf, hidOf) = Link(running, bar, liveNames ?? new List<string>());

            string NameFor(TrayEntry e, string? live)
            {
                // The live tooltip is current ("PowerToys v0.102") but some apps put a whole sentence there.
                string l = live == null ? "" : FirstLine(live);
                return l.Length is > 0 and <= 40 ? l : e.DisplayName;
            }

            // The ^ menu, in its order; buttons without an entry are kept by their name.
            if (liveNames == null)
            {
                foreach (var e in running.Where(e => !e.Promoted)) items.Add(new TrayItem { Id = "reg:" + e.Key, Entry = e, Name = e.DisplayName });
            }
            else
            {
                var entryOf = hidOf.ToDictionary(kv => kv.Value, kv => kv.Key);
                for (int b = 0; b < liveNames.Count; b++)
                {
                    if (IsOurs(liveNames[b])) continue;
                    if (entryOf.TryGetValue(b, out int ei))
                        items.Add(new TrayItem { Id = "reg:" + running[ei].Key, Entry = running[ei], LiveName = liveNames[b], Name = NameFor(running[ei], liveNames[b]) });
                    else
                        items.Add(new TrayItem { Id = "name:" + FirstWord(liveNames[b]), LiveName = liveNames[b], Name = FirstLine(liveNames[b]) });
                }
            }

            // The taskbar icons.
            foreach (var (ei, b) in barOf)
            {
                string l = FirstLine(bar[b]);
                items.Add(new TrayItem { Id = "reg:" + running[ei].Key, Entry = running[ei], Name = NameFor(running[ei], bar[b]), Promoted = true, LiveName = bar[b] });
            }

            // Entries seen nowhere. Started since the ^ menu was last read (it is read only while the user is
            // away): a real new icon. Otherwise maybe dragged since, maybe an icon the program took away, or
            // an old entry of a program that has a newer one: kept for saved items, marked Unseen.
            for (int i = 0; i < running.Count; i++)
            {
                if (barOf.ContainsKey(i) || hidOf.ContainsKey(i)) continue;
                var e = running[i];
                if (liveNames == null && !e.Promoted) continue;                 // listed above already
                bool fresh = !e.Promoted && liveNames != null && knownKeys != null && !knownKeys.Contains(e.Key);
                items.Add(new TrayItem { Id = "reg:" + e.Key, Entry = e, Name = e.DisplayName, Promoted = e.Promoted,
                                         Unseen = !fresh && (taskbarNames != null || !e.Promoted) });
            }
            return items;
        }

        /// <summary>
        /// Entries whose tooltip and exe say nothing about the button (Joule registers "Joule", its button says
        /// "ATK A9 Pro 80%"): paired by the picture. Windows keeps a snapshot of each entry's icon; the button's
        /// is captured live. An entry takes the button that looks clearly most like it, and only if that
        /// button looks clearly most like this entry too.
        /// </summary>
        static void ByLook(List<TrayEntry> running, Dictionary<int, int> into, List<string> names, Dictionary<int, int> other)
        {
            // Only buttons no entry has claimed, and only entries of programs not linked to a button yet
            // (Windows keeps entries for its own icons and for old icon ids; they are not candidates).
            var taken = into.Values.ToHashSet();
            var bs = Enumerable.Range(0, names.Count).Where(b => !taken.Contains(b) && !IsOurs(names[b]))
                .Select(b => (b, shape: LiveIcons.ShapeByName(names[b]))).Where(x => x.shape != null).ToList();
            if (bs.Count == 0) return;
            var linkedApps = into.Keys.Concat(other.Keys).Select(i => AppKey(running[i].ExePath)).ToHashSet();
            var es = new List<(int e, bool[] shape)>();
            for (int i = 0; i < running.Count; i++)
                if (!into.ContainsKey(i) && !other.ContainsKey(i) && !running[i].ExeStem.Equals("explorer", StringComparison.OrdinalIgnoreCase)
                    && !linkedApps.Contains(AppKey(running[i].ExePath)) && EntryShape(running[i]) is bool[] sh) es.Add((i, sh));
            const double Close = 0.7, Margin = 0.15;
            foreach (var (e, eshape) in es)
            {
                if (into.ContainsKey(e)) continue;
                var ranked = bs.Where(x => !into.ContainsValue(x.b)).Select(x => (x.b, o: LiveIcons.Overlap(eshape, x.shape!))).OrderByDescending(x => x.o).ToList();
                if (ranked.Count == 0) continue;
                var (b, o) = ranked[0];
                // clearly the best button for this entry, and this entry clearly the best for that button
                bool sure = o >= Close && (ranked.Count == 1 || o - ranked[1].o >= Margin);
                var bshape = bs.First(x => x.b == b).shape!;
                if (sure && es.Any(x => x.e != e && !into.ContainsKey(x.e) && o - LiveIcons.Overlap(x.shape, bshape) < Margin)) sure = false;
                if (!sure)
                {
                    if (o >= 0.5)
                        Log.WriteOnce($"nolook:{running[e].Key}:{names[b]}", $"tray entry {running[e].ExeStem} ('{running[e].Tooltip}') not linked by shape: " +
                            string.Join(", ", ranked.Take(3).Select(x => $"'{FirstLine(names[x.b])}' {x.o:0.00}")));
                    continue;
                }
                into[e] = b;
                Log.WriteOnce($"look:{running[e].Key}:{names[b]}", $"tray icon '{FirstLine(names[b])}' linked to {running[e].ExeStem} by its shape ({o:0.00})");
            }
        }

        static readonly Dictionary<string, bool[]?> EntryShapes = new();

        static bool[]? EntryShape(TrayEntry e)
        {
            lock (EntryShapes)
            {
                if (EntryShapes.TryGetValue(e.Key, out var s)) return s;
                try { using var bmp = e.Icon is Image img ? new Bitmap(img) : null; s = bmp != null ? LiveIcons.ShapeOf(bmp) : null; } catch { s = null; }
                return EntryShapes[e.Key] = s;
            }
        }

        /// <summary>
        /// The same program across updates: Store apps live in a folder per version
        /// ("…\WindowsApps\5319275A.WhatsAppDesktop_2.2645.101.0_x64__cv1g1gvanyjgm\WhatsApp.Root.exe"), and
        /// Windows registers a new tray entry for each version. The key drops the version.
        /// </summary>
        public static string AppKey(string? exe)
        {
            if (string.IsNullOrEmpty(exe)) return "";
            string p = exe.ToLowerInvariant();
            int wa = p.IndexOf(@"\windowsapps\");
            if (wa >= 0)
            {
                string rest = p.Substring(wa + 13);
                int slash = rest.IndexOf('\\');
                string pkg = slash > 0 ? rest.Substring(0, slash) : rest;
                int us = pkg.IndexOf('_');
                if (us > 0) pkg = pkg.Substring(0, us);
                return "pkg:" + pkg + "\\" + System.IO.Path.GetFileName(p);
            }
            // Squirrel-style installs (Element, Discord…): "…\app-1.12.36\Element.exe".
            return System.Text.RegularExpressions.Regex.Replace(p, @"\\app-[\d.]+\\", @"\app\");
        }

        /// <summary>The tray icon a saved item stands for, however it was added; null when there is none now.</summary>
        public static TrayItem? Find(List<TrayItem> trays, ItemDef d)
        {
            TrayItem? t = null;
            if (d.Tray != null) t = trays.FirstOrDefault(x => x.Id == d.Tray && Fits(d, x));
            // A program that was updated gets a new registry id; an app item had no id yet: by the program.
            if ((t == null || t.Unseen) && (d.Exe != null || d.App != null) && TrayForApp(trays.Where(x => Fits(d, x)), d.Exe, d.App) is TrayItem byApp
                && (t == null || !byApp.Unseen)) t = byApp;
            // Picked by hand, from a program that has nothing else in common with the item.
            if (t == null && d.TrayChosen) t = trays.Where(x => Fits(d, x)).OrderBy(x => x.Unseen).FirstOrDefault();
            if (t == null && !d.TrayChosen && d.Tray != null && d.Tray.StartsWith("name:"))
            {
                // Known by its first word only: good when one icon has it, a guess when several do.
                var same = trays.Where(x => FirstWord(x.LiveName ?? x.Name) == d.Tray.Substring(5) && Fits(d, x)).Take(2).ToList();
                if (same.Count == 1) t = same[0];
            }
            return t;
        }

        /// <summary>Whose icon it is: the program, or (program unknown) the icon's own id.</summary>
        public static string OwnerKey(TrayItem t) => t.Exe != null ? AppKey(t.Exe) : t.Id;

        /// <summary>
        /// May this icon stand for the saved item? Not when it belongs to another program: the remembered id
        /// can be a wrong one from before, and once the right program is known only that one counts (until it
        /// is gone from the disk: programs do move and rename their files).
        /// </summary>
        public static bool Fits(ItemDef d, TrayItem t)
        {
            if (d.NotTray != null && d.NotTray.Contains(OwnerKey(t))) return false;
            if (d.TrayChosen) return d.TrayExe != null ? AppKey(d.TrayExe) == AppKey(t.Exe) : d.Tray == t.Id;
            if (t.Exe == null || (d.Exe == null && d.App == null)) return true;
            int score = Running.Score(d.Exe, d.App, t.Exe);
            if (score == 3) return true;
            if (d.TrayExe != null && AppKey(d.TrayExe) == AppKey(t.Exe)) return true;
            return score > 0 && (d.TrayExe == null || !System.IO.File.Exists(d.TrayExe));
        }

        /// <summary>Remembers the icon's current id and program in the saved item. True when something changed.</summary>
        public static bool Relink(ItemDef d, TrayItem t)
        {
            bool changed = false;
            if (d.Tray != t.Id && !(t.Id.StartsWith("name:") && d.Tray != null && !d.Tray.StartsWith("name:"))) { d.Tray = t.Id; changed = true; }
            if (t.Exe != null && (d.Exe == null || (d.Exe != t.Exe && AppKey(d.Exe) == AppKey(t.Exe)))) { d.Exe = t.Exe; changed = true; }
            if (t.Exe != null && d.TrayExe != t.Exe)
            {
                Log.Write($"the tray icon of '{d.Title ?? t.Name}' is the one of {t.Exe}");
                d.TrayExe = t.Exe;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// The tray icon belonging to an app however it was added (its exe, a shortcut, a Start menu entry,
        /// a launcher): the best <see cref="Running.Score"/>; among folder matches the one nearest the folder.
        /// </summary>
        public static TrayItem? TrayForApp(IEnumerable<TrayItem> trays, string? exe, string? app)
        {
            TrayItem? best = null; int bestScore = 0;
            foreach (var t in trays)
            {
                int s = Running.Score(exe, app, t.Exe);
                if (s > bestScore
                    || (s == bestScore && s > 0 && best!.Unseen && !t.Unseen)                       // a seen icon first
                    || (s == bestScore && s == 1 && best != null && best.Unseen == t.Unseen && t.Exe!.Length < best.Exe!.Length)) { best = t; bestScore = s; }
            }
            return best;
        }

        public static string FirstLine(string s) { int i = s.IndexOfAny(new[] { '\r', '\n' }); return (i < 0 ? s : s.Substring(0, i)).Trim(); }
        public static string FirstWord(string s) => new string(s.Trim().TakeWhile(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }
}
