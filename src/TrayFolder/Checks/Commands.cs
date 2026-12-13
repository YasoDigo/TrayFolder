using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>
    /// Command-line checks: each does one thing, writes to the log or a file, and ends. The user's settings
    /// are never changed by them.
    /// </summary>
    internal static class Commands
    {
        /// <summary>False when the arguments are no check (the app then starts normally).</summary>
        public static bool Run(string[] args)
        {
            if (args.Length == 0) return false;
            int at = Array.IndexOf(args, "--lang");       // --lang en|tr: for pictures in either language
            if (at > 0 && at + 1 < args.Length) Lang.Choose(args[at + 1]);
            string? a1 = args.ElementAtOrDefault(1), a2 = args.ElementAtOrDefault(2), a3 = args.ElementAtOrDefault(3);
            switch (args[0])
            {
                case "--selftest": SelfTest.Run(); return true;
                case "--click" when a1 != null: Click(a1, args); return true;
                case "--capture" when a1 != null: Capture(a1); return true;
                case "--dump": Dump(); return true;
                case "--preview" when a1 != null: Previews.RenderPreview(a1, onlyFolders: args.Contains("--only-folders")); return true;
                case "--marks" when a1 != null: Previews.RenderMarks(a1, a2, args.Skip(3).ToArray()); return true;
                case "--menu" when a1 != null: Menu(a1); return true;
                case "--icon" when a3 != null: Icon(args); return true;
                case "--notes": Notes(); return true;
                case "--bench": Bench(); return true;
                default: return false;
            }
        }

        /// <summary>Runs a job on the ^ worker, with a message loop beside it.</summary>
        static void WithOverflow(Action<Overflow> job)
        {
            var form = new Form { ShowInTaskbar = false, WindowState = FormWindowState.Minimized, Opacity = 0 };
            Overflow? ov = null;
            form.Load += (_, _) =>
            {
                ov = new Overflow();
                ov.Run(() => { try { job(ov); } finally { form.BeginInvoke(form.Close); } });
            };
            Application.Run(form);
            ov?.Dispose();
        }

        /// <summary>--click NAME [--right] [--bar] [--at X Y]: clicks one icon the same way the panel does.</summary>
        static void Click(string name, string[] args)
        {
            bool right = args.Contains("--right"), bar = args.Contains("--bar");
            var at = Cursor.Position;
            int xi = Array.IndexOf(args, "--at");
            if (xi >= 0 && xi + 2 < args.Length) at = new Point(int.Parse(args[xi + 1]), int.Parse(args[xi + 2]));
            int Pick(List<string> names) => names.FindIndex(x => x.Contains(name, StringComparison.OrdinalIgnoreCase));
            WithOverflow(ov =>
            {
                Log.Write($"--click '{name}' right={right} at={at}");
                // The program as the panel would know it.
                string? exe = Catalog.TrayItems(null).FirstOrDefault(t => t.Entry != null && Matcher.Score(t.Entry, name) >= 40)?.Exe;
                bool ok = bar ? ov.ActivateOnTaskbar(Pick, right, at, exe) : ov.Activate(Pick, right, at, exe).ok;
                Log.Write($"--click result: {ok} (program: {exe ?? "unknown"})");
            });
        }

        /// <summary>--capture DIR: saves every live tray icon as it looks now.</summary>
        static void Capture(string dir) => WithOverflow(ov =>
        {
            Directory.CreateDirectory(dir);
            int i = 0;
            void Save(Dictionary<string, Bitmap> icons)
            {
                foreach (var kv in icons)
                {
                    string safe = string.Concat(Catalog.FirstLine(kv.Key).Where(char.IsLetterOrDigit));
                    kv.Value.Save(Path.Combine(dir, $"{i++:00}_{(safe.Length > 30 ? safe[..30] : safe)}.png"));
                }
            }
            ov.CaptureHidden(userHere: true, (icons, _) => Save(icons));
            Save(ov.CaptureTaskbar(out _));
        });

        /// <summary>--dump: reads the live lists and logs what every folder resolves to.</summary>
        static void Dump() => WithOverflow(ov =>
        {
            var names = ov.ListNames();
            var settings = Settings.Load();
            settings.NoSave = true;
            var trays = Catalog.TrayItems(names, ov.TaskbarNames());
            Log.Write("dump: tray icons now:");
            foreach (var t in trays)
                Log.Write($"dump:   {t.Id,-26} {(t.Promoted ? "taskbar" : "hidden ")}{(t.Unseen ? " unseen" : "")} '{t.Name}' exe={t.Exe} live='{Catalog.FirstLine(t.LiveName ?? "")}'");
            AppCatalog.LoadAsync().Wait();
            foreach (var f in settings.Folders)
            {
                Log.Write($"dump: folder '{f.Name}' auto={f.AutoHidden}");
                foreach (var p in FolderView.Resolve(settings, Array.Empty<AppNotes>(), f, trays))
                {
                    var how = Opener.Choose(p, out var target, out _);
                    Log.Write($"dump:   '{p.Name}' {(p.Tray == null ? "no tray icon" : (p.Tray.Promoted ? "taskbar " : "hidden ") + p.Tray.Id)}; double click: {how} {target}");
                }
            }
        });

        /// <summary>--menu OUT.png: the app's right-click menu, drawn off screen.</summary>
        static void Menu(string file)
        {
            var m = AppMenu.Build(true, "dim", () => { }, () => { }, () => { }, _ => { }, null, _ => { }, () => { }, () => { });
            DarkMenu.Relayout(m);
            m.Show(new System.Drawing.Point(-4000, -4000));
            using (var b = new System.Drawing.Bitmap(m.Width, m.Height))
            {
                m.DrawToBitmap(b, new System.Drawing.Rectangle(0, 0, m.Width, m.Height));
                b.Save(file);
            }
            m.Close();
        }

        /// <summary>--icon TARGET PX OUT.png: the icon the panel would draw for a program.</summary>
        static void Icon(string[] args)
        {
            AppCatalog.LoadAsync().Wait();
            string src = AppCatalog.IconSourceFor(args[1]) ?? args[1];
            Log.Write($"icon check: '{args[1]}' → source '{src}'");
            (AppCatalog.Icon(src, int.Parse(args[2])) ?? new Bitmap(1, 1)).Save(args[3]);
        }

        /// <summary>--notes: what is in the Action Center now (apps, counts, times; no text).</summary>
        static void Notes()
        {
            using var notes = new Notifications();
            System.Threading.Thread.Sleep(2500);
            foreach (var n in notes.Current)
                Log.Write($"notes: '{n.DisplayName}' {n.Aumid}  count={n.Count}  latest={n.Latest:yyyy-MM-dd HH:mm:ss}");
            Log.Write($"notes: {notes.Current.Count} apps");
        }

        /// <summary>--bench: how long the slow lookups take.</summary>
        static void Bench()
        {
            for (int i = 0; i < 2; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var reg = TrayRegistry.ReadRunning();
                Log.Write($"bench: registry {reg.Count} in {sw.ElapsedMilliseconds} ms"); sw.Restart();
                var apps = AppCatalog.List();
                Log.Write($"bench: apps {apps.Count} in {sw.ElapsedMilliseconds} ms"); sw.Restart();
                int n = 0; foreach (var a in apps) { if (n++ >= 30) break; AppCatalog.Icon(a.Target, 20)?.Dispose(); }
                Log.Write($"bench: 30 app icons in {sw.ElapsedMilliseconds} ms");
            }
        }
    }
}
