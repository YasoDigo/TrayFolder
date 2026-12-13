using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>
    /// "Klasörleri düzenle", one window:
    ///   top    — the folders as chips (pick, + new, right click: rename / move / delete; drop a tile on one to move it there);
    ///   middle — the chosen folder as the panel shows it: tiles to drag into order, ✕ to take out,
    ///            double click to rename;
    ///   right  — everything that can be added (tray icons, apps, a file): one click puts it in.
    /// A second page, Lang.T("Icons", "Simgeler"), shows and corrects what is remembered about the icons (<see cref="IconPage"/>).
    /// Every change is saved at once.
    /// </summary>
    internal sealed class EditorForm : Form
    {
        readonly Settings _s;
        readonly Func<List<TrayItem>> _trays;
        readonly Func<FolderDef, List<TrayItem>, List<PanelItem>> _resolve;
        readonly Action _changed;
        readonly Action _apply;
        readonly Timer _applyTimer;
        readonly ContextMenuStrip _itemMenu;

        readonly FolderStrip _folders;
        readonly TextBox _name;
        readonly FlowLayoutPanel _glyphs;
        readonly Toggle _auto;
        readonly TileGrid _items;
        readonly Library _library;
        readonly IconPage _icons;
        FolderDef _sel;
        bool _loading;

        public EditorForm(Settings s, Func<List<TrayItem>> trays, Func<FolderDef, List<TrayItem>, List<PanelItem>> resolve, Action changed,
            Action<Action>? reread = null)
        {
            _s = s; _trays = trays; _resolve = resolve;
            // Saving and redrawing the tray icons on every keystroke made typing stutter: apply once
            // things are quiet for a moment (and when the window closes).
            _apply = changed;
            _applyTimer = new Timer { Interval = 400 };
            _applyTimer.Tick += (_, _) => { _applyTimer.Stop(); _apply(); };
            _changed = () => { _applyTimer.Stop(); _applyTimer.Start(); };
            _itemMenu = new ContextMenuStrip();
            DarkMenu.Apply(_itemMenu);
            _sel = s.Folders[0];

            Text = "Tray Folder";
            Icon = Theme.AppIcon(lightBackground: false, 16 * DeviceDpi / 96);      // for our dark title bar
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgDeep;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(920, 600);
            MinimumSize = new Size(780, 480);

            // ---- top: folder chips
            _folders = new FolderStrip(s) { Dock = DockStyle.Top, Height = 72 };
            _folders.Selected += f => Select(f);
            _folders.MenuRequested += ShowFolderMenu;
            _folders.AddClicked += NewFolder;
            _folders.RenameRequested += f => { Select(f); _name!.Focus(); _name.SelectAll(); };

            // ---- right: what can be added
            _library = new Library { Dock = DockStyle.Right, Width = 320 };
            _library.Picked += Add;

            // ---- middle: the chosen folder
            var stage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(22, 16, 22, 10) };

            var head = new Panel { Dock = DockStyle.Top, Height = 40 };
            var nameFrame = new TextFrame(13f) { Dock = DockStyle.Left, Width = 250 };
            _name = nameFrame.Box;
            _name.TextChanged += (_, _) =>
            {
                if (_loading) return;
                _sel.Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : Lang.T("Folder", "Klasör");
                _folders.Invalidate(); _changed();
            };
            _glyphs = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 5, 0, 0), WrapContents = false, BackColor = Theme.Bg };
            foreach (var (glyph, gname) in Theme.FolderGlyphs)
            {
                var b = new GlyphButton(glyph, gname) { BackColor = Theme.Bg };
                b.Click += (_, _) => { _sel.Glyph = glyph; RefreshGlyphs(); _folders.Invalidate(); _changed(); };
                _glyphs.Controls.Add(b);
            }
            head.Controls.Add(_glyphs);
            head.Controls.Add(nameFrame);

            _auto = new Toggle { Text = Lang.T("Add hidden (^) icons here automatically", "Gizli (^) simgeleri buraya kendiliğinden ekle"), Dock = DockStyle.Top, Height = 40, BackColor = Theme.Bg };
            _auto.CheckedChanged += () => { if (_loading) return; _sel.AutoHidden = _auto.Checked; LoadItems(); _changed(); };

            _items = new TileGrid { Dock = DockStyle.Fill };
            _items.Reordered += OnReordered;
            _items.MenuRequested += ShowItemMenu;
            _items.Renamed += Rename;
            _items.RemoveClicked += Remove;
            _items.Dragging += p => _folders.DropTarget = _folders.FolderAt(_folders.PointToClient(p)) is FolderDef f && f != _sel ? f : null;
            _items.DroppedOutside += (r, p) =>
            {
                _folders.DropTarget = null;
                if (_folders.FolderAt(_folders.PointToClient(p)) is FolderDef f && f != _sel) MoveTo(r, f);
            };

            var hint = new Label
            {
                Text = Lang.T("Drag to sort, or drop on a folder above · double click to rename", "Sürükle: sırala ya da üstteki bir klasöre bırak · çift tık: yeniden adlandır"),
                Dock = DockStyle.Bottom, Height = 26, ForeColor = Theme.Dim, Font = Theme.Ui(8.5f), TextAlign = ContentAlignment.MiddleLeft,
            };

            stage.Controls.Add(_items);
            stage.Controls.Add(hint);
            stage.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            stage.Controls.Add(_auto);
            stage.Controls.Add(head);

            // ---- the pages
            _icons = new IconPage(s, trays, () => _changed(), reread ?? (done => done())) { Dock = DockStyle.Fill, Visible = false };
            var bar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Theme.BgDeep, Padding = new Padding(18, 10, 18, 2) };
            _pages = new Segments(Lang.T("Folders", "Klasörler"), Lang.T("Icons", "Simgeler")) { Dock = DockStyle.Fill };
            _pages.Changed += () =>
            {
                bool icons = _pages.Index == 1;
                SuspendLayout();
                if (icons) _icons.Reload(); else LoadItems();
                _folders.Visible = _library.Visible = stage.Visible = !icons;
                _icons.Visible = icons;
                ResumeLayout();
            };
            bar.Controls.Add(_pages);

            Controls.Add(stage);
            Controls.Add(_icons);
            Controls.Add(_library);
            Controls.Add(_folders);
            Controls.Add(bar);
            Select(_sel);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1; Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            int caption = ColorTranslator.ToWin32(Theme.BgDeep); Native.DwmSetWindowAttribute(Handle, 35, ref caption, 4);
            int corners = 2; Native.DwmSetWindowAttribute(Handle, 33, ref corners, 4);
        }

        const int WM_SETICON = 0x80;

        /// <summary>
        /// The big icon is the one on the taskbar button, so it follows the taskbar's colour and not the title
        /// bar's. WinForms sets both from one Icon: the big one is swapped on its way to the window.
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SETICON && m.WParam == 1) m.LParam = Theme.AppIcon(TaskbarTheme.Light(), 24 * DeviceDpi / 96).Handle;
            base.WndProc(ref m);
        }

        /// <summary>The taskbar turned light or dark.</summary>
        public void TaskbarChanged() => Native.PostMessage(Handle, WM_SETICON, 1, 0);

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_applyTimer.Enabled) { _applyTimer.Stop(); _apply(); }
            _applyTimer.Dispose();
            base.OnFormClosed(e);
        }

        readonly Segments _pages;

        /// <summary>The tray icons were read again.</summary>
        public void IconsRead() { if (_pages.Index == 1) _icons.Reload(); }

        public string SelectedFolder => _sel.Id;

        internal void ShowIcons() => _pages.Select(1);

        public void SelectFolder(string id)
        {
            var f = _s.Folders.FirstOrDefault(x => x.Id == id);
            if (f != null) Select(f);
        }

        void Select(FolderDef f)
        {
            _sel = f;
            _loading = true;
            _folders.SelectedId = f.Id;
            _name.Text = f.Name;
            _auto.Checked = f.AutoHidden;
            _loading = false;
            RefreshGlyphs();
            LoadItems();
        }

        void RefreshGlyphs()
        {
            foreach (GlyphButton b in _glyphs.Controls) b.On = b.Glyph == _sel.Glyph;
        }

        void NewFolder()
        {
            var f = new FolderDef { Name = Lang.T("New folder", "Yeni klasör"), Glyph = Theme.FolderGlyphs[_s.Folders.Count % Theme.FolderGlyphs.Length].Glyph };
            _s.Folders.Add(f);
            _changed();
            _folders.Invalidate();
            Select(f);
            _name.Focus(); _name.SelectAll();
        }

        // ------------------------------------------------------------ items

        void LoadItems()
        {
            var trays = _trays();
            var rows = new List<ItemRow>();
            foreach (var d in _sel.Items)
            {
                var p = new PanelItem { Id = d.Id, Def = d, App = d.App, Exe = d.Exe };
                p.Tray = Catalog.Find(trays, d);
                string baseName = d.App != null ? AppCatalog.NameOf(d.App, d.Title)
                    : p.Tray?.Name ?? d.Title ?? (d.Exe != null ? Path.GetFileNameWithoutExtension(d.Exe) : Lang.T("(not running)", "(çalışmıyor)"));
                p.Name = d.Label ?? baseName;
                p.Open = Running.IsOpen(p);
                rows.Add(new ItemRow { P = p, Original = baseName });
            }
            if (_sel.AutoHidden)
                foreach (var p in _resolve(_sel, trays).Where(p => p.Id.StartsWith("auto:")))
                    rows.Add(new ItemRow { P = p, Auto = true, Original = p.Name });
            _items.SetRows(rows);
            _folders.Invalidate();                                   // item counts
            _library.SetFolder(trays, _sel);
        }

        /// <summary>An automatic tile becomes a real item of this folder (needed to rename or reorder it).</summary>
        ItemDef Materialize(ItemRow r)
        {
            if (r.P.Def != null) return r.P.Def;
            var d = new ItemDef { Tray = r.P.Tray!.Id, Exe = r.P.Tray.Exe, Title = r.P.Tray.Name };
            _sel.Items.Add(d);
            // Keep the "seen" time so a notification dot doesn't come back.
            if (_s.Seen.TryGetValue(r.P.Id, out var seen)) _s.Seen[d.Id] = seen;
            r.P.Def = d; r.P.Id = d.Id; r.Auto = false;
            return d;
        }

        void OnReordered(List<ItemRow> order)
        {
            // Everything before the last fixed tile becomes fixed, in the shown order.
            int lastExplicit = order.FindLastIndex(r => !r.Auto);
            var defs = new List<ItemDef>();
            for (int i = 0; i <= lastExplicit; i++) defs.Add(Materialize(order[i]));
            _sel.Items.Clear();
            _sel.Items.AddRange(defs);
            _changed();
            LoadItems();
        }

        void Rename(ItemRow r, string text)
        {
            var d = Materialize(r);
            d.Label = text.Length == 0 || text == r.Original ? null : text;
            _changed();
            LoadItems();
        }

        void ShowItemMenu(ItemRow r, Point screen)
        {
            // One menu, reused: disposing a menu while WinForms is still closing it crashed the app.
            var m = _itemMenu;
            m.Items.Clear();
            m.Items.Add(new GlyphItem(Lang.T("Rename", "Yeniden adlandır"), "", (_, _) => _items.BeginRename(r)));
            var move = new GlyphItem(Lang.T("Move to", "Taşı"), "");
            foreach (var f in _s.Folders.Where(f => f != _sel))
            {
                var target = f;
                move.DropDownItems.Add(new GlyphItem(f.Name, f.Glyph, (_, _) => MoveTo(r, target)));
            }
            if (move.DropDownItems.Count == 0) move.Enabled = false;
            else DarkMenu.Apply((ToolStripDropDownMenu)move.DropDown);
            m.Items.Add(move);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new GlyphItem(Lang.T("Remove from this folder", "Bu klasörden çıkar"), "", (_, _) => Remove(r)));
            m.Show(screen);
        }

        void ShowFolderMenu(FolderDef f, Point screen)
        {
            var m = _itemMenu;
            m.Items.Clear();
            int i = _s.Folders.IndexOf(f);
            m.Items.Add(new GlyphItem(Lang.T("Rename", "Yeniden adlandır"), "", (_, _) => { Select(f); _name.Focus(); _name.SelectAll(); }));
            m.Items.Add(new GlyphItem(Lang.T("Move left", "Sola taşı"), "", (_, _) => MoveFolder(f, -1)) { Enabled = i > 0 });
            m.Items.Add(new GlyphItem(Lang.T("Move right", "Sağa taşı"), "", (_, _) => MoveFolder(f, +1)) { Enabled = i < _s.Folders.Count - 1 });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new GlyphItem(Lang.T("Delete folder", "Klasörü sil"), "", (_, _) => { Select(f); DeleteFolder(); }) { Enabled = _s.Folders.Count > 1 });
            m.Show(screen);
        }

        void MoveFolder(FolderDef f, int by)
        {
            int i = _s.Folders.IndexOf(f), j = i + by;
            if (i < 0 || j < 0 || j >= _s.Folders.Count) return;
            _s.Folders.RemoveAt(i); _s.Folders.Insert(j, f);
            _changed();
            _folders.Invalidate();
        }

        void MoveTo(ItemRow r, FolderDef target)
        {
            ItemDef d;
            if (r.Auto) d = new ItemDef { Tray = r.P.Tray!.Id, Exe = r.P.Tray.Exe, Title = r.P.Tray.Name };
            else { d = r.P.Def!; _sel.Items.Remove(d); }
            target.Items.Add(d);
            if (d.Tray != null) target.Excluded.Remove(d.Tray);
            _changed();
            LoadItems();
        }

        void Remove(ItemRow r)
        {
            if (r.Auto) _sel.Excluded.Add(r.P.Tray!.Id);
            else
            {
                _sel.Items.Remove(r.P.Def!);
                // Taken out of the automatic folder itself: don't let it come straight back.
                if (_sel.AutoHidden && r.P.Def!.Tray != null) _sel.Excluded.Add(r.P.Def.Tray);
            }
            _changed();
            LoadItems();
        }

        void Add(ItemDef d)
        {
            _sel.Items.Add(d);
            if (d.Tray != null) _sel.Excluded.Remove(d.Tray);
            _changed();
            LoadItems();
        }

        void DeleteFolder()
        {
            if (_s.Folders.Count <= 1) return;
            string msg = _sel.Items.Count > 0
                ? Lang.T($"The folder \"{_sel.Name}\" and the {_sel.Items.Count} items in it will be taken off the list. Nothing happens to the programs.", $"\"{_sel.Name}\" klasörü ve içindeki {_sel.Items.Count} öğe listeden kaldırılacak. Uygulamalara bir şey olmaz.")
                : Lang.T($"The folder \"{_sel.Name}\" will be removed.", $"\"{_sel.Name}\" klasörü kaldırılacak.");
            if (MessageBox.Show(this, msg, Lang.T("Delete folder", "Klasörü sil"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            int i = _s.Folders.IndexOf(_sel);
            _s.Folders.Remove(_sel);
            _changed();
            _folders.Invalidate();
            Select(_s.Folders[Math.Min(i, _s.Folders.Count - 1)]);
        }

        internal static Button FlatButton(string text, bool primary = false) => new ModernButton(primary) { Text = text };
    }

    internal sealed class ItemRow
    {
        public PanelItem P = null!;
        public string Original = "";
        public bool Auto;
    }
}
