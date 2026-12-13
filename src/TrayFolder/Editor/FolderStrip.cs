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
    internal sealed class FolderStrip : Control
    {
        readonly Settings _s;
        string _selId = "";
        int _hover = -1;
        FolderDef? _drop;
        public string SelectedId { get => _selId; set { _selId = value; Invalidate(); } }
        public FolderDef? DropTarget { get => _drop; set { if (_drop != value) { _drop = value; Invalidate(); } } }
        public event Action<FolderDef>? Selected, RenameRequested;
        public event Action<FolderDef, Point>? MenuRequested;
        public event Action? AddClicked;

        public FolderStrip(Settings s)
        {
            _s = s;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.StandardDoubleClick, true);
            BackColor = Theme.BgDeep;
            Font = Theme.Ui(9.5f);
        }

        float S => DeviceDpi / 96f;
        int Px(float v) => (int)Math.Round(v * S);

        /// <summary>The chips' places; the last one is "+".</summary>
        List<Rectangle> Chips()
        {
            var list = new List<Rectangle>();
            int x = Px(18), h = Px(40), y = (Height - h) / 2;
            using var g = CreateGraphics();
            foreach (var f in _s.Folders)
            {
                int tw = TextRenderer.MeasureText(g, f.Name, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                int w = Px(14) + Px(18) + Px(10) + Math.Min(tw, Px(160)) + Px(10) + Px(22) + Px(10);
                list.Add(new Rectangle(x, y, w, h));
                x += w + Px(8);
            }
            list.Add(new Rectangle(x, y, h, h));
            return list;
        }

        int At(Point p) { var c = Chips(); for (int i = 0; i < c.Count; i++) if (c[i].Contains(p)) return i; return -1; }

        public FolderDef? FolderAt(Point client)
        {
            int i = At(client);
            return i >= 0 && i < _s.Folders.Count ? _s.Folders[i] : null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = At(e.Location);
            if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = At(e.Location);
            if (i < 0) return;
            if (i == _s.Folders.Count) { if (e.Button == MouseButtons.Left) AddClicked?.Invoke(); return; }
            var f = _s.Folders[i];
            if (e.Button == MouseButtons.Right) MenuRequested?.Invoke(f, PointToScreen(e.Location));
            else if (e.Button == MouseButtons.Left) Selected?.Invoke(f);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (FolderAt(e.Location) is FolderDef f) RenameRequested?.Invoke(f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var chips = Chips();
            var accent = Theme.SystemAccent;
            using var gf = Theme.Glyphs(12f);
            using var small = Theme.Ui(8f, FontStyle.Bold);
            for (int i = 0; i < chips.Count; i++)
            {
                var r = chips[i];
                if (i == _s.Folders.Count)
                {
                    Theme.FillRound(g, i == _hover ? Theme.Hover : Color.FromArgb(40, 40, 40), r, r.Height / 2);
                    TextRenderer.DrawText(g, "", gf, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    continue;
                }
                var f = _s.Folders[i];
                bool sel = f.Id == _selId, drop = f == _drop;
                Color fill = sel ? accent : drop ? Color.FromArgb(70, accent) : i == _hover ? Theme.Hover : Color.FromArgb(44, 44, 44);
                Theme.FillRound(g, fill, r, r.Height / 2);
                if (drop) using (var pen = new Pen(accent, Math.Max(2f, 2 * S))) using (var path = Theme.Round(Rectangle.Inflate(r, -1, -1), r.Height / 2 - 1)) g.DrawPath(pen, path);
                var fg = sel ? Color.FromArgb(16, 16, 16) : Theme.Text;
                Theme.DrawCentred(g, f.Glyph, gf, new Rectangle(r.Left + Px(14), r.Top, Px(18), r.Height), fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                int tx = r.Left + Px(14) + Px(18) + Px(10);
                var count = new Rectangle(r.Right - Px(10) - Px(22), r.Top + (r.Height - Px(20)) / 2, Px(22), Px(20));
                Theme.DrawCentred(g, f.Name, Font, new Rectangle(tx, r.Top, count.Left - tx - Px(6), r.Height), fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                Theme.FillRound(g, sel ? Color.FromArgb(50, 0, 0, 0) : Color.FromArgb(28, 255, 255, 255), count, count.Height / 2);
                Theme.DrawCentred(g, f.Items.Count.ToString(), small, count, fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}
