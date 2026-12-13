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
    internal sealed class TileGrid : Control
    {
        List<ItemRow> _rows = new();
        int _hover = -1, _down = -1, _offset;
        bool _hoverX;
        Point _downAt;
        bool _dragging;
        int _dropAt = -1;
        TextBox? _edit;
        ItemRow? _editing;

        public event Action<List<ItemRow>>? Reordered;
        public event Action<ItemRow, Point>? MenuRequested;
        public event Action<ItemRow, string>? Renamed;
        public event Action<ItemRow>? RemoveClicked;
        public event Action<Point>? Dragging;                  // screen point, while dragging
        public event Action<ItemRow, Point>? DroppedOutside;    // dropped outside the grid (screen point)

        public TileGrid()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.StandardDoubleClick, true);
            BackColor = Theme.Bg;
            Font = Theme.Ui(9f);
        }

        float S => DeviceDpi / 96f;
        int Px(float v) => (int)Math.Round(v * S);
        int TileW => Px(108);
        int TileH => Px(108);
        int Gap => Px(10);
        int Cols => Math.Max(1, (Width + Gap) / (TileW + Gap));
        int Total => (_rows.Count + Cols - 1) / Cols * (TileH + Gap);
        int MaxOffset => Math.Max(0, Total - Height);

        public void SetRows(List<ItemRow> rows)
        {
            CancelEdit();
            _rows = rows;
            _hover = _down = -1;
            _offset = Math.Min(_offset, MaxOffset);
            Invalidate();
        }

        Rectangle TileRect(int i) => new((i % Cols) * (TileW + Gap), (i / Cols) * (TileH + Gap) - _offset, TileW, TileH);
        Rectangle XRect(int i) { var r = TileRect(i); return new Rectangle(r.Right - Px(26), r.Top + Px(6), Px(20), Px(20)); }

        int At(Point p) { for (int i = 0; i < _rows.Count; i++) if (TileRect(i).Contains(p)) return i; return -1; }

        /// <summary>Where a dragged tile would land: the slot under the point.</summary>
        int SlotAt(Point p)
        {
            int c = Math.Max(0, Math.Min(Cols - 1, (p.X + Gap / 2) / (TileW + Gap)));
            int r = Math.Max(0, (p.Y + _offset) / (TileH + Gap));
            return Math.Min(_rows.Count - 1, r * Cols + c);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _offset = Math.Max(0, Math.Min(MaxOffset, _offset - e.Delta / 120 * Px(60)));
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); _offset = Math.Min(_offset, MaxOffset); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_down >= 0 && e.Button == MouseButtons.Left)
            {
                if (!_dragging && (Math.Abs(e.X - _downAt.X) > Px(6) || Math.Abs(e.Y - _downAt.Y) > Px(6))) { _dragging = true; Cursor = Cursors.SizeAll; }
                if (_dragging)
                {
                    _dropAt = ClientRectangle.Contains(e.Location) ? SlotAt(e.Location) : -1;
                    Dragging?.Invoke(PointToScreen(e.Location));
                    Invalidate();
                    return;
                }
            }
            int h = At(e.Location);
            bool x = h >= 0 && XRect(h).Contains(e.Location);
            if (h != _hover || x != _hoverX) { _hover = h; _hoverX = x; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!_dragging) { _hover = -1; Invalidate(); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            CommitEdit();
            if (e.Button != MouseButtons.Left) return;
            _down = At(e.Location);
            _downAt = e.Location;
            _dragging = false;
            Capture = true;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Capture = false;
            int i = At(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (i >= 0) MenuRequested?.Invoke(_rows[i], PointToScreen(e.Location));
                return;
            }
            int down = _down; _down = -1;
            if (_dragging)
            {
                _dragging = false; Cursor = Cursors.Default;
                int to = _dropAt; _dropAt = -1;
                Invalidate();
                if (down < 0) return;
                if (!ClientRectangle.Contains(e.Location)) { DroppedOutside?.Invoke(_rows[down], PointToScreen(e.Location)); return; }
                if (to < 0 || to == down) return;
                var order = _rows.ToList();
                var moved = order[down];
                order.RemoveAt(down);
                order.Insert(to, moved);
                moved.Auto = false;                 // put somewhere on purpose: a fixed item now
                Reordered?.Invoke(order);
                return;
            }
            if (i >= 0 && i == down && XRect(i).Contains(e.Location)) RemoveClicked?.Invoke(_rows[i]);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int i = At(e.Location);
            if (i >= 0 && !XRect(i).Contains(e.Location)) BeginRename(_rows[i]);
        }

        public void BeginRename(ItemRow row)
        {
            int i = _rows.IndexOf(row);
            if (i < 0) return;
            CancelEdit();
            var r = TileRect(i);
            _editing = row;
            _edit = new TextBox
            {
                Text = row.P.Name, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(30, 30, 30), ForeColor = Theme.Text,
                Font = Font, TextAlign = HorizontalAlignment.Center,
                Bounds = new Rectangle(r.Left + Px(6), r.Top + Px(70), r.Width - Px(12), Px(22)),
            };
            _edit.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelEdit(); }
            };
            _edit.LostFocus += (_, _) => CommitEdit();
            Controls.Add(_edit);
            _edit.Focus();
            _edit.SelectAll();
        }

        void CommitEdit()
        {
            if (_edit == null || _editing == null) return;
            var (row, text) = (_editing, _edit.Text.Trim());
            CancelEdit();
            Renamed?.Invoke(row, text);
        }

        void CancelEdit()
        {
            if (_edit == null) return;
            var e = _edit; _edit = null; _editing = null;
            Controls.Remove(e);
            e.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (_rows.Count == 0)
            {
                using var big = Theme.Glyphs(28f);
                var c = ClientRectangle;
                TextRenderer.DrawText(g, "", big, new Rectangle(0, c.Height / 2 - Px(60), c.Width, Px(44)), Color.FromArgb(90, 90, 90),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, Lang.T("This folder is empty", "Bu klasör boş"), Theme.Ui(11f, FontStyle.Bold), new Rectangle(0, c.Height / 2 - Px(8), c.Width, Px(24)), Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, Lang.T("Click something in the list on the right to put it here.", "Sağdaki listeden bir şeye tıkla, buraya gelsin."), Font, new Rectangle(0, c.Height / 2 + Px(20), c.Width, Px(20)), Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                return;
            }
            int ip = Px(40);
            var accent = Theme.SystemAccent;
            using var gx = Theme.Glyphs(8f);
            using var tag = Theme.Ui(7.5f);
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = TileRect(i);
                if (r.Bottom < 0 || r.Top > Height) continue;
                var row = _rows[i];
                bool lifted = _dragging && i == _down;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color fill = lifted ? Color.FromArgb(36, 36, 36) : i == _hover && !_dragging ? Color.FromArgb(62, 62, 62) : Color.FromArgb(53, 53, 53);
                Theme.FillRound(g, fill, r, Px(10));
                if (row.Auto)
                    using (var pen = new Pen(Color.FromArgb(90, 90, 90), Math.Max(1f, S)) { DashStyle = DashStyle.Dash })
                    using (var path = Theme.Round(Rectangle.Inflate(r, -1, -1), Px(10))) g.DrawPath(pen, path);
                if (_dragging && i == _dropAt && _dropAt != _down)
                    using (var pen = new Pen(accent, Math.Max(2f, 2 * S))) using (var path = Theme.Round(Rectangle.Inflate(r, -1, -1), Px(10))) g.DrawPath(pen, path);

                if (!lifted)
                {
                    g.SmoothingMode = SmoothingMode.Default;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(row.P.IconAt(ip, this), new Rectangle(r.Left + (r.Width - ip) / 2, r.Top + Px(18), ip, ip));
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    if (row.P.Open)
                        using (var b = new SolidBrush(Color.FromArgb(108, 203, 95))) g.FillEllipse(b, r.Left + Px(10), r.Top + Px(10), Px(8), Px(8));
                    if (_editing != row)
                        TextRenderer.DrawText(g, row.P.Name, Font, new Rectangle(r.Left + Px(6), r.Top + Px(66), r.Width - Px(12), Px(34)), Theme.Text,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    if (row.Auto)
                        TextRenderer.DrawText(g, "otomatik", tag, new Rectangle(r.Left, r.Bottom - Px(16), r.Width, Px(12)), Theme.Dim,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                    if (i == _hover && !_dragging)
                    {
                        var x = XRect(i);
                        g.FillEllipse(new SolidBrush(_hoverX ? Color.FromArgb(196, 52, 52) : Color.FromArgb(80, 80, 80)), x);
                        TextRenderer.DrawText(g, "", gx, x, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
            }
            if (Total > Height)
            {
                int th = Math.Max(Px(30), Height * Height / Total);
                int ty = (int)((Height - th) * (_offset / (float)Math.Max(1, MaxOffset)));
                Theme.FillRound(g, Theme.Line, new Rectangle(Width - Px(4), ty, Px(4), th), Px(2));
            }
        }
    }
}
