using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>
    /// TrayFolder.exe --selftest: checks matching, re-linking, settings conversion and every editor
    /// action on made-up data (nothing is saved, the user's settings are not touched). Results go to the log.
    /// </summary>
    internal static class SelfTest
    {
        static int _pass, _fail;

        static void Check(string what, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Log.Write($"selftest {(ok ? "ok  " : "FAIL")} {what}{(ok || detail.Length == 0 ? "" : " — " + detail)}");
        }

        /// <summary>What the app does each time the icons were read: learn, then show.</summary>
        static List<PanelItem> View(Settings s, IReadOnlyList<AppNotes> notes, FolderDef f, List<TrayItem> trays)
        {
            FolderView.Learn(s, trays);
            foreach (var p in FolderView.Resolve(s, notes, f, trays, withOpen: false)) Badges.Learn(s, p);
            return FolderView.Resolve(s, notes, f, trays);
        }

        /// <summary>Finds an item's icon and remembers it, like the app does.</summary>
        static TrayItem? Link(List<TrayItem> trays, ItemDef d, ref bool healed)
        {
            var t = Catalog.Find(trays, d);
            if (t != null && Catalog.Relink(d, t)) healed = true;
            return t;
        }

        static TrayEntry Entry(string key, string exe, string tip = "", bool promoted = false) =>
            new() { Key = key, ExePath = exe, Tooltip = tip, Promoted = promoted };

        static TrayItem Tray(TrayEntry e, string? live = null) =>
            new() { Id = "reg:" + e.Key, Entry = e, LiveName = live, Name = Catalog.FirstLine(live ?? e.DisplayName), Promoted = e.Promoted };

        const string WaOld = @"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_2.2640.100.0_x64__cv1g1gvanyjgm\WhatsApp.Root.exe";
        const string WaNew = @"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_2.2645.101.0_x64__cv1g1gvanyjgm\WhatsApp.Root.exe";
        const string ElOld = @"C:\Users\u\AppData\Local\element-desktop\app-1.12.36\Element.exe";
        const string ElNew = @"C:\Users\u\AppData\Local\element-desktop\app-1.12.40\Element.exe";

        public static void Run()
        {
            Log.Write("selftest: start");
            Lang.Choose("tr");
            try
            {
                MatcherTests();
                LinkTests();
                SettingsTests();
                FolderTests();
                NotificationTests();
                IconChangeTests();
                NameAndFrontTests();
                OpenTests();
                EditorTests();
                RightProgramTests();
                SettingsFileTests();
                OpenerTests();
                ClickWatchTests();
                OwnFolderTests();
                IconPageTests();
                ThemeTests();
                LanguageTests();
            }
            catch (Exception ex) { Check("no exception", false, ex.ToString()); }
            Log.Write($"selftest: {_pass} ok, {_fail} failed");
        }

        /// <summary>The app's icon follows the taskbar's colour. Windows' own setting is not touched.</summary>
        static void ThemeTests()
        {
            static int Brightness(System.Drawing.Icon i) { using var b = i.ToBitmap(); return b.GetPixel(b.Width / 2, b.Height * 3 / 4).R; }
            foreach (int px in new[] { 16, 20, 24, 32, 48 })
            {
                var white = Theme.AppIcon(false, px); var dark = Theme.AppIcon(true, px);
                Check($"app icon: {px} px, white and dark", white.Width == px && dark.Width == px && Brightness(white) > 240 && Brightness(dark) < 60);
            }

            var real = TaskbarTheme.Light;
            bool light = false; int told = 0;
            try
            {
                TaskbarTheme.Light = () => light;
                TaskbarTheme.Changed += () => told++;
                TaskbarTheme.Watch();
                using var form = new EditorForm(Fresh(), () => new(), (_, _) => new(), () => { });
                IntPtr Button() => Native.SendMessage(form.Handle, 0x7F, 1, 0);      // WM_GETICON, big
                int px = 24 * form.DeviceDpi / 96;
                Check("app icon: white on a dark taskbar's button", Button() == Theme.AppIcon(false, px).Handle);

                // What Windows sends to everyone when the colour mode is switched, sent to this process only.
                void Tell()
                {
                    for (IntPtr h = IntPtr.Zero; (h = Native.FindWindowEx(IntPtr.Zero, h, null, null)) != IntPtr.Zero;)
                        if (Native.PidOf(h) == Environment.ProcessId && Native.ClassOf(h).Contains("BroadcastEventWindow")) Native.SendMessage(h, 0x1A, 0, 0);   // Windows refuses to post this one
                    for (int i = 0; i < 30; i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                }
                Tell();
                Check("theme: another setting changed, nothing to do", told == 0);
                light = true; Tell(); Tell();
                Check("theme: turned light, told once", told == 1, told.ToString());
                form.TaskbarChanged(); System.Windows.Forms.Application.DoEvents();
                Check("app icon: dark on a light taskbar's button, title bar stays white",
                    Button() == Theme.AppIcon(true, px).Handle && Native.SendMessage(form.Handle, 0x7F, 0, 0) != Button());
            }
            finally { TaskbarTheme.Light = real; }
        }

        /// <summary>In English nothing Turkish is left on the screen (and the other way round nothing is missing).</summary>
        static void LanguageTests()
        {
            static IEnumerable<string> Texts(System.Windows.Forms.Control c) =>
                c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(Texts).Prepend(c.Text);
            static IEnumerable<string> Items(System.Windows.Forms.ToolStripItemCollection c) =>
                c.Cast<System.Windows.Forms.ToolStripItem>().SelectMany(i => i is System.Windows.Forms.ToolStripMenuItem m ? Items(m.DropDownItems).Prepend(i.Text ?? "") : new[] { i.Text ?? "" });
            List<string> All()
            {
                var s = new Settings { NoSave = true, Folders = { new FolderDef(), new FolderDef { Name = "x" } } };
                using var ed = new EditorForm(s, () => new(), (_, _) => new(), () => { });
                using var menu = AppMenu.Build(true, "dim", () => { }, () => { }, () => { }, _ => { }, null, _ => { }, () => { }, () => { });
                return Texts(ed).Concat(Items(menu.Items)).Concat(Theme.FolderGlyphs.Select(g => g.Name))
                    .Append(IconPage.Describe(new ItemDef(), null, false).Text).Append(s.Folders[0].Name).Where(t => t.Length > 0).ToList();
            }
            try
            {
                Lang.Choose("en"); var en = All();
                Lang.Choose("tr"); var tr = All();
                var left = en.Where(t => t != "Türkçe" && t.Any(c => "çğıöşüÇĞİÖŞÜ".Contains(c))).ToList();
                Check("language: nothing Turkish in English", left.Count == 0 && en.Contains("Exit") && en.Contains("Folder"), string.Join(" | ", left));
                Check("language: Turkish has the same texts", tr.Count == en.Count && tr.Contains("Çıkış") && tr.Contains("Klasör"), $"{tr.Count} / {en.Count}");
                Lang.Choose(null);
                Check("language: Windows' own when none is chosen", Lang.Turkish == (System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "tr" || System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr"));
            }
            finally { Lang.Choose("tr"); }
        }

        static void MatcherTests()
        {
            var el = Entry("1", ElNew);
            var wa = Entry("2", WaNew);
            var ks = Entry("3", @"C:\K\avpui.exe", "Kaspersky Standard 21.27");
            Check("Element without tooltip matches 'Element | depo'", Matcher.Score(el, "Element | depo") >= 40, Matcher.Score(el, "Element | depo").ToString());
            Check("WhatsApp.Root without tooltip matches 'WhatsApp'", Matcher.Score(wa, "WhatsApp") >= 40, Matcher.Score(wa, "WhatsApp").ToString());
            Check("Element does not match 'Kaspersky…'", Matcher.Score(el, "Kaspersky Standard 21.27.6") < 40);
            var ts = new TrayEntry { ExePath = @"C:\Program Files\Tailscale\tailscale-ipn.exe" };
            Check("tailscale-ipn without tooltip matches 'Tailscale: Connected.'", Matcher.Score(ts, "Tailscale: Connected. Click for options.") >= 40);
            // An icon whose picture changes fill and colour keeps its shape (Joule: empty grey → full yellow battery).
            using (var empty = new System.Drawing.Bitmap(16, 16))
            using (var full = new System.Drawing.Bitmap(16, 16))
            using (var square = new System.Drawing.Bitmap(16, 16))
            {
                using (var g = System.Drawing.Graphics.FromImage(empty)) g.DrawRectangle(System.Drawing.Pens.Gray, 1, 5, 13, 6);
                using (var g = System.Drawing.Graphics.FromImage(full)) g.FillRectangle(System.Drawing.Brushes.Gold, 1, 5, 14, 7);
                using (var g = System.Drawing.Graphics.FromImage(square)) g.FillRectangle(System.Drawing.Brushes.Gold, 3, 3, 10, 10);
                var a1 = LiveIcons.ShapeOf(empty)!; var a2 = LiveIcons.ShapeOf(full)!; var a3 = LiveIcons.ShapeOf(square)!;
                Check("shape: outline and filled battery alike", LiveIcons.Overlap(a1, a2) > 0.8, LiveIcons.Overlap(a1, a2).ToString("0.00"));
                Check("shape: battery and square differ", LiveIcons.Overlap(a1, a3) < 0.6, LiveIcons.Overlap(a1, a3).ToString("0.00"));
            }
            Check("Kaspersky matches its live tooltip", Matcher.Score(ks, "Kaspersky Standard 21.27.6.532(c)\nVeritabanı") >= 40);
            var map = Matcher.Assign(new[] { el, wa, ks }, new[] { "WhatsApp", "Kaspersky Standard 21.27.6", "Element | depo" });
            Check("assign pairs all three correctly", map.TryGetValue(0, out int a) && a == 2 && map.TryGetValue(1, out int b) && b == 0 && map.TryGetValue(2, out int c) && c == 1,
                string.Join(",", map.Select(kv => kv.Key + "→" + kv.Value)));
        }

        static void LinkTests()
        {
            Check("AppKey: WhatsApp versions are the same app", Catalog.AppKey(WaOld) == Catalog.AppKey(WaNew), Catalog.AppKey(WaOld));
            Check("AppKey: Element versions are the same app", Catalog.AppKey(ElOld) == Catalog.AppKey(ElNew), Catalog.AppKey(ElOld));
            Check("AppKey: different apps differ", Catalog.AppKey(WaNew) != Catalog.AppKey(ElNew));

            var trays = new List<TrayItem> { Tray(Entry("new-wa", WaNew), "WhatsApp"), Tray(Entry("el", ElNew), "Element | depo") };

            bool healed = false;
            var d1 = new ItemDef { Tray = "name:element" };
            var t1 = Link(trays, d1, ref healed);
            Check("old name id finds Element", t1?.Id == "reg:el");
            Check("…and is re-linked to the registry id with its exe", healed && d1.Tray == "reg:el" && d1.Exe == ElNew, $"{d1.Tray} {d1.Exe}");

            healed = false;
            var d2 = new ItemDef { Tray = "reg:old-wa", Exe = WaOld };
            var t2 = Link(trays, d2, ref healed);
            Check("WhatsApp after an update (new id) is still found", t2?.Id == "reg:new-wa");
            Check("…and is re-linked to the new id", healed && d2.Tray == "reg:new-wa");

            healed = false;
            var d3 = new ItemDef { Tray = "reg:gone", Exe = @"C:\x\notrunning.exe" };
            Check("a program that is not running finds nothing", Link(trays, d3, ref healed) == null && !healed);

            healed = false;
            var d4 = new ItemDef { App = @"shell:AppsFolder\5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App" };
            Check("Store app item finds its tray icon by package", Link(trays, d4, ref healed)?.Id == "reg:new-wa");
        }

        static void SettingsTests()
        {
            var s = Settings.Parse("{\"Order\":[\"reg:1\",\"reg:2\",\"reg:3\"],\"Excluded\":[\"reg:2\"],\"Labels\":{\"reg:3\":\"Üç\"},\"AddNew\":true}");
            var f = s.Folders.FirstOrDefault();
            Check("v1 file becomes one automatic folder", s.Folders.Count == 1 && f!.AutoHidden);
            Check("v1 order kept, excluded left out", f != null && string.Join(",", f.Items.Select(i => i.Tray)) == "reg:1,reg:3");
            Check("v1 custom name kept", f != null && f.Items.Last().Label == "Üç");
            var json = System.Text.Json.JsonSerializer.Serialize(s);
            var back = Settings.Parse(json);
            Check("v2 round trip", back.Folders.Count == 1 && back.Folders[0].Items.Count == 2 && !json.Contains("NoSave"));
        }

        static Settings Fresh()
        {
            var s = new Settings { NoSave = true };
            s.Folders.Add(new FolderDef { Name = "Gizli", AutoHidden = true });
            s.Folders.Add(new FolderDef { Name = "Mesaj" });
            return s;
        }

        static List<TrayItem> FakeTrays() => new()
        {
            Tray(Entry("k", @"C:\K\avpui.exe", "Kaspersky"), "Kaspersky"),
            Tray(Entry("s", @"D:\Steam\steam.exe", "Steam"), "Steam"),
            Tray(Entry("wa", WaNew), "WhatsApp"),
            Tray(Entry("tb", @"C:\T\thunderbird.exe", "Thunderbird", promoted: true)),
        };

        static void FolderTests()
        {
            var s = Fresh();
            var trays = FakeTrays();
            var auto = View(s, Array.Empty<AppNotes>(), s.Folders[0], trays);
            Check("automatic folder shows the 3 hidden icons, not the taskbar one", auto.Count == 3 && auto.All(p => p.Id.StartsWith("auto:")),
                string.Join(",", auto.Select(p => p.Name)));
            s.Folders[1].Items.Add(new ItemDef { Tray = "reg:old-wa", Exe = WaOld });
            auto = View(s, Array.Empty<AppNotes>(), s.Folders[0], trays);
            Check("an icon placed in another folder (even under an old id) leaves the automatic folder", auto.Count == 2 && auto.All(p => p.Name != "WhatsApp"),
                string.Join(",", auto.Select(p => p.Name)));
            var msg = View(s, Array.Empty<AppNotes>(), s.Folders[1], trays);
            Check("…and shows in its folder with its icon", msg.Count == 1 && msg[0].Tray?.Id == "reg:wa");
            s.Folders[1].Items.Add(new ItemDef { Tray = "reg:gone", Exe = @"C:\x\gone.exe" });
            s.Folders[1].Items.Add(new ItemDef { App = @"C:\x\tool.exe", Title = "Tool" });
            msg = View(s, Array.Empty<AppNotes>(), s.Folders[1], trays);
            Check("a tray icon of a closed program is hidden, an app item stays", msg.Count == 2 && msg[1].Name == "Tool" && msg[1].Tray == null,
                string.Join(",", msg.Select(p => p.Name)));
            Check("taskbar icon item resolves as a taskbar icon",
                Catalog.Find(trays, new ItemDef { Tray = "reg:tb" })?.Promoted == true);
        }

        static System.Drawing.Bitmap Icon16(System.Drawing.Color c, bool dot)
        {
            var b = new System.Drawing.Bitmap(16, 16);
            using var g = System.Drawing.Graphics.FromImage(b);
            g.Clear(c);
            if (dot) g.FillRectangle(System.Drawing.Brushes.Red, 11, 0, 5, 5);
            return b;
        }

        static void IconChangeTests()
        {
            var s = Fresh();
            var steam = Tray(Entry("st", @"D:\Steam\steam.exe", "Steam"), "Steamtest");
            var trays = new List<TrayItem> { steam };
            s.Folders[1].Items.Add(new ItemDef { Tray = "reg:st", Exe = @"D:\Steam\steam.exe" });
            List<PanelItem> Show() => View(s, Array.Empty<AppNotes>(), s.Folders[1], trays);

            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = Icon16(System.Drawing.Color.Blue, false) });
            var p = Show()[0];
            Check("first sight of an icon: no dot, the look is remembered", p.Badge == 0 && s.SeenIcon.ContainsKey(p.Id));
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = Icon16(System.Drawing.Color.Blue, false) });
            Check("same icon again: still no dot", Show()[0].Badge == 0);
            var nudged = Icon16(System.Drawing.Color.Blue, false);
            nudged.SetPixel(0, 0, System.Drawing.Color.Transparent); nudged.SetPixel(15, 15, System.Drawing.Color.FromArgb(120, 0, 0, 255));
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = nudged });
            Check("a couple of edge pixels differ: no dot", Show()[0].Badge == 0);
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = Icon16(System.Drawing.Color.Blue, true) });
            p = Show()[0];
            Check("the app puts a dot on its icon: our dot shows", p.Badge == 1 && p.IconChanged);
            s.DismissedIcon[p.Id] = LiveIcons.For(steam)!.Sig;   // what a click does
            Check("after opening it: no dot (even though the app's dot is still there)", Show()[0].Badge == 0);
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = Icon16(System.Drawing.Color.Blue, false) });
            Check("the app clears its dot: no dot", Show()[0].Badge == 0 && !s.DismissedIcon.ContainsKey(p.Id));
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = Icon16(System.Drawing.Color.Blue, true) });
            Check("a new dot later: our dot shows again", Show()[0].Badge == 1);
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Steamtest"] = Icon16(System.Drawing.Color.Blue, false) });
            Check("read in the app without opening it here: dot goes away", Show()[0].Badge == 0);

            // The first sight caught the icon with news on it: using the program puts it right.
            var s2 = Fresh();
            var fl = Tray(Entry("fl", @"D:\Fluxer\fluxtest.exe", "Fluxtest"), "Fluxtest");
            s2.Folders[1].Items.Add(new ItemDef { Tray = "reg:fl", Exe = @"D:\Fluxer\fluxtest.exe" });
            List<PanelItem> Show2() => View(s2, Array.Empty<AppNotes>(), s2.Folders[1], new List<TrayItem> { fl });
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Fluxtest"] = Icon16(System.Drawing.Color.Green, true) });
            Show2();
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Fluxtest"] = Icon16(System.Drawing.Color.Green, false) });
            Check("first sight had news on it: the plain icon looks 'changed' at first", Show2()[0].Badge == 1);
            AppActivity.MarkFront(@"D:\Fluxer\fluxtest.exe", DateTimeOffset.Now.AddSeconds(-20));
            Check("seen right after the program was used: plain look learned, no dot", Show2()[0].Badge == 0);
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Fluxtest"] = Icon16(System.Drawing.Color.Green, true) });
            AppActivity.MarkFront(@"D:\Fluxer\fluxtest.exe", DateTimeOffset.Now.AddMinutes(-10));
            Check("news later (long after use): dot shows", Show2()[0].Badge == 1);

            var noExe = Tray(Entry("ne", "", "NoExeTest"), "NoExeTest");
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["NoExeTest"] = Icon16(System.Drawing.Color.Blue, false) });
            var np = new PanelItem { Id = "reg:ne", Name = "NoExeTest", Tray = noExe };
            Check("with no sharp app icon, the live icon is what the panel draws", np.IconAt(16).GetPixel(2, 10).B > 200);
        }

        static void OpenTests()
        {
            bool M(string? app, string? exe, params string[] run) => Running.Matches(new PanelItem { App = app, Exe = exe }, run);
            Check("open: same exe", M(null, @"D:\Program Files\Steam\steam.exe", @"d:\program files\steam\STEAM.exe"));
            Check("open: other program not", !M(null, @"D:\Program Files\Steam\steam.exe", @"C:\Windows\explorer.exe"));
            var company = Running.CompanyOf;
            Running.CompanyOf = _ => "Rockstar Games";
            Check("open: launcher starts sub folder program", M(@"shell:AppsFolder\D:\Program Files\Rockstar\LauncherPatcher.exe", null, @"D:\Program Files\Rockstar\Launcher\Launcher.exe"));
            Running.CompanyOf = company;
            Check("open: shared Program Files root not", !M(null, @"D:\Program Files\tool.exe", @"D:\Program Files\Steam\steam.exe"));
            Check("open: Store app by package", M(@"shell:AppsFolder\Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App", null,
                  @"C:\Program Files\WindowsApps\Microsoft.GamingApp_2612.1001.12.0_x64__8wekyb3d8bbwe\XboxPcApp.exe"));
            Check("open: desktop app id ↔ exe name", M(@"shell:AppsFolder\ElectronicArts.EADesktop", null, @"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe"));
            Check("open: GOG id ↔ exe name", M(@"shell:AppsFolder\GogCom.GalaxyClient.Main", null, @"C:\Program Files (x86)\GOG Galaxy\GalaxyClient.exe"));
            Check("open: app id not from unrelated exe", !M(@"shell:AppsFolder\ElectronicArts.EADesktop", null, @"C:\Windows\explorer.exe"));
            Check("open: tray icon counts", Running.IsOpen(new PanelItem { Tray = new TrayItem() }));
            // A running program with a tray icon registered with Windows is open even when that icon was not
            // seen on the taskbar or in ^ (the user just dragged it from one to the other). Uses this machine.
            var trayRun = Running.TrayPaths().FirstOrDefault(p => Running.WindowPaths().All(w => !w.Equals(p, StringComparison.OrdinalIgnoreCase)));
            if (trayRun != null)
            {
                Check("open: windowless tray program open though its icon was not seen", Running.IsOpen(new PanelItem { Exe = trayRun }));
                Log.Write("selftest:   (checked with " + trayRun + ")");
            }
            // An icon dragged into ^ after the last read: not among the buttons read, but known. It must stay
            // linked to its saved item (else the tile looks closed and clicks start the program again).
            var hiddenNow = TrayRegistry.ReadRunning().Where(e => !e.Promoted && e.ExePath.Length > 0).ToList();
            if (hiddenNow.Count > 0)
            {
                var all = Catalog.TrayItems(new List<string>(), null, hiddenNow.Select(e => e.Key).ToList());
                var e0 = hiddenNow[0];
                var t0 = all.FirstOrDefault(t => t.Entry?.Key == e0.Key);
                Check("unseen hidden icon kept, marked unseen", t0 != null && t0.Unseen);
                bool healed = false;
                Check("unseen hidden icon found for its saved item", Link(all, new ItemDef { Exe = e0.ExePath }, ref healed) != null);
            }
            Check("open: windowless non-tray program not", !Running.IsOpen(new PanelItem { Exe = @"C:\Windows\System32\svchost.exe" }));

            // The tray icon of an item, however it was added.
            TrayItem T(string exe) => new TrayItem { Id = "reg:" + exe, Name = System.IO.Path.GetFileNameWithoutExtension(exe),
                                                    Entry = new TrayEntry { ExePath = exe } };
            var trays = new List<TrayItem>
            {
                T(@"C:\Users\u\AppData\Local\element-desktop\app-1.12.36\Element.exe"),
                T(@"C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe"),
                T(@"D:\Program Files\Steam\steam.exe"),
                T(@"D:\Program Files\Steam\steamapps\common\Game\game.exe"),
            };
            Check("tray: Element from its Start menu stub", Catalog.TrayForApp(trays, @"C:\Users\u\AppData\Local\element-desktop\Element.exe", null) == trays[0]);
            Check("tray: EA from its app id", Catalog.TrayForApp(trays, null, @"shell:AppsFolder\ElectronicArts.EADesktop") == trays[1]);
            Check("tray: Steam itself, not a game in its folder", Catalog.TrayForApp(trays, @"D:\Program Files\Steam\steam.exe", null) == trays[2]);
            Check("tray: unrelated exe gets none", Catalog.TrayForApp(trays, @"D:\Tools\x\x.exe", null) == null);

            bool h = false;
            var stale = new ItemDef { Tray = "reg:old-id", Exe = @"C:\Users\u\AppData\Local\element-desktop\app-1.12.30\Element.exe" };
            Check("link: stale tray id + older version still finds the icon", Link(trays, stale, ref h) == trays[0] && h && stale.Tray == trays[0].Id
                  && stale.Exe == trays[0].Exe);
            h = false;
            var byApp = new ItemDef { App = @"shell:AppsFolder\ElectronicArts.EADesktop" };
            Check("link: Start menu item gets the tray id remembered", Link(trays, byApp, ref h) == trays[1] && byApp.Tray == trays[1].Id);

            // Never opening ^ while the screen is taken: the checks run and answer something sane.
            string? why = Quiet.WhyNotPeek();
            Check("quiet: check runs", true, why ?? "free");
        }

        static void NameAndFrontTests()
        {
            Check("tooltip counts are read", AppActivity.UnreadInName("WhatsApp (3)", "WhatsApp.Root") == 3 && AppActivity.UnreadInName("Discord - 5 unread") == 5
                                             && AppActivity.UnreadInName("Fluxer · 2 yeni mesaj") == 2 && AppActivity.UnreadInName("Slack [12]", "slack") == 12);
            Check("versions, percentages and plain names are not counts",
                  AppActivity.UnreadInName("Kaspersky Standard 21.27.6.532(c)") == 0 && AppActivity.UnreadInName("Joule ATK A9 Pro 86%") == 0
                  && AppActivity.UnreadInName("EarTrumpet 20 Kulaklıklar (USB)") == 0 && AppActivity.UnreadInName("WhatsApp") == 0
                  && AppActivity.UnreadInName("PowerToys v0.102.3290") == 0 && AppActivity.UnreadInName("Monster Control (2026)", "MonsterControl.Tray") == 0);

            var s = Fresh();
            const string exe = @"C:\Users\u\AppData\Local\Chat\chat.exe";
            var chat = Tray(Entry("ch", exe, "Chat"), "Chat (2)");
            var trays = new List<TrayItem> { chat };
            s.Folders[1].Items.Add(new ItemDef { Tray = "reg:ch", Exe = exe });
            List<PanelItem> Show(IReadOnlyList<AppNotes>? notes = null) => View(s, notes ?? Array.Empty<AppNotes>(), s.Folders[1], trays);

            var p = Show()[0];
            Check("a count in the tooltip shows a dot", p.Badge == 2 && p.BadgeWhy!.Contains("okunmamış"));
            s.DismissedName[p.Id] = "Chat (2)";   // what a click does
            Check("opened with that tooltip: no dot", Show()[0].Badge == 0);
            chat.LiveName = "Chat (3)";
            Check("a new message raises the count: dot again", Show()[0].Badge == 3);
            chat.LiveName = "Chat";
            Check("count gone: no dot, dismissal forgotten", Show()[0].Badge == 0 && !s.DismissedName.ContainsKey(p.Id));

            var note = new[] { new AppNotes { Aumid = exe, DisplayName = "Chat", Count = 1, Latest = DateTimeOffset.Now.AddMinutes(-1) } };
            Check("an Action Center notification shows a dot", Show(note)[0].Badge == 1);
            AppActivity.MarkFront(exe, DateTimeOffset.Now);
            Check("after the app was in front (read there): no dot", Show(note)[0].Badge == 0);
            note[0].Latest = DateTimeOffset.Now.AddSeconds(5);
            Check("a newer notification after that: dot again", Show(note)[0].Badge == 1);
        }

        static void NotificationTests()
        {
            var notes = new List<AppNotes>
            {
                new() { Aumid = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", DisplayName = "WhatsApp", Count = 2 },
                new() { Aumid = "im.riot.app", DisplayName = "Element", Count = 1 },
                new() { Aumid = "Steam", DisplayName = "Steam", Count = 1 },
            };
            Check("WhatsApp tray icon gets WhatsApp's notifications (by package)", Notifications.For(notes, null, WaNew, "WA")?.Count == 2);
            Check("Element with a live tooltip name gets Element's", Notifications.For(notes, null, ElNew, "Element | depo")?.DisplayName == "Element");
            Check("Element item named by the user still gets them (by exe)", Notifications.For(notes, null, ElNew, "Sohbet")?.DisplayName == "Element");
            Check("an unrelated app gets none", Notifications.For(notes, null, @"C:\K\avpui.exe", "Kaspersky") == null);
            Check("'Steamy' does not take Steam's", Notifications.For(notes, null, null, "Steamy") == null);
        }

        // ------------------------------------------------------------ editor actions (window never shown)

        static T Get<T>(object o, string field) =>
            (T)o.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o)!;
        static object? Call(object o, string method, params object[] args) =>
            o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                null, args.Select(a => a.GetType()).ToArray(), null)!.Invoke(o, args);

        static void EditorTests()
        {
            var s = Fresh();
            var trays = FakeTrays();
            int applied = 0;
            using var ed = new EditorForm(s, () => trays, (f, t) => View(s, Array.Empty<AppNotes>(), f, t), () => applied++);
            var gizli = s.Folders[0]; var mesaj = s.Folders[1];
            List<ItemRow> Rows() => Get<List<ItemRow>>(Get<TileGrid>(ed, "_items"), "_rows");
            ItemRow Row(string name) => Rows().First(r => r.P.Name == name);

            Call(ed, "Select", gizli);
            Check("editor lists the 3 automatic icons", Rows().Count == 3 && Rows().All(r => r.Auto), string.Join(",", Rows().Select(r => r.P.Name)));

            Call(ed, "Rename", Row("Steam"), "Oyunlar");
            Check("renaming an automatic icon makes it a fixed item with the name",
                gizli.Items.Count == 1 && gizli.Items[0].Label == "Oyunlar" && Rows().Count == 3 && Rows()[0].P.Name == "Oyunlar" && !Rows()[0].Auto,
                string.Join(",", Rows().Select(r => r.P.Name + (r.Auto ? "*" : ""))));

            var order = Rows().ToList();
            var last = order.Last(); order.Remove(last); order.Insert(0, last); last.Auto = false;
            Call(ed, "OnReordered", order);
            Check("dragging the last icon to the top fixes the order",
                gizli.Items.Count == 2 && Rows()[0].P.Name == last.P.Name && Rows()[1].P.Name == "Oyunlar",
                string.Join(",", Rows().Select(r => r.P.Name + (r.Auto ? "*" : ""))));

            var remaining = Rows().First(r => r.Auto);
            string movedName = remaining.P.Name;
            Call(ed, "MoveTo", remaining, mesaj);
            Check("moving an automatic icon to another folder", mesaj.Items.Count == 1 && Rows().All(r => r.P.Name != movedName),
                string.Join(",", Rows().Select(r => r.P.Name)));

            Call(ed, "Remove", Row("Oyunlar"));
            Check("removing a fixed icon from the automatic folder keeps it out", !gizli.Items.Any(i => i.Label == "Oyunlar") && gizli.Excluded.Contains("reg:s") && Rows().All(r => r.P.Name != "Steam"),
                $"excluded={string.Join(",", gizli.Excluded)} rows={string.Join(",", Rows().Select(r => r.P.Name))}");

            Call(ed, "Select", mesaj);
            Check("the moved icon shows in the other folder", Rows().Count == 1 && Rows()[0].P.Name == movedName);
            Call(ed, "Remove", Rows()[0]);
            Check("removing it from a normal folder empties the folder", mesaj.Items.Count == 0 && Rows().Count == 0 && mesaj.Excluded.Count == 0);
            Call(ed, "Select", gizli);
            Check("…and it comes back to the automatic folder", Rows().Any(r => r.P.Name == movedName && r.Auto));

            System.Collections.IList LibraryChoices() => Get<System.Collections.IList>(Get<Library>(ed, "_library"), "_all");
            Call(ed, "Select", mesaj);
            int trayChoices() { int n = 0; foreach (var c in LibraryChoices()) if ((string)c.GetType().GetField("Section")!.GetValue(c)! == "tray") n++; return n; }
            Check("add list offers all 4 running tray icons for an empty folder", trayChoices() >= 4, trayChoices().ToString());
            Call(ed, "Add", new ItemDef { Tray = "reg:wa", Exe = WaNew });
            Check("add list leaves out what the folder already holds", trayChoices() == 3, trayChoices().ToString());
            Check("an added icon shows as a tile", Rows().Count == 1, Rows().Count.ToString());

            // Menus: open and close the item menu twice (the crash came from disposing it while closing).
            Call(ed, "Select", gizli);
            var menu = Get<ContextMenuStrip>(ed, "_itemMenu");
            for (int i = 0; i < 2; i++)
            {
                Call(ed, "ShowItemMenu", Rows()[0], new System.Drawing.Point(-3000, -3000));
                Application.DoEvents();
                menu.Close();
                Application.DoEvents();
            }
            Check("item menu opens and closes twice without being disposed", !menu.IsDisposed);

            var timer = Get<Timer>(ed, "_applyTimer");
            Check("changes are saved once things are quiet (pending now)", timer.Enabled);
        }

        // ------------------------------------------------------------ never the wrong program

        static void RightProgramTests()
        {
            var one = Entry("od", @"C:\Program Files\Microsoft OneDrive\OneDrive.exe", "Microsoft OneDrive");
            var teams = Entry("te", @"C:\Program Files\Teams\ms-teams.exe", "Microsoft Teams");
            var run = new List<TrayEntry> { one, teams };
            var tTeams = Tray(teams, "Microsoft Teams | Kanal");
            int B(TrayItem t, params string[] names) => Catalog.ButtonOf(t, names.ToList(), false, run);
            Check("click: exact name", B(tTeams, "Microsoft OneDrive", "Microsoft Teams | Kanal") == 1);
            Check("click: tooltip changed, still its own button", B(tTeams, "Microsoft OneDrive", "Microsoft Teams | Toplantı") == 1);
            Check("click: its icon is gone → nothing, not the other Microsoft program", B(tTeams, "Microsoft OneDrive", "Steam") == -1);
            var alt = Tray(Entry("al", @"C:\A\as.exe"), "AltSnap (Off)");
            Check("click: changed tooltip without a known program", B(alt, "Steam", "AltSnap (On)") == 1);
            Check("click: two candidates → nothing", B(alt, "AltSnap (On)", "AltSnap Beta") == -1);
            Check("match: whole words only", !Matcher.HasWords("openvpngui", "vpn") && Matcher.HasWords("vpn: bağlı", "vpn") && Matcher.HasWords("my vpn", "vpn"));

            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Intel Grafik"] = Icon16(System.Drawing.Color.Blue, false) });
            Check("picture: no other program's with the same first word", LiveIcons.For(Tray(Entry("iw", @"C:\I\wifi.exe"), "Intel Wifi")) == null);
            var tail = Tray(Entry("tl", @"C:\T\tail.exe"), "Tail: on");
            LiveIcons.Update(new Dictionary<string, System.Drawing.Bitmap> { ["Tail: on"] = Icon16(System.Drawing.Color.Green, false) });
            _ = LiveIcons.For(tail);
            tail.LiveName = "Tail: off";
            Check("picture: its own last one while the tooltip changes", LiveIcons.For(tail) != null);

            // A folder named like a program: the program's icon stays in the list, ours is left out.
            var names = new List<string> { "Zzprogram", "Zzprogram" + Catalog.OwnMark };
            var list = Catalog.TrayItems(names);
            Check("a folder named like a program hides nothing", list.Count(t => t.LiveName != null) == 1 && list.Any(t => t.LiveName == "Zzprogram"));
        }

        // ------------------------------------------------------------ the settings file

        static void SettingsFileTests()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TrayFolderTest-" + Environment.ProcessId);
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, "settings.json"), bak = file + ".bak";
            try
            {
                var s = new Settings();
                s.Folders.Add(new FolderDef { Name = "Bir" });
                s.SaveTo(file, bak);
                s.Folders.Add(new FolderDef { Name = "İki" });
                s.SaveTo(file, bak);
                Check("settings: saved and read back", Settings.LoadFrom(file, bak).Folders.Count == 2 && !System.IO.File.Exists(file + ".tmp"));
                System.IO.File.WriteAllText(file, System.IO.File.ReadAllText(file).Substring(0, 40));
                var back = Settings.LoadFrom(file, bak);
                Check("settings: half a file → the version before it", back.Folders.Count == 1 && back.Folders[0].Name == "Bir", string.Join(",", back.Folders.Select(f => f.Name)));
                Check("settings: the damaged file is kept aside", System.IO.Directory.GetFiles(dir, "*.broken-*").Length == 1);
                System.IO.File.WriteAllText(file, ""); System.IO.File.WriteAllText(bak, "null");
                Check("settings: both damaged → a fresh start, both kept", Settings.LoadFrom(file, bak).Folders.Count == 1 && System.IO.Directory.GetFiles(dir, "*.broken-*").Length >= 2);
            }
            finally { System.IO.Directory.Delete(dir, true); }

            var p = Fresh();
            p.Folders[1].Items.Add(new ItemDef { Id = "kept", Tray = "reg:s" });
            foreach (var id in new[] { "kept", "gone", "auto:reg:new", "auto:reg:old" })
            {
                p.Seen[id] = id.EndsWith("old") ? DateTimeOffset.Now.AddDays(-40) : DateTimeOffset.Now;
                p.SeenIcon[id] = p.DismissedIcon[id] = p.DismissedName[id] = "x";
            }
            p.Prune();
            Check("leftovers of removed items are forgotten", string.Join(",", p.Seen.Keys.OrderBy(k => k)) == "auto:reg:new,kept" && p.SeenIcon.Count == 2 && p.DismissedName.Count == 2,
                string.Join(",", p.Seen.Keys));

            // Looking changes nothing.
            var q = Fresh();
            q.Folders[1].Items.Add(new ItemDef { Tray = "reg:old-wa", Exe = WaOld });
            string before = System.Text.Json.JsonSerializer.Serialize(q);
            FolderView.Resolve(q, Array.Empty<AppNotes>(), q.Folders[1], FakeTrays());
            Check("showing a folder changes no setting", System.Text.Json.JsonSerializer.Serialize(q) == before);
        }

        // ------------------------------------------------------------ double click

        static void OpenerTests()
        {
            bool F(string line, string exe) => Opener.RunsAFile(line, exe, _ => true);
            Check("host: AutoHotkey with a script", F("\"C:\\AHK\\AutoHotkey64.exe\" \"D:\\tools\\my keys.ahk\"", @"C:\AHK\AutoHotkey64.exe"));
            Check("host: python with a relative script", F("pythonw.exe tray.pyw --quiet", @"C:\Py\pythonw.exe"));
            Check("not a host: switches only", !F("\"D:\\Steam\\steam.exe\" -silent --minimized /tray", @"D:\Steam\steam.exe"));
            Check("not a host: a config file", !F("app.exe --config \"C:\\x\\app.json\"", @"C:\x\app.exe"));
            Check("part of Windows is never started", Opener.OnlyByCommandLine(System.IO.Path.Combine(Environment.SystemDirectory, "SecurityHealthSystray.exe")));
            var known = new List<AppInfo>
            {
                new() { Name = "Ubisoft Connect", Exe = @"D:\Program Files\Ubi\UbisoftConnect.exe", Target = @"shell:AppsFolder\D:\Program Files\Ubi\UbisoftConnect.exe" },
                new() { Name = "Steam", Exe = @"D:\Steam\steam.exe", Target = @"shell:AppsFolder\D:\Steam\steam.exe" },
            };
            Check("double click: the Start menu entry of the same exe", Opener.StartMenuTarget(null, @"D:\Steam\steam.exe", known) == known[1].Target);
            Check("double click: …or of the same folder", Opener.StartMenuTarget(@"D:\Program Files\Ubi\upc.exe", @"D:\Program Files\Ubi\upc.exe", known) == known[0].Target);
            Check("double click: a program without one is not started again", Opener.StartMenuTarget(@"D:\Tools\Bright.exe", @"D:\Tools\Bright.exe", known) == null);
            Check("double click: a game below Steam's folder does not start Steam", Opener.StartMenuTarget(null, @"D:\Steam\steamapps\g\game.exe", known) == null);
            Check("counts: a number of things is not unread messages", AppActivity.UnreadInName("Monitörler (2)", "DisplayTool") == 0 && AppActivity.UnreadInName("2 yeni cihaz", "DeviceTool") == 0);
        }

        // ------------------------------------------------------------ whose menu is it

        static void ClickWatchTests()
        {
            // Explorer's window stands for "another program's menu".
            IntPtr foreign = Native.FindWindow("Shell_TrayWnd", null);
            var w = new ClickWatch(@"C:\x\clicked.exe", right: true, System.Drawing.Point.Empty);
            w.OnMenuStart(foreign);
            Check("a menu of another program is not the answer to our click", !w.MenuSeen && !w.MenuOpen);
            w = new ClickWatch(Native.ExeOf(foreign), right: true, System.Drawing.Point.Empty);
            w.OnMenuStart(foreign);
            w.OnMenuEnd(new IntPtr(1));
            Check("the clicked program's menu is, and another menu closing does not end it", w.MenuSeen && w.MenuOpen);
            w.OnMenuEnd(foreign);
            Check("its own closing does", !w.MenuOpen);
        }

        // ------------------------------------------------------------ programs inside another one's folder

        static void OwnFolderTests()
        {
            var real = Running.CompanyOf;
            Running.CompanyOf = f => f.Contains("wall") ? "Skutta Software GmbH" : f.Contains("Vv") ? "Valve Corporation" : f.Contains("Rr") ? (f.Contains("Patcher") ? "Rockstar Games" : "Rockstar Games, Inc.") : null;
            try
            {
                const string Steam = @"Q:\Apps\Vv\steam.exe", Wall = @"Q:\Apps\Vv\steamapps\common\wallpaper\wall32.exe";
                Check("folder: another maker's program in Steam's library is not Steam", Running.Score(Steam, null, Wall) == 0);
                Check("folder: the same maker's helper is", Running.Score(Steam, null, @"Q:\Apps\Vv\bin\webhelper.exe") == 1);
                Check("folder: company written a little differently", Running.Score(@"Q:\Apps\Rr\LauncherPatcher.exe", null, @"Q:\Apps\Rr\Launcher.exe") == 1);
                Check("folder: nothing stated, only a direct neighbour", Running.Score(@"Q:\Apps\Zz\a.exe", null, @"Q:\Apps\Zz\b.exe") == 1 && Running.Score(@"Q:\Apps\Zz\a.exe", null, @"Q:\Apps\Zz\sub\b.exe") == 0);

                // The user's case: Steam closed, Wallpaper Engine open, its icon already saved as Steam's.
                var s = Fresh();
                var d = new ItemDef { Id = "st", Tray = "reg:wall", Exe = Steam, App = @"shell:AppsFolder\" + Steam, Title = "Steam" };
                s.Folders[1].Items.Add(d);
                s.SeenIcon["st"] = "x";
                var wall = Tray(Entry("wall", Wall, "Wallpaper Engine"), "Wallpaper Engine");
                var v = View(s, Array.Empty<AppNotes>(), s.Folders[1], new List<TrayItem> { wall }).Single(p => p.Id == "st");
                Check("folder: Steam closed → no icon, not open, no dot; the wrong link is gone", v.Tray == null && !v.Open && v.Badge == 0 && d.Tray == null && d.TrayExe == null);
                var steam = Tray(Entry("steam", Steam, "Steam"), "Steam");
                v = View(s, Array.Empty<AppNotes>(), s.Folders[1], new List<TrayItem> { wall, steam }).Single(p => p.Id == "st");
                Check("folder: Steam started → its own icon, remembered", v.Tray == steam && d.Tray == "reg:steam" && d.TrayExe == Steam);

                // A launcher whose icon belongs to a neighbour: once known, no other neighbour is taken.
                string known = Environment.ProcessPath!, dir = System.IO.Path.GetDirectoryName(known)!;
                var l = new ItemDef { Exe = System.IO.Path.Combine(dir, "launcher.exe"), TrayExe = known };
                var other = Tray(Entry("o", System.IO.Path.Combine(dir, "other.exe")));
                var right = Tray(Entry("r", known));
                Check("folder: the remembered program only", Catalog.Find(new List<TrayItem> { other }, l) == null && Catalog.Find(new List<TrayItem> { other, right }, l) == right);
                l.TrayExe = System.IO.Path.Combine(dir, "deleted.exe");
                Check("folder: …until it is gone from the disk", Catalog.Find(new List<TrayItem> { other }, l) == other);
            }
            finally { Running.CompanyOf = real; }
        }

        // ------------------------------------------------------------ the "Simgeler" page

        static void IconPageTests()
        {
            var real = Running.CompanyOf;
            Running.CompanyOf = _ => "Same Maker";
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TrayFolderPic-" + Environment.ProcessId);
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                const string Own = @"Q:\Apps\Aa\launcher.exe", Other = @"Q:\Apps\Aa\tool\tool.exe", Far = @"Q:\Else\Bb\far.exe";
                var own = Tray(Entry("own", Own, "Launcher"), "Launcher");
                var other = Tray(Entry("other", Other, "Tool"), "Tool");
                var far = Tray(Entry("far", Far, "Far"), "Far");
                ItemDef New() => new() { Id = "it", Exe = Own, App = Own, Title = "Launcher" };
                var s = Fresh();

                // wrong program: refused for good, the right one is still found
                var d = New();
                var t = Catalog.Find(new() { other }, d)!;
                Catalog.Relink(d, t);
                s.SeenIcon["it"] = s.DismissedIcon["it"] = "x";
                string? refused = IconBook.Wrong(s, d, t);
                Check("icons: a wrong program is never linked again", t == other && refused == "tool.exe" && d.Tray == null && d.TrayExe == null && Catalog.Find(new() { other }, d) == null);
                Check("icons: …its remembered looks are gone", !s.SeenIcon.ContainsKey("it") && !s.DismissedIcon.ContainsKey("it"));
                Check("icons: …and the right program is still found", Catalog.Find(new() { other, own }, d) == own);
                var copy = System.Text.Json.JsonSerializer.Deserialize<ItemDef>(System.Text.Json.JsonSerializer.Serialize(d))!;
                Check("icons: …also after a restart", Catalog.Find(new() { other }, copy) == null);

                // its own program: only the picture was wrong
                Check("icons: its own program is not refused", IconBook.Wrong(s, d, own) == null && Catalog.Find(new() { own }, d) == own);
                var trayOnly = new ItemDef { Id = "to", Tray = "name:abc" };
                var nameless = new TrayItem { Id = "name:abc", Name = "Abc", LiveName = "Abc" };
                Check("icons: an item known only by its icon does not vanish", IconBook.Wrong(s, trayOnly, nameless) == null && Catalog.Find(new() { nameless }, trayOnly) == nameless);

                // chosen by hand
                IconBook.Choose(s, d, far);
                Check("icons: linked by hand to a program with nothing in common", Catalog.Find(new() { own, far }, d) == far && Catalog.Find(new() { own }, d) == null);
                var far2 = Tray(Entry("far-new-id", Far, "Far"), "Far");
                Check("icons: …also when Windows gives it a new id", Catalog.Find(new() { own, far2 }, d) == far2);
                IconBook.Choose(s, d, other);
                Check("icons: choosing one takes it off the refused ones", d.NotTray == null && Catalog.Find(new() { own, other }, d) == other);

                // a forgotten picture is taken again
                LiveIcons.Update(new() { ["Launcher"] = Icon16(System.Drawing.Color.Red, false) });
                bool had = LiveIcons.For(own) != null;
                int n = LiveIcons.Forgotten;
                LiveIcons.Forget(own);
                Check("icons: forgetting a picture", had && LiveIcons.For(own) == null && LiveIcons.Forgotten == n + 1);

                // a picture of the user's
                string png = System.IO.Path.Combine(dir, "p.png");
                using (var b = new System.Drawing.Bitmap(40, 20)) { using (var g = System.Drawing.Graphics.FromImage(b)) g.Clear(System.Drawing.Color.Lime); b.Save(png); }
                bool set = OwnPicture.Set(d, png);
                System.IO.File.Delete(png);
                var shown = new PanelItem { Id = "it", Def = d, App = d.App, Name = "L" }.IconAt(24);
                Check("icons: the user's picture, kept when its file is gone, not stretched", set && shown.GetPixel(12, 12).G > 200 && shown.GetPixel(12, 2).A == 0);
                System.IO.File.WriteAllText(png, "no picture");
                Check("icons: a file without a picture changes nothing", !OwnPicture.Set(New(), png));

                // the page itself
                s.Folders[1].Items.Clear(); s.Folders[1].Items.Add(d = New());
                int saved = 0, reads = 0;
                using var page = new IconPage(s, () => new() { other }, () => saved++, done => { reads++; done(); });
                page.Reload();
                var list = Get<System.Windows.Forms.Control>(page, "_list");
                IconPage.Row Row() => Get<List<IconPage.Row>>(list, "_rows").Single(r => r.P.Id == "it");
                Check("icons page: another program's icon stands out", Row().Doubtful && Row().Link.StartsWith("tool.exe"), Row().Link);
                Call(page, "Wrong", Row());
                Check("icons page: \"wrong\" saves, reads again and shows it unlinked", saved == 1 && reads == 1 && Row().P.Tray == null && !Row().Doubtful, Row().Link);
                Call(page, "LinkTo", Row(), other);
                Check("icons page: linking by hand", Row().P.Tray == other && Row().Link.Contains("elle seçildi"), Row().Link);
            }
            finally { Running.CompanyOf = real; System.IO.Directory.Delete(dir, true); }
        }
    }
}
