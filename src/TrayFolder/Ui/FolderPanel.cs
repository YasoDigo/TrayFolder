using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>The "folder" popup: a compact grid of tray icons, like Windows' own ^ menu.</summary>
    internal sealed class FolderPanel : Form
    {
        public event Action<PanelItem, bool, Point>? ItemClicked;   // item, right button, screen point
        public event Action? RefreshClicked;
        public event Action? EditClicked;

        List<PanelItem> _items = new();
        int _hover = -1, _down = -1;
        enum Btn { None, Edit, Refresh }
        Btn _hoverBtn;
        readonly ToolTip _tip = new() { InitialDelay = 400, ReshowDelay = 80, ShowAlways = true };
        int _tipFor = -2;
        public DateTime HiddenAt { get; private set; } = DateTime.MinValue;

        float S => DeviceDpi / 96f;
        int Px(float v) => (int)Math.Round(v * S);
        int Tile => Px(36);
        int IconPx => Px(16);
        int Pad => Px(6);
        int Bar => Px(34);
        // Balanced grid: up to 4 icons in one row, then at least two rows of (nearly) equal length,
        // at most 6 per row: 6 → 3×2, 8 → 4×2, 11 → 6+5, 13 → 5+5+3. A short wide strip is harder to aim
        // at than a compact block. The panel keeps 4 tiles' width for the title and buttons; a narrower
        // grid is centred in it.
        int Rows => _items.Count <= 4 ? 1 : Math.Max(2, (_items.Count + 5) / 6);
        int Cols => Math.Max(1, (_items.Count + Rows - 1) / Rows);
        int GridLeft => Pad + (Math.Max(Cols, 4) - Cols) * Tile / 2;

        public FolderPanel()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } // WS_EX_TOOLWINDOW
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.StyleWindow(Handle);
        }

        /// <summary>The folder currently shown.</summary>
        public string FolderId { get; private set; } = "";
        string _title = "";

        public void SetItems(string folderId, string title, List<PanelItem> items)
        {
            FolderId = folderId;
            _title = title;
            _items = items;
            _hover = _down = -1;
            if (Visible) { Place(); Invalidate(); }
        }

        internal Size Wanted() => new(Pad * 2 + Math.Max(Cols, 4) * Tile, Pad * 2 + Rows * Tile + Bar);

        /// <summary>Where the mouse was when the folder icon was clicked; the panel always sits there.</summary>
        public Point ClickPoint { get; private set; }

        /// <summary>Shows the panel above the given point (the mouse at the click), inside the work area.</summary>
        public void ShowAt(Point anchor)
        {
            if (!IsHandleCreated) CreateHandle();
            ClickPoint = anchor;
            Place();
            Show();
            Place();          // showing on a screen with another scale can move/resize the window
            Activate();
        }

        /// <summary>Centres the panel on the anchor, just above it (or above the taskbar when the anchor is on it).</summary>
        void Place()
        {
            var wa = Screen.FromPoint(ClickPoint).WorkingArea;
            var size = Wanted();
            int gap = Px(12);
            int x = Math.Max(wa.Left + gap, Math.Min(ClickPoint.X - size.Width / 2, wa.Right - size.Width - gap));
            int bottom = Math.Min(wa.Bottom - gap, ClickPoint.Y - gap);
            int y = Math.Max(wa.Top + gap, bottom - size.Height);
            var want = new Rectangle(x, y, size.Width, size.Height);
            if (Bounds != want) Bounds = want;
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            // Windows suggests a rectangle for the new scale that is not where we want the panel: re-place it.
            base.OnDpiChanged(e);
            if (Visible) BeginInvoke(Place);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) Log.Write($"panel at {Bounds} for mouse {ClickPoint} (dpi {DeviceDpi})");
        }

        /// <summary>
        /// Set while the icons inside ^ are read with the panel open: that invisible menu takes the
        /// foreground for a moment, which must not close the panel. Anything else still does.
        /// </summary>
        public Func<bool>? KeepOpen;

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (KeepOpen?.Invoke() == true) return;
            HidePanel();
        }

        public void HidePanel()
        {
            if (!Visible) return;
            _tip.Hide(this); _tipFor = -2;
            Hide();
            HiddenAt = DateTime.Now;
            Log.Write("panel hidden");
        }

        // ------------------------------------------------------------ layout

        Rectangle TileRect(int i) => new(GridLeft + (i % Cols) * Tile, Pad + (i / Cols) * Tile, Tile, Tile);
        int BarTop => Height - Bar;
        Rectangle RefreshRect => new(Width - Px(6) - Px(28), BarTop + Px(5), Px(28), Bar - Px(10));
        Rectangle EditRect => new(RefreshRect.Left - Px(2) - Px(28), BarTop + Px(5), Px(28), Bar - Px(10));

        int HitTile(Point p)
        {
            for (int i = 0; i < _items.Count; i++) if (TileRect(i).Contains(p)) return i;
            return -1;
        }

        Btn HitBtn(Point p) => EditRect.Contains(p) ? Btn.Edit : RefreshRect.Contains(p) ? Btn.Refresh : Btn.None;

        // ------------------------------------------------------------ mouse

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTile(e.Location);
            Btn hb = HitBtn(e.Location);
            if (h != _hover || hb != _hoverBtn) { _hover = h; _hoverBtn = hb; Invalidate(); }

            int tipKey = h >= 0 ? h : hb == Btn.Refresh ? -1 : hb == Btn.Edit ? -3 : -2;
            if (tipKey == _tipFor) return;
            _tipFor = tipKey;
            if (h >= 0)
            {
                var r = TileRect(h);
                var it = _items[h];
                string t = (it.Open ? it.Name + Lang.T("  ·  running", "  ·  açık") : it.Name) + (it.Badge == 0 ? "" : $"  ·  {it.BadgeWhy ?? Lang.T("new", "yeni")}");
                _tip.Show(t, this, r.Left, r.Bottom + Px(2), 5000);
            }
            else if (hb == Btn.Refresh) _tip.Show(Lang.T("Refresh the list", "Listeyi yenile"), this, RefreshRect.Left, RefreshRect.Bottom + Px(2), 2000);
            else if (hb == Btn.Edit) _tip.Show(Lang.T("Edit folders", "Klasörleri düzenle"), this, EditRect.Left, EditRect.Bottom + Px(2), 2000);
            else _tip.Hide(this);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = _down = -1; _hoverBtn = Btn.None; _tipFor = -2; _tip.Hide(this); Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _down = HitTile(e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int down = _down; _down = -1; Invalidate();
            switch (HitBtn(e.Location))
            {
                case Btn.Edit: EditClicked?.Invoke(); return;
                case Btn.Refresh: RefreshClicked?.Invoke(); return;
            }
            int i = HitTile(e.Location);
            if (i < 0 || i != down || (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right)) return;
            var r = TileRect(i);
            ItemClicked?.Invoke(_items[i], e.Button == MouseButtons.Right, PointToScreen(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2)));
        }

        // ------------------------------------------------------------ paint

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;   // icons are pre-sized: draw 1:1
            g.PixelOffsetMode = PixelOffsetMode.Half;

            int ip = IconPx;
            for (int i = 0; i < _items.Count; i++)
            {
                var r = TileRect(i);
                if (i == _hover)
                    Theme.FillRound(g, i == _down ? Theme.Pressed : Theme.Hover, Rectangle.Inflate(r, -Px(2), -Px(2)), Px(4));
                Theme.DrawTile(g, r, S, _items[i].IconAt(ip, this), _items[i].Open, i == _hover);
                if (_items[i].Badge > 0) Theme.DrawBadge(g, r, S, _items[i].Badge);
            }

            if (_items.Count == 0)
            {
                using var f = Theme.Ui(9f);
                TextRenderer.DrawText(g, Lang.T("Empty folder", "Klasör boş"), f, new Rectangle(Pad, Pad, Width - Pad * 2, Tile), Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            // Bottom bar: darker strip with "Düzenle" and refresh.
            using (var b = new SolidBrush(Theme.BgDeep)) g.FillRectangle(b, 0, BarTop, Width, Bar);
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, BarTop, Width, BarTop);

            if (_hoverBtn == Btn.Edit) Theme.FillRound(g, Theme.Hover, EditRect, Px(4));
            if (_hoverBtn == Btn.Refresh) Theme.FillRound(g, Theme.Hover, RefreshRect, Px(4));

            using var glyph = Theme.Glyphs(9f);
            using var text = Theme.Ui(9f);
            var tr = new Rectangle(Px(12), BarTop, EditRect.Left - Px(16), Bar);
            TextRenderer.DrawText(g, _title, text, tr, Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "", glyph, EditRect, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "", glyph, RefreshRect, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
