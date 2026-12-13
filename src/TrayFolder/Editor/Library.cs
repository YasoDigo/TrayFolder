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
    internal sealed class Library : Panel
    {
        internal sealed class Choice
        {
            public string Section = "";
            public string Name = "";
            public string Sub = "";
            public PanelItem Look = null!;   // only for the icon
            public Func<ItemDef> Make = null!;
        }

        readonly List<Choice> _all = new();
        readonly ChoiceList _list;
        readonly TextBox _search;
        readonly Segments _tabs;
        List<TrayItem> _trays = new();
        FolderDef? _folder;
        List<AppInfo>? _apps;
        public event Action<ItemDef>? Picked;

        public Library()
        {
            BackColor = Theme.BgDeep;
            Padding = new Padding(16, 14, 16, 14);

            var title = new Label { Text = Lang.T("Add", "Ekle"), Dock = DockStyle.Top, Height = 30, Font = Theme.Ui(12f, FontStyle.Bold), ForeColor = Theme.Text };
            var searchFrame = new TextFrame(10f) { Dock = DockStyle.Top, Height = 34 };
            _search = searchFrame.Box;
            _search.PlaceholderText = Lang.T("Search…", "Ara…");
            _search.TextChanged += (_, _) => Filter();
            _tabs = new Segments(Lang.T("Tray icons", "Tray simgeleri"), Lang.T("Apps", "Uygulamalar")) { Dock = DockStyle.Top, Height = 34 };
            _tabs.Changed += () => Filter();
            _list = new ChoiceList { Dock = DockStyle.Fill };
            _list.Clicked += c => Picked?.Invoke(c.Make());
            var file = EditorForm.FlatButton("  " + Lang.T("Choose a file…", "Dosya seç…"));
            file.Dock = DockStyle.Bottom; file.Height = 34;
            file.Click += (_, _) => PickFile();

            Controls.Add(_list);
            Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
            Controls.Add(_tabs);
            Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10 });
            Controls.Add(searchFrame);
            Controls.Add(title);
            Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10 });
            Controls.Add(file);

            // The app list takes about a second to read: tray icons now, the apps when ready.
            var load = AppCatalog.LoadAsync();
            if (load.IsCompleted) _apps = load.Result;
            else load.ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) { _apps = t.Result; return; }
                BeginInvoke(() => { if (IsDisposed) return; _apps = t.Result; Rebuild(); });
            }, TaskScheduler.Default);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var p = new Pen(Theme.Line);
            e.Graphics.DrawLine(p, 0, 0, 0, Height);
        }

        public void SetFolder(List<TrayItem> trays, FolderDef folder)
        {
            _trays = trays; _folder = folder;
            Rebuild();
        }

        void Rebuild()
        {
            _all.Clear();
            if (_folder == null) return;
            var inFolder = _folder.Items.Select(i => i.Tray).Where(t => t != null).ToHashSet();
            foreach (var t in _trays.Where(t => !inFolder.Contains(t.Id) && !t.Unseen).OrderBy(t => t.Promoted).ThenBy(t => t.Name))
            {
                var tt = t;
                _all.Add(new Choice
                {
                    Section = "tray", Name = t.Name, Sub = t.Promoted ? Lang.T("On the taskbar", "Görev çubuğunda") : Lang.T("Hidden (^)", "Gizli (^)"),
                    Look = new PanelItem { Tray = t, Name = t.Name, Exe = t.Exe },
                    Make = () => new ItemDef { Tray = tt.Id, Exe = tt.Exe, Title = tt.Name },
                });
            }
            if (_apps != null)
            {
                var inApps = _folder.Items.Select(i => i.App).Where(a => a != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var a in _apps.Where(a => !inApps.Contains(a.Target)))
                {
                    var aa = a;
                    _all.Add(new Choice
                    {
                        Section = "apps", Name = a.Name, Sub = a.Exe != null ? Path.GetFileName(a.Exe) : Lang.T("Store app", "Store uygulaması"),
                        Look = new PanelItem { App = a.Target, Name = a.Name },
                        Make = () => new ItemDef { App = aa.Target, Exe = aa.Exe, Title = aa.Name },
                    });
                }
            }
            Filter(keepScroll: true);
        }

        void Filter(bool keepScroll = false)
        {
            string q = _search.Text.Trim();
            string section = _tabs.Index == 0 ? "tray" : "apps";
            var shown = _all.Where(c => c.Section == section && (q.Length == 0 || c.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToList();
            string? empty = section == "apps" && _apps == null ? Lang.T("Reading the apps…", "Uygulamalar okunuyor…")
                : shown.Count == 0 ? (q.Length > 0 ? Lang.T("Nothing found", "Bulunamadı") : section == "tray" ? Lang.T("All tray icons are in this folder", "Bütün tray simgeleri bu klasörde") : Lang.T("Empty list", "Liste boş")) : null;
            _list.SetChoices(shown, empty, keepScroll);
        }

        void PickFile()
        {
            using var d = new OpenFileDialog
            {
                Title = Lang.T("Program or shortcut to add to the folder", "Klasöre eklenecek program ya da kısayol"),
                Filter = Lang.T("Programs and shortcuts|*.exe;*.lnk;*.url;*.bat;*.cmd|All files|*.*", "Programlar ve kısayollar|*.exe;*.lnk;*.url;*.bat;*.cmd|Tüm dosyalar|*.*"),
                DereferenceLinks = false,
            };
            if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
            string path = d.FileName;
            // The exe links the item to the program's tray icon (right click = its own menu) and notifications.
            string? exe = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path
                        : path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && Shortcut.Target(path) is string t && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t : null;
            Picked?.Invoke(new ItemDef { App = path, Title = Path.GetFileNameWithoutExtension(path), Exe = exe });
        }

        sealed class ChoiceList : Control
        {
            List<Choice> _rows = new();
            string? _empty;
            int _offset, _hover = -1;
            public event Action<Choice>? Clicked;
            float S => DeviceDpi / 96f;
            int Px(float v) => (int)Math.Round(v * S);
            int RowH => Px(44);
            int MaxOffset => Math.Max(0, _rows.Count * RowH - Height);

            public ChoiceList()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.BgDeep;
                Font = Theme.Ui(9.5f);
            }

            public void SetChoices(List<Choice> cs, string? empty, bool keepScroll)
            {
                _rows = cs; _empty = empty;
                _offset = keepScroll ? Math.Min(_offset, MaxOffset) : 0;
                Invalidate();
            }

            int At(int y) { int i = (y + _offset) / RowH; return y >= 0 && i < _rows.Count ? i : -1; }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                _offset = Math.Max(0, Math.Min(MaxOffset, _offset - e.Delta / 120 * RowH * 2));
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = At(e.Y);
                if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (e.Button != MouseButtons.Left) return;
                int i = At(e.Y);
                if (i >= 0) Clicked?.Invoke(_rows[i]);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (_rows.Count == 0 && _empty != null)
                {
                    TextRenderer.DrawText(g, _empty, Font, new Rectangle(0, Px(20), Width, Px(24)), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                    return;
                }
                int ip = Px(24);
                using var small = Theme.Ui(8f);
                using var gf = Theme.Glyphs(10f);
                var accent = Theme.SystemAccent;
                for (int i = 0; i < _rows.Count; i++)
                {
                    var r = new Rectangle(0, i * RowH - _offset, Width - Px(6), RowH);
                    if (r.Bottom < 0) continue;
                    if (r.Top > Height) break;
                    var c = _rows[i];
                    bool hot = i == _hover;
                    if (hot) { g.SmoothingMode = SmoothingMode.AntiAlias; Theme.FillRound(g, Theme.Hover, Rectangle.Inflate(r, 0, -Px(2)), Px(8)); }
                    g.SmoothingMode = SmoothingMode.Default;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImageUnscaled(c.Look.IconAt(ip, this), r.Left + Px(10), r.Top + (r.Height - ip) / 2);
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                    int tx = r.Left + Px(10) + ip + Px(12);
                    var plus = new Rectangle(r.Right - Px(36), r.Top + (r.Height - Px(26)) / 2, Px(26), Px(26));
                    TextRenderer.DrawText(g, c.Name, Font, new Rectangle(tx, r.Top + Px(5), plus.Left - tx - Px(6), Px(20)), Theme.Text,
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, c.Sub, small, new Rectangle(tx, r.Top + Px(24), plus.Left - tx - Px(6), Px(16)), Theme.Dim,
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    if (hot)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var b = new SolidBrush(accent)) g.FillEllipse(b, plus);
                        TextRenderer.DrawText(g, "", gf, plus, Color.FromArgb(16, 16, 16), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
                if (_rows.Count * RowH > Height)
                {
                    int total = _rows.Count * RowH;
                    int th = Math.Max(Px(30), Height * Height / total);
                    int ty = (int)((Height - th) * (_offset / (float)Math.Max(1, MaxOffset)));
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Theme.FillRound(g, Theme.Line, new Rectangle(Width - Px(4), ty, Px(4), th), Px(2));
                }
            }
        }
    }
}
