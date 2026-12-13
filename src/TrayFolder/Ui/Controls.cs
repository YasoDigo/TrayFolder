using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TrayFolder
{
    // ================================================================ button

    /// <summary>
    /// A Windows 11 style button: rounded, a soft fill that lightens on hover, an optional Fluent glyph
    /// in front ("\uE710  Ekle"), and an accent-coloured primary look for the main action.
    /// </summary>
    internal sealed class ModernButton : Button
    {
        readonly bool _primary;
        bool _hover, _down;

        public ModernButton(bool primary)
        {
            _primary = primary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Font = Theme.Ui(9f);
            Height = 32;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = _down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = DeviceDpi / 96f;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill, fg;
            if (!Enabled) { fill = Color.FromArgb(50, 50, 50); fg = Color.FromArgb(110, 110, 110); }
            else if (_primary)
            {
                var a = Theme.Accent;
                fill = _down ? ControlPaint.Dark(a, 0.1f) : _hover ? ControlPaint.Light(a, 0.15f) : a;
                fg = Color.FromArgb(10, 10, 10);
            }
            else { fill = _down ? Theme.Pressed : _hover ? Color.FromArgb(70, 70, 70) : Color.FromArgb(58, 58, 58); fg = Theme.Text; }
            Theme.FillRound(g, fill, r, (int)(5 * s));
            if (!_primary && Enabled)
            {
                using var pen = new Pen(Color.FromArgb(_hover ? 78 : 68, _hover ? 78 : 68, _hover ? 78 : 68));
                using var path = Theme.Round(r, (int)(5 * s));
                g.DrawPath(pen, path);
            }

            string text = Text.Trim();
            string? glyph = text.Length > 0 && text[0] >= '\uE000' && text[0] <= '\uF8FF' ? text.Substring(0, 1) : null;
            string label = glyph != null ? text.Substring(1).Trim() : text;
            using var gf = Theme.Glyphs(9f);
            var ls = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding);
            int gw = glyph != null ? (int)(22 * s) : 0;
            int x = (Width - gw - ls.Width) / 2;
            if (glyph != null)
                Theme.DrawCentred(g, glyph, gf, new Rectangle(x, 0, (int)(16 * s), Height), fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            Theme.DrawCentred(g, label, Font, new Rectangle(x + gw, 0, ls.Width + 2, Height), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(Theme.Text, s) { DashStyle = DashStyle.Solid };
                using var path = Theme.Round(Rectangle.Inflate(r, -(int)(2 * s), -(int)(2 * s)), (int)(4 * s));
                g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>A row of choices of which one is on (Windows 11 "segmented" look).</summary>
    internal sealed class Segments : Control
    {
        readonly string[] _items;
        int _hover = -1;
        public int Index { get; private set; }
        public event Action? Changed;

        public Segments(params string[] items)
        {
            _items = items;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Ui(9f);
            Cursor = Cursors.Hand;
        }

        float S => DeviceDpi / 96f;

        Rectangle Part(int i, Graphics? g = null)
        {
            // widths follow the text
            int pad = (int)(14 * S), x = (int)(3 * S);
            for (int k = 0; k < _items.Length; k++)
            {
                int w = TextRenderer.MeasureText(_items[k], Font).Width + 2 * pad;
                if (k == i) return new Rectangle(x, (int)(3 * S), w, Height - (int)(6 * S));
                x += w;
            }
            return Rectangle.Empty;
        }

        int At(Point p) { for (int i = 0; i < _items.Length; i++) if (Part(i).Contains(p)) return i; return -1; }

        public void Select(int i) { if (i == Index) return; Index = i; Invalidate(); Changed?.Invoke(); }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = At(e.Location); if (h != _hover) { _hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = At(e.Location);
            if (i >= 0) Select(i);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var last = Part(_items.Length - 1);
            var outer = new Rectangle(0, 0, last.Right + (int)(3 * S), Height - 1);
            Theme.FillRound(g, Color.FromArgb(36, 36, 36), outer, (int)(6 * S));
            for (int i = 0; i < _items.Length; i++)
            {
                var r = Part(i);
                if (i == Index) Theme.FillRound(g, Color.FromArgb(64, 64, 64), r, (int)(5 * S));
                else if (i == _hover) Theme.FillRound(g, Color.FromArgb(48, 48, 48), r, (int)(5 * S));
                TextRenderer.DrawText(g, _items[i], Font, r, i == Index ? Theme.Text : Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (i == Index)
                    Theme.FillRound(g, Theme.Accent, new Rectangle(r.Left + r.Width / 2 - (int)(8 * S), r.Bottom - (int)(3 * S), (int)(16 * S), (int)(2 * S)), (int)(1 * S));
            }
        }
    }

    /// <summary>A Windows 11 style text box frame: rounded fill, a line at the bottom that turns accent while typing.</summary>
    internal sealed class TextFrame : Panel
    {
        public readonly TextBox Box;

        public TextFrame(float pt)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Field, ForeColor = Theme.Text, Font = Theme.Ui(pt) };
            Controls.Add(Box);
            Box.GotFocus += (_, _) => Invalidate();
            Box.LostFocus += (_, _) => Invalidate();
            Cursor = Cursors.IBeam;
            Click += (_, _) => Box.Focus();
        }

        public static readonly Color Field = Color.FromArgb(50, 50, 50);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = (int)(10 * DeviceDpi / 96f);
            Box.SetBounds(pad, (Height - Box.Height) / 2, Width - 2 * pad, Box.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = DeviceDpi / 96f;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, Field, r, (int)(5 * s));
            using (var pen = new Pen(Color.FromArgb(64, 64, 64)))
            using (var path = Theme.Round(r, (int)(5 * s)))
                g.DrawPath(pen, path);
            // the bottom line: thin grey, or a thicker accent line while the box has the focus
            bool on = Box.Focused;
            int lh = on ? Math.Max(2, (int)(2 * s)) : 1;
            g.SmoothingMode = SmoothingMode.None;
            using var line = new SolidBrush(on ? Theme.Accent : Color.FromArgb(120, 120, 120));
            g.FillRectangle(line, (int)(4 * s), Height - lh, Width - (int)(8 * s), lh);
        }
    }

    // ================================================================ glyph picker button

    internal sealed class GlyphButton : Control
    {
        public readonly string Glyph;
        bool _on, _hover;
        public bool On { get => _on; set { _on = value; Invalidate(); } }

        public GlyphButton(string glyph, string name)
        {
            Glyph = glyph;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Size = new Size(30, 30);
            Margin = new Padding(0, 0, 4, 0);
            Cursor = Cursors.Hand;
            BackColor = Theme.Bg;
            new ToolTip().SetToolTip(this, name);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (_on) Theme.FillRound(g, Theme.Accent, r, 5);
            else if (_hover) Theme.FillRound(g, Theme.Hover, r, 5);
            using var f = Theme.Glyphs(11f);
            TextRenderer.DrawText(g, Glyph, f, ClientRectangle, _on ? Color.Black : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // ================================================================ switch

    /// <summary>Small Windows 11 style switch with a label.</summary>
    internal sealed class Toggle : Control
    {
        bool _on;
        public event Action? CheckedChanged;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Checked { get => _on; set { _on = value; Invalidate(); } }

        public Toggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            BackColor = Theme.BgDeep;
            ForeColor = Theme.Text;
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); _on = !_on; Invalidate(); CheckedChanged?.Invoke(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = DeviceDpi / 96f;
            int w = (int)(40 * s), h = (int)(20 * s);
            var track = new Rectangle(0, (Height - h) / 2, w, h);
            if (_on) Theme.FillRound(g, Theme.Accent, track, h / 2);
            else using (var pen = new Pen(Theme.Dim, s)) using (var p = Theme.Round(Rectangle.Inflate(track, -1, -1), h / 2 - 1)) g.DrawPath(pen, p);
            int k = (int)(12 * s);
            int kx = _on ? track.Right - k - (int)(4 * s) : track.Left + (int)(4 * s);
            using (var b = new SolidBrush(_on ? Color.Black : Theme.Dim)) g.FillEllipse(b, kx, track.Top + (h - k) / 2, k, k);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(w + (int)(10 * s), 0, Width - w - (int)(10 * s), Height), ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
