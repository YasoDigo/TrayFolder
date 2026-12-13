using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayFolder
{
    /// <summary>
    /// The running app: one tray icon per folder, the panel, and what a click does. Everything here runs on
    /// the UI thread; work with the ^ menu goes to <see cref="Overflow"/>'s worker and its results come
    /// back through <see cref="Ui"/>.
    /// </summary>
    internal sealed class TrayApp : ApplicationContext
    {
        readonly Settings _settings = Settings.Load();
        readonly FolderPanel _panel = new();
        readonly Overflow _overflow = new();
        readonly Notifications _notes;
        readonly IconWatcher _watcher;
        ContextMenuStrip _menu;
        readonly Timer _saveTimer = new() { Interval = 1500 };
        // One tray icon per folder, created in folder order (Windows remembers icons by creation order).
        readonly Dictionary<string, NotifyIcon> _icons = new();
        readonly Dictionary<string, bool> _iconBadge = new();
        EditorForm? _editor;
        ContextMenuStrip? _itemMenu;

        List<TrayItem>? _trays;
        DateTime _traysAt;

        public TrayApp()
        {
            _panel.CreateControl();
            _ = _panel.Handle;            // the UI-thread anchor for BeginInvoke
            _panel.ItemClicked += OnItemClicked;
            _panel.RefreshClicked += () => Refresh(reopen: _panel.FolderId);
            _panel.EditClicked += () => OpenEditor(_panel.FolderId);
            _saveTimer.Tick += (_, _) => SaveNow();

            Theme.OpenMark = Theme.OpenMarks.Any(m => m.Key == _settings.OpenMark) ? _settings.OpenMark : "dim";
            Lang.Choose(_settings.Language);
            _menu = BuildMenu();

            SyncIcons();

            _notes = new Notifications();
            _notes.Changed += () => Ui(UpdateBadges);
            AppActivity.Start();                       // reading a message in the app itself counts as seen
            AppActivity.Changed += () => Ui(UpdateBadges);
            LiveIcons.Changed += () => Ui(OnIconsRead);
            _watcher = new IconWatcher(_overflow, Ui, () => _panel.Visible || (_editor?.ContainsFocus ?? false), () => _notes.Current, () => Trays());
            _watcher.Changed += OnIconsRead;

            // Icon looks learned before captures waited for the icons to settle may be mid-animation.
            if (_settings.IconLookVersion != 2)
            {
                _settings.SeenIcon.Clear(); _settings.DismissedIcon.Clear(); _settings.IconLookVersion = 2;
                SaveSoon();
                Log.Write("forgot icon looks learned by older versions");
            }
            if (_settings.Prune()) SaveSoon();
            TaskbarTheme.Changed += () => Ui(() => { SyncIcons(); _editor?.TaskbarChanged(); });
            TaskbarTheme.Watch();
            Quit.Listen(() => Ui(() => { Log.Write("asked to quit (--quit)"); ExitThread(); }));
            SystemEvents.SessionEnding += (_, _) => Ui(SaveNow);

            Log.Write("started v" + Application.ProductVersion.Split('+')[0]);
            // ~1 s; read now in the background so the editor never waits. Items saved before names were
            // stored get their app's name once the list is known.
            AppCatalog.LoadAsync().ContinueWith(_ => Ui(NameOlderItems));
            // Read the real ^ menu once at start so the list holds only icons that really exist; not when
            // a game or anything full screen is in front (the app may be restarted mid-game): the watcher
            // reads it once the screen is free.
            if (Quiet.ScreenTaken() is string taken) Log.Write($"start: ^ menu not read now ({taken})");
            else Refresh(reopen: null);
        }

        ContextMenuStrip BuildMenu() => AppMenu.Build(Autostart.On, Theme.OpenMark, () => OpenEditor(null), () => Refresh(reopen: null),
                Autostart.Toggle, key => { Theme.OpenMark = _settings.OpenMark = key; SaveSoon(); _panel.Invalidate(); },
                _settings.Language, key => Ui(() => SetLanguage(key)),
                () => { try { System.Diagnostics.Process.Start("notepad.exe", Log.FilePath); } catch { } }, ExitThread);

        void SetLanguage(string? key)
        {
            _settings.Language = key; SaveSoon();
            Lang.Choose(key);
            var old = _menu;
            _menu = BuildMenu();
            old.Dispose();
            _panel.HidePanel();
            _trays = null;
            if (_editor == null) return;
            string folder = _editor.SelectedFolder;       // open again, in the other language
            _editor.Close();
            OpenEditor(folder);
        }

        void Ui(Action a)
        {
            if (_panel.IsHandleCreated && !_panel.IsDisposed) _panel.BeginInvoke(a);
        }

        // ------------------------------------------------------------ settings

        /// <summary>Several changes within a moment become one write.</summary>
        void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }
        void SaveNow() { if (!_saveTimer.Enabled) return; _saveTimer.Stop(); _settings.Save(); }

        void NameOlderItems()
        {
            foreach (var d in _settings.Folders.SelectMany(f => f.Items).Where(d => d.App != null && d.Title == null))
            {
                string n = AppCatalog.NameOf(d.App!);
                if (n.Length > 0 && !n.Contains('\\') && !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { d.Title = n; SaveSoon(); }
            }
        }

        // ------------------------------------------------------------ tray icons (one per folder)

        /// <summary>Creates/updates/removes tray icons so there is exactly one per folder.</summary>
        void SyncIcons()
        {
            foreach (var gone in _icons.Keys.Where(id => _settings.Folders.All(f => f.Id != id)).ToList())
            {
                _icons[gone].Visible = false; _icons[gone].Dispose(); _icons.Remove(gone); _iconBadge.Remove(gone);
            }
            bool light = TaskbarTheme.Light();
            foreach (var f in _settings.Folders)
            {
                if (!_icons.TryGetValue(f.Id, out var ni))
                {
                    string id = f.Id;
                    _icons[id] = ni = new NotifyIcon();
                    _iconBadge[id] = false;
                    ni.MouseUp += (_, e) =>
                    {
                        if (e.Button == MouseButtons.Left) TogglePanel(id);
                        else if (e.Button == MouseButtons.Right) { _panel.HidePanel(); AppMenu.ShowAtMouse(_menu); }
                    };
                }
                ni.Text = (f.Name.Length > 60 ? f.Name.Substring(0, 60) : f.Name) + Catalog.OwnMark;
                ni.Icon = Theme.TrayIcon(f.Glyph, _iconBadge[f.Id], light);
                ni.Visible = true;
            }
        }

        // ------------------------------------------------------------ what there is

        /// <summary>The tray icons that exist now. Saved items are brought up to date whenever the list is made anew.</summary>
        List<TrayItem> Trays(bool fresh = false)
        {
            if (_trays == null || fresh || (DateTime.Now - _traysAt).TotalSeconds > 5)
            {
                var look = _watcher?.Look ?? TrayLook.Nothing;
                _trays = Catalog.TrayItems(look.Hidden, look.Bar, look.HiddenKeys);
                _traysAt = DateTime.Now;
                if (FolderView.Learn(_settings, _trays)) SaveSoon();
            }
            return _trays;
        }

        List<PanelItem> Resolve(FolderDef f, List<TrayItem> trays, bool withOpen = true) =>
            FolderView.Resolve(_settings, _notes?.Current ?? Array.Empty<AppNotes>(), f, trays, withOpen);

        void OnIconsRead() { _trays = null; UpdateBadges(); _editor?.IconsRead(); }

        void UpdateBadges() => Cost.Measure("dots", () =>
        {
            var trays = Trays();
            bool light = TaskbarTheme.Light();
            foreach (var f in _settings.Folders)
            {
                var items = Resolve(f, trays, withOpen: false);
                foreach (var p in items) if (Badges.Learn(_settings, p)) SaveSoon();
                bool badge = items.Any(p => p.Badge > 0);
                if (_iconBadge.TryGetValue(f.Id, out bool was) && was != badge && _icons.TryGetValue(f.Id, out var ni))
                {
                    _iconBadge[f.Id] = badge;
                    ni.Icon = Theme.TrayIcon(f.Glyph, badge, light);
                    Log.Write($"badge {(badge ? "on" : "off")} for '{f.Name}'");
                }
            }
            if (_panel.Visible) ShowFolder(_panel.FolderId, keepPosition: true);
        });

        // ------------------------------------------------------------ panel

        void TogglePanel(string folderId)
        {
            if (_panel.Visible && _panel.FolderId == folderId) { _panel.HidePanel(); return; }
            // A click on the tray icon first deactivates (hides) the panel; don't reopen the same one then.
            if (_panel.FolderId == folderId && (DateTime.Now - _panel.HiddenAt).TotalMilliseconds < 350) return;
            // Take the mouse position now, before the (slower) list work.
            var at = Cursor.Position;
            void Open() { ShowFolder(folderId, keepPosition: false, at); ReadWhileOpen(folderId); }
            if (!_overflow.Busy) { Open(); return; }
            // The worker is still busy with the last click (waiting for an app's menu to close) or an icon
            // capture. It will press ^ to tidy the hidden menu away, and that takes the focus, which would
            // close a panel shown now. So: let it finish at once, then show the panel.
            _overflow.Hurry();
            _overflow.Run(() => Ui(Open));
        }

        /// <summary>keepPosition: only refresh the contents; otherwise show at <paramref name="at"/>
        /// (or where the panel was last opened).</summary>
        void ShowFolder(string folderId, bool keepPosition, Point? at = null)
        {
            var f = _settings.Folders.FirstOrDefault(x => x.Id == folderId);
            if (f == null) { _panel.HidePanel(); return; }   // the folder was deleted in the editor
            _panel.SetItems(f.Id, f.Name, Resolve(f, Trays(fresh: !keepPosition)));
            if (!keepPosition) _panel.ShowAt(at ?? _panel.ClickPoint);
        }

        /// <summary>Fresh pictures for the tiles while the panel is open (Tailscale connected or not, an unread dot…).</summary>
        void ReadWhileOpen(string folderId)
        {
            var f = _settings.Folders.FirstOrDefault(x => x.Id == folderId);
            if (!_panel.Visible || f == null || !Resolve(f, Trays(), withOpen: false).Any(p => p.Tray is { Promoted: false })) return;
            // The invisible menu takes the foreground for a moment; that must not close the panel.
            _panel.KeepOpen = Native.ExplorerInFront;
            bool reading = _watcher.ReadWhileOpen(() =>
            {
                _panel.KeepOpen = null;
                if (!_panel.Visible || Native.GetForegroundWindow() == _panel.Handle) return;
                // Without the foreground the panel would never notice the next click outside it.
                _panel.Activate();
                if (Native.GetForegroundWindow() != _panel.Handle) { Log.Write("panel lost the foreground while ^ was read"); _panel.HidePanel(); }
            });
            if (!reading) _panel.KeepOpen = null;
        }

        void Refresh(string? reopen)
        {
            _overflow.Hurry();
            _panel.HidePanel();
            _watcher.ReadAll(reopen == null ? "asked for" : "the refresh button", () =>
            {
                UpdateBadges();
                if (reopen != null) ShowFolder(reopen, keepPosition: false);
            });
        }

        // ------------------------------------------------------------ clicks on tiles

        PanelItem? _tapItem;
        Timer? _tapTimer;

        /// <summary>
        /// A left click on a tray tile waits a moment for a second one (a double click opens the
        /// program's window, as on a real tray icon). Nothing else happens meanwhile, so the panel
        /// stays where it is and gets the second click.
        /// </summary>
        void OnItemClicked(PanelItem item, bool right, Point at)
        {
            bool second = _tapItem != null && _tapItem.Id == item.Id;
            _tapTimer?.Dispose(); _tapTimer = null; _tapItem = null;
            if (right || item.Tray == null) { Click(item, right, at); return; }
            if (second) { DoubleClick(item, at); return; }
            _tapItem = item;
            _tapTimer = new Timer { Interval = Math.Min(SystemInformation.DoubleClickTime, 400) };
            _tapTimer.Tick += (_, _) => { _tapTimer?.Dispose(); _tapTimer = null; _tapItem = null; Click(item, false, at); };
            _tapTimer.Start();
        }

        void Click(PanelItem item, bool right, Point at)
        {
            if (item.Tray == null && right) { ShowItemMenu(item, at); return; }
            Opened(item);
            if (item.Tray is TrayItem tray) ClickIcon(item, tray, right, at);
            else if (item.App != null) AppCatalog.Launch(item.App);
        }

        void DoubleClick(PanelItem item, Point at)
        {
            Opened(item);
            var how = Opener.Choose(item, out var target, out var window);
            Log.Write($"double click '{item.Name}': {how}{(target != null ? " " + target : "")}");
            if (how == Opener.How.StartMenu) AppCatalog.Launch(target!);
            else if (how == Opener.How.Window) Running.BringToFront(window);
            else if (item.Tray != null) ClickIcon(item, item.Tray, false, at);
        }

        /// <summary>The user opened the item: no news there any more, and the panel goes.</summary>
        void Opened(PanelItem item)
        {
            // A job still running (waiting for the last app menu to close, or an icon capture) ends now;
            // this click runs right after it instead of being dropped.
            _overflow.Hurry();
            // While we still are in front: what the click opens may come to the front too.
            Native.AllowSetForegroundWindow(0xFFFFFFFF);
            Badges.Opened(_settings, item);
            SaveSoon();
            _panel.HidePanel();
            UpdateBadges();
        }

        void ClickIcon(PanelItem item, TrayItem tray, bool right, Point at)
        {
            Log.Write($"click '{item.Name}' ({(right ? "right" : "left")}): icon {tray.Id}, live name '{Catalog.FirstLine(tray.LiveName ?? "")}', " +
                      $"Windows name '{Catalog.FirstLine(tray.Entry?.Tooltip ?? "")}', {(tray.Promoted ? "taskbar" : "^")}{(tray.Unseen ? ", unseen" : "")}");
            _overflow.Run(() =>
            {
                bool InHidden()
                {
                    var (done, names) = _overflow.Activate(b => Catalog.ButtonOf(tray, b, onTaskbar: false), right, at, tray.Exe);
                    if (names != null) _watcher.Seen(names);
                    return done;
                }
                bool OnBar() => _overflow.ActivateOnTaskbar(b => Catalog.ButtonOf(tray, b, onTaskbar: true), right, at, tray.Exe);
                // Windows' "shown on the taskbar" flag can lag behind a drag between the taskbar and ^, so
                // the other place is tried when the icon is not where it is said to be.
                if (tray.Promoted ? OnBar() || InHidden() : InHidden() || OnBar()) return;
                // Windows still lists the icon but it is nowhere (the program took it away for now).
                Ui(() =>
                {
                    if (right) ShowItemMenu(item, at);
                    else if (item.App != null) AppCatalog.Launch(item.App);
                    else _icons.Values.FirstOrDefault()?.ShowBalloonTip(3000, "Tray Folder", Lang.T($"The icon of \"{item.Name}\" was not found.", $"\"{item.Name}\" simgesi bulunamadı."), ToolTipIcon.Warning);
                });
            });
        }

        /// <summary>Our small menu for an item without a tray icon.</summary>
        void ShowItemMenu(PanelItem item, Point at)
        {
            // One menu, reused: disposing a menu while WinForms is still closing it crashes the app.
            if (_itemMenu == null) { _itemMenu = new ContextMenuStrip(); DarkMenu.Apply(_itemMenu); }
            _itemMenu.Items.Clear();
            if (item.App != null) _itemMenu.Items.Add(Lang.T("Open", "Aç"), null, (_, _) => { _panel.HidePanel(); AppCatalog.Launch(item.App); });
            _itemMenu.Items.Add(Lang.T("Edit…", "Düzenle…"), null, (_, _) => OpenEditor(_panel.FolderId));
            _itemMenu.Show(at);
        }

        // ------------------------------------------------------------ editor

        void OpenEditor(string? folderId)
        {
            // Show the editor while our panel still has the foreground, so Windows lets it come to the front.
            if (_editor == null || _editor.IsDisposed)
            {
                Trays(fresh: true);
                _editor = new EditorForm(_settings, () => Trays(), (f, t) => Resolve(f, t), OnEdited, RereadForEditor);
                _editor.FormClosed += (_, _) => _editor = null;
                _editor.Show();
            }
            if (folderId != null) _editor.SelectFolder(folderId);
            if (_editor.WindowState == FormWindowState.Minimized) _editor.WindowState = FormWindowState.Normal;
            _editor.Activate();
            _panel.HidePanel();
        }

        /// <summary>The editor asks for fresh icons. Reading ^ takes the front for a moment; the editor gets it back.</summary>
        void RereadForEditor(Action done)
        {
            _trays = null;                              // links the user just refused or chose
            _overflow.Hurry();
            _watcher.ReadAll("the icons page", () =>
            {
                OnIconsRead();
                if (_editor != null && !Native.AppInFront()) _editor.Activate();
                done();
            });
        }

        void OnEdited()
        {
            _trays = null;
            _settings.Prune();
            _settings.Save();
            SyncIcons();
            UpdateBadges();
        }

        protected override void ExitThreadCore()
        {
            _editor?.Close();                           // applies what was typed a moment ago
            SaveNow();
            foreach (var ni in _icons.Values) { ni.Visible = false; ni.Dispose(); }
            _watcher.Dispose();
            _notes.Dispose();
            _overflow.Dispose();
            base.ExitThreadCore();
        }
    }
}
