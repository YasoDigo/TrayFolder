using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>
    /// The "Icons" page: every saved item with the icon it shows, the program that icon is linked to,
    /// the remembered normal look beside the present one, and the ways to put a wrong one right.
    /// </summary>
    internal sealed class IconPage : Panel
    {
        internal sealed class Row
        {
            public FolderDef Folder = null!;
            public PanelItem P = null!;
            public string Link = "";             // "Steam.exe · its own program"
            public string? Path;                  // the whole path, for the tooltip
            public Bitmap? Normal, Now;
            public bool Differs, Doubtful;
        }

        readonly Settings _s;
        readonly Func<List<TrayItem>> _trays;
        readonly Action _changed;
        readonly Action<Action> _reread;
        readonly IconList _list;
        readonly Label _note;
        readonly ModernButton _readAll;
        readonly ContextMenuStrip _menu = new();
        bool _reading;

        /// <param name="reread">Reads all tray icons again now, then calls back.</param>
        public IconPage(Settings s, Func<List<TrayItem>> trays, Action changed, Action<Action> reread)
        {
            _s = s; _trays = trays; _changed = changed; _reread = reread;
            BackColor = Theme.Bg;
            Padding = new Padding(22, 14, 22, 12);
            DarkMenu.Apply(_menu);

            var head = new Panel { Dock = DockStyle.Top, Height = 44 };
            _readAll = new ModernButton(false) { Text = "  " + Lang.T("Read the icons now", "Simgeleri şimdi oku"), Dock = DockStyle.Right, Width = 170 };
            _readAll.Click += (_, _) => Reread(Lang.T("The icons were read again.", "Simgeler yeniden okundu."));
            var right = new Panel { Dock = DockStyle.Right, Width = 170, Padding = new Padding(0, 4, 0, 8) };
            right.Controls.Add(_readAll);
            _note = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Dim, Font = Theme.Ui(9f), TextAlign = ContentAlignment.MiddleLeft, Text = Intro, AutoEllipsis = true };
            head.Controls.Add(_note);
            head.Controls.Add(right);

            _list = new IconList { Dock = DockStyle.Fill };
            _list.ChangeClicked += ShowMenu;
            _list.WrongClicked += Wrong;

            Controls.Add(_list);
            Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
            Controls.Add(head);
        }

        static string Intro => Lang.T("Each item's saved icon and the program it is linked to. Correct a wrong one or have it read again.", "Her öğenin kayıtlı simgesi ve bağlı olduğu program. Yanlış olanı düzelt ya da yeniden aldır.");

        /// <summary>Puts the list together again from what is known now.</summary>
        public void Reload()
        {
            var trays = _trays();
            var rows = new List<Row>();
            foreach (var f in _s.Folders)
                foreach (var d in f.Items)
                {
                    var t = Catalog.Find(trays, d);
                    var p = new PanelItem { Id = d.Id, Def = d, App = d.App, Exe = d.Exe ?? t?.Exe, Tray = t };
                    p.Name = d.Label ?? (d.App != null ? AppCatalog.NameOf(d.App, d.Title) : t?.Name ?? d.Title ?? Lang.T("(not running)", "(çalışmıyor)"));
                    var r = new Row { Folder = f, P = p };
                    string? sig = _s.SeenIcon.GetValueOrDefault(d.Id);
                    r.Normal = IconBook.Picture(sig);
                    if (LiveIcons.For(t) is LiveIcon li)
                    {
                        r.Now = li.Image;
                        r.Differs = sig != null && !LiveIcons.Same(sig, li.Sig);
                    }
                    (r.Link, r.Path, r.Doubtful) = Describe(d, t, seenBefore: sig != null);
                    rows.Add(r);
                }
            _list.SetRows(rows);
        }

        /// <summary>Whose tray icon it is, in words; and is it worth a second look.</summary>
        internal static (string Text, string? Path, bool Doubtful) Describe(ItemDef d, TrayItem? t, bool seenBefore)
        {
            string? exe = t?.Exe ?? d.TrayExe;
            if (t == null && exe == null) return (seenBefore || d.Tray != null ? Lang.T("Not running now", "Şu an kapalı") : Lang.T("No tray icon seen yet", "Tray simgesi henüz görülmedi"), null, false);
            if (exe == null) return (Lang.T($"\"{t!.Name}\" · program unknown", $"\"{t!.Name}\" · programı bilinmiyor"), null, true);
            string file = System.IO.Path.GetFileName(exe), closed = t == null ? Lang.T(" · not running now", " · şu an kapalı") : "";
            if (d.TrayChosen) return (Lang.T($"{file} · chosen by hand{closed}", $"{file} · elle seçildi{closed}"), exe, false);
            bool own = (d.Exe == null && d.App == null) || Running.Score(d.Exe, d.App, exe) == 3;
            return own ? (Lang.T($"{file} · its own program{closed}", $"{file} · kendi programı{closed}"), exe, false) : (Lang.T($"{file} · another program{closed}", $"{file} · başka bir program{closed}"), exe, true);
        }

        // ------------------------------------------------------------ putting right

        void Say(string text) => _note.Text = text;

        void Reread(string done)
        {
            if (_reading) return;
            _reading = true;
            _readAll.Enabled = false;
            Say(Lang.T("Reading the icons…", "Simgeler okunuyor…"));
            _reread(() =>
            {
                _reading = false;
                if (IsDisposed) return;
                _readAll.Enabled = true;
                Reload();
                Say(done);
            });
        }

        void Wrong(Row r)
        {
            string? refused = IconBook.Wrong(_s, r.P.Def!, r.P.Tray);
            r.P.ForgetPictures();
            _changed();
            Reload();
            Reread(refused != null ? Lang.T($"{r.P.Name}: {refused} will not be linked to this item again. Its icon was read anew.", $"{r.P.Name}: {refused} artık bu öğeye bağlanmayacak. Simgesi yeniden alındı.")
                                   : Lang.T($"{r.P.Name}: the saved icon was deleted and read anew.", $"{r.P.Name}: kayıtlı simge silindi ve yeniden alındı."));
        }

        void ShowMenu(Row r, Point screen)
        {
            var d = r.P.Def!;
            _menu.Items.Clear();
            _menu.Items.Add(new MenuHeader(Lang.T("Picture to show", "Gösterilecek resim")));
            _menu.Items.Add(new GlyphItem(Lang.T("Live tray icon", "Canlı tray simgesi"), "", (_, _) => Picture(r, null)) { Checked = d.Picture == null });
            _menu.Items.Add(new GlyphItem(Lang.T("The program's own icon", "Programın kendi simgesi"), "", (_, _) => Picture(r, "app")) { Checked = d.Picture == "app" });
            _menu.Items.Add(new GlyphItem(Lang.T("From a file…", "Dosyadan seç…"), "", (_, _) => PickFile(r)) { Checked = d.Picture == "file" });
            _menu.Items.Add(new ToolStripSeparator());

            var link = new GlyphItem(Lang.T("Linked tray icon", "Bağlı olduğu tray simgesi"), "");
            foreach (var t in _trays().Where(t => !t.Unseen).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var tt = t;
                string name = t.Name.Length > 46 ? t.Name.Substring(0, 45) + "…" : t.Name;
                link.DropDownItems.Add(new GlyphItem(name.Replace("&", "&&"), null, (_, _) => LinkTo(r, tt)) { Checked = r.P.Tray?.Id == t.Id });
            }
            if (link.DropDownItems.Count == 0) link.Enabled = false;
            else DarkMenu.Apply((ToolStripDropDownMenu)link.DropDown);
            _menu.Items.Add(link);
            if (r.Differs)
                _menu.Items.Add(new GlyphItem(Lang.T("Its present look is normal", "Şimdiki hali normal say"), "", (_, _) =>
                {
                    if (!IconBook.NowIsNormal(_s, d, r.P.Tray)) return;
                    Done(Lang.T($"{r.P.Name}: the present look counts as normal now.", $"{r.P.Name}: şimdiki hali normal sayılacak."));
                }));
            if (d.NotTray is { Count: > 0 } no)
                _menu.Items.Add(new GlyphItem(Lang.T($"Forget what I called wrong ({no.Count})", $"\"Yanlış\" dediklerimi unut ({no.Count})"), "", (_, _) => { d.NotTray = null; Done(Lang.T($"{r.P.Name}: the refused programs are forgotten.", $"{r.P.Name}: reddedilen programlar unutuldu.")); }));
            _menu.Show(screen);
        }

        void Done(string text) { _changed(); Reload(); Say(text); }

        void Picture(Row r, string? which)
        {
            var d = r.P.Def!;
            OwnPicture.Clear(d);
            d.Picture = which;
            Done(which == null ? Lang.T($"{r.P.Name}: the live icon will be shown.", $"{r.P.Name}: canlı simge gösterilecek.") : Lang.T($"{r.P.Name}: the program's own icon will always be shown.", $"{r.P.Name}: hep programın kendi simgesi gösterilecek."));
        }

        void PickFile(Row r)
        {
            using var dlg = new OpenFileDialog
            {
                Title = Lang.T("Icon for " + r.P.Name, r.P.Name + " için simge"),
                Filter = Lang.T("Icon, picture or program|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.exe;*.lnk|All files|*.*", "Simge, resim ya da program|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.exe;*.lnk|Tüm dosyalar|*.*"),
                DereferenceLinks = false,
            };
            if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
            if (OwnPicture.Set(r.P.Def!, dlg.FileName)) Done(Lang.T($"{r.P.Name}: the icon you chose will be shown.", $"{r.P.Name}: seçtiğin simge gösterilecek."));
            else Say(Lang.T($"There is no usable icon in {Path.GetFileName(dlg.FileName)}.", $"{Path.GetFileName(dlg.FileName)} içinde kullanılabilir bir simge yok."));
        }

        void LinkTo(Row r, TrayItem t)
        {
            IconBook.Choose(_s, r.P.Def!, t);
            Done(Lang.T($"{r.P.Name}: now linked to the icon \"{t.Name}\".", $"{r.P.Name}: artık \"{t.Name}\" simgesine bağlı."));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _menu.Dispose();
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ the list

        sealed class IconList : Control
        {
            List<Row> _rows = new();
            int _offset, _hover = -1, _hotButton = -1;
            readonly ToolTip _tip = new() { InitialDelay = 500 };
            string? _tipText;
            public event Action<Row, Point>? ChangeClicked;
            public event Action<Row>? WrongClicked;

            float S => DeviceDpi / 96f;
            int Px(float v) => (int)Math.Round(v * S);
            int RowH => Px(58);
            int HeadH => Px(26);
            int MaxOffset => Math.Max(0, _rows.Count * RowH + HeadH - Height);

            public IconList()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.Bg;
                Font = Theme.Ui(9.5f);
            }

            public void SetRows(List<Row> rows)
            {
                foreach (var r in _rows) r.Normal?.Dispose();
                _rows = rows;
                _offset = Math.Min(_offset, MaxOffset);
                Invalidate();
            }

            Rectangle RowRect(int i) => new(0, HeadH + i * RowH - _offset, Width - Px(10), RowH - Px(6));
            Rectangle WrongRect(Rectangle r) => new(r.Right - Px(10) - Px(126), r.Top + (r.Height - Px(30)) / 2, Px(126), Px(30));
            Rectangle ChangeRect(Rectangle r) { var w = WrongRect(r); return new(w.Left - Px(8) - Px(92), w.Top, Px(92), w.Height); }
            /// <summary>The columns of the remembered and the present look.</summary>
            Rectangle LookRect(Rectangle r, int n) { var c = ChangeRect(r); return new(c.Left - Px(18) - (2 - n) * Px(58), r.Top, Px(58), r.Height); }

            int At(Point p)
            {
                if (p.Y < HeadH) return -1;
                for (int i = 0; i < _rows.Count; i++) if (RowRect(i).Contains(p)) return i;
                return -1;
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                _offset = Math.Max(0, Math.Min(MaxOffset, _offset - e.Delta / 120 * RowH));
                Invalidate();
            }

            protected override void OnResize(EventArgs e) { base.OnResize(e); _offset = Math.Max(0, Math.Min(_offset, MaxOffset)); }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int h = At(e.Location), b = -1;
                string? tip = null;
                if (h >= 0)
                {
                    var r = RowRect(h);
                    b = ChangeRect(r).Contains(e.Location) ? 0 : WrongRect(r).Contains(e.Location) ? 1 : -1;
                    tip = b == 0 ? Lang.T("Choose another picture, or link another tray icon", "Başka bir resim seç ya da başka bir tray simgesine bağla")
                        : b == 1 ? Lang.T("Delete the saved icon and read it anew. If it belongs to another program, that one is never linked again.", "Kayıtlı simgeyi sil ve yeniden al. Başka bir programa bağlıysa o program bir daha bağlanmaz.")
                        : LookRect(r, 0).Contains(e.Location) ? Lang.T("How the icon looks when there is nothing new. A red dot appears when it looks different now.", "Yeni bir şey yokken simgenin hali. Şimdiki bundan farklıysa kırmızı nokta çıkar.")
                        : LookRect(r, 1).Contains(e.Location) ? Lang.T("How the icon looks now", "Simgenin şu anki hali")
                        : _rows[h].Path;
                }
                if (h != _hover || b != _hotButton) { _hover = h; _hotButton = b; Cursor = b >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
                if (tip != _tipText) { _tipText = tip; _tip.SetToolTip(this, tip); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = _hotButton = -1; Invalidate(); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                int i = At(e.Location);
                if (i < 0) return;
                var r = RowRect(i);
                var change = ChangeRect(r);
                if (e.Button == MouseButtons.Right) ChangeClicked?.Invoke(_rows[i], PointToScreen(e.Location));
                else if (change.Contains(e.Location)) ChangeClicked?.Invoke(_rows[i], PointToScreen(new Point(change.Left, change.Bottom + Px(4))));
                else if (WrongRect(r).Contains(e.Location)) WrongClicked?.Invoke(_rows[i]);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                using var small = Theme.Ui(8.5f);
                using var tiny = Theme.Ui(8f);
                using var gf = Theme.Glyphs(9f);
                const TextFormatFlags Left = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
                const TextFormatFlags Mid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
                if (_rows.Count == 0)
                {
                    TextRenderer.DrawText(g, Lang.T("There is nothing in the folders", "Klasörlerde kayıtlı öğe yok"), Font, new Rectangle(0, Px(40), Width, Px(24)), Theme.Dim, Mid);
                    return;
                }
                int ip = Px(24);
                for (int i = 0; i < _rows.Count; i++)
                {
                    var r = RowRect(i);
                    if (r.Bottom < HeadH) continue;
                    if (r.Top > Height) break;
                    var row = _rows[i];
                    Theme.FillRound(g, i == _hover ? Color.FromArgb(56, 56, 56) : Color.FromArgb(50, 50, 50), r, Px(7));

                    var pic = row.P.IconAt(ip, this);
                    g.DrawImage(pic, new Rectangle(r.Left + Px(14), r.Top + (r.Height - ip) / 2, ip, ip));

                    int tx = r.Left + Px(14) + ip + Px(14), tw = LookRect(r, 0).Left - tx - Px(10);
                    TextRenderer.DrawText(g, row.P.Name, Font, new Rectangle(tx, r.Top + Px(6), tw, Px(21)), Theme.Text, Left);
                    string pick = row.P.Def!.Picture switch { "file" => Lang.T(" · your own picture", " · resmi sen seçtin"), "app" => Lang.T(" · the program's own picture", " · programın kendi resmi"), _ => "" };
                    TextRenderer.DrawText(g, row.Folder.Name + "  ·  " + row.Link + pick, small, new Rectangle(tx, r.Top + Px(27), tw, Px(18)), row.Doubtful ? Warm : Theme.Dim, Left);

                    Look(g, LookRect(r, 0), row.Normal, false, small);
                    Look(g, LookRect(r, 1), row.Now, row.Differs, small);

                    Button(g, ChangeRect(r), "", Lang.T("Change", "Değiştir"), i == _hover && _hotButton == 0, small, gf);
                    Button(g, WrongRect(r), "", Lang.T("Wrong, redo", "Yanlış, yenile"), i == _hover && _hotButton == 1, small, gf);
                }

                // the column names stay in place over the scrolling rows
                using (var bg = new SolidBrush(BackColor)) g.FillRectangle(bg, 0, 0, Width, HeadH);
                var first = new Rectangle(0, 0, Width - Px(10), HeadH);
                TextRenderer.DrawText(g, Lang.T("Item", "Öğe"), tiny, new Rectangle(Px(14), 0, Px(200), HeadH - Px(4)), Theme.Dim, Left);
                TextRenderer.DrawText(g, Lang.T("Saved", "Kayıtlı"), tiny, LookRect(first, 0) with { Height = HeadH - Px(4) }, Theme.Dim, Mid);
                TextRenderer.DrawText(g, Lang.T("Now", "Şimdi"), tiny, LookRect(first, 1) with { Height = HeadH - Px(4) }, Theme.Dim, Mid);

                if (MaxOffset > 0)
                {
                    int view = Height - HeadH, total = _rows.Count * RowH;
                    int th = Math.Max(Px(30), view * view / total);
                    int ty = HeadH + (int)((view - th) * (_offset / (float)MaxOffset));
                    Theme.FillRound(g, Color.FromArgb(80, 80, 80), new Rectangle(Width - Px(4), ty, Px(4), th), Px(2));
                }
            }

            static readonly Color Warm = Color.FromArgb(255, 190, 110);

            void Look(Graphics g, Rectangle c, Bitmap? pic, bool differs, Font f)
            {
                if (pic == null)
                {
                    TextRenderer.DrawText(g, "–", f, c, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    return;
                }
                int box = Px(30), p = Px(16);
                var plate = new Rectangle(c.Left + (c.Width - box) / 2, c.Top + (c.Height - box) / 2, box, box);
                Theme.FillRound(g, Color.FromArgb(34, 34, 34), plate, Px(5));
                var old = g.InterpolationMode;
                g.InterpolationMode = pic.Width == p ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.DrawImage(pic, new Rectangle(plate.Left + (box - p) / 2, plate.Top + (box - p) / 2, p, p));
                g.InterpolationMode = old;
                if (!differs) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var dot = new SolidBrush(Theme.BadgeColor);
                g.FillEllipse(dot, plate.Right - Px(5), plate.Top - Px(3), Px(8), Px(8));
                g.SmoothingMode = SmoothingMode.Default;
            }

            void Button(Graphics g, Rectangle r, string glyph, string text, bool hot, Font f, Font gf)
            {
                Theme.FillRound(g, hot ? Color.FromArgb(84, 84, 84) : Color.FromArgb(66, 66, 66), r, Px(5));
                int tw = TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.NoPadding).Width, w = Px(20) + tw, x = r.Left + (r.Width - w) / 2;
                Theme.DrawCentred(g, glyph, gf, new Rectangle(x, r.Top, Px(14), r.Height), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                Theme.DrawCentred(g, text, f, new Rectangle(x + Px(20), r.Top, tw + 2, r.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { _tip.Dispose(); foreach (var r in _rows) r.Normal?.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
