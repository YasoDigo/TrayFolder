using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>A menu row with a Segoe Fluent glyph on the left.</summary>
    internal sealed class GlyphItem : ToolStripMenuItem
    {
        public string? Glyph;
        public GlyphItem(string text, string? glyph = null, EventHandler? click = null) : base(text, null, click) { Glyph = glyph; }
    }

    /// <summary>A disabled row that names the app at the top of the menu.</summary>
    internal sealed class MenuHeader : ToolStripMenuItem
    {
        public MenuHeader(string text) : base(text) { Enabled = false; }
    }

    /// <summary>
    /// The app's menus, drawn like Windows 11's own: dark, roomy rows, rounded hover, a glyph column,
    /// ticks on the right, rounded window corners.
    /// </summary>
    internal sealed class DarkMenu : ToolStripRenderer
    {
        static readonly object Styled = new();

        public static void Apply(ToolStripDropDownMenu m)
        {
            if (m.Tag == Styled) return;
            m.Tag = Styled;
            m.Renderer = new DarkMenu();
            m.BackColor = Theme.Bg;
            m.ForeColor = Theme.Text;
            m.Font = Theme.Ui(9.5f);
            m.ShowImageMargin = false;
            m.ShowCheckMargin = false;
            m.Padding = new Padding(4, 6, 4, 6);
            m.DropShadowEnabled = false;                  // DWM draws the shadow of a rounded window
            m.ItemAdded += (_, e) => { if (e.Item != null) Size(m, e.Item); };
            m.Opening += (_, _) => Relayout(m);
            Relayout(m);
            m.HandleCreated += (_, _) => Style(m);           // also when WinForms re-creates the window
            if (m.IsHandleCreated) Style(m);
        }

        /// <summary>
        /// Rounded dark window, and a tool window: a menu opened from the tray has no owner, and Windows
        /// would give such a window its own taskbar button while it is open.
        /// </summary>
        static void Style(ToolStripDropDownMenu m)
        {
            const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
            int ex = Native.GetWindowLong(m.Handle, GWL_EXSTYLE);
            Native.SetWindowLong(m.Handle, GWL_EXSTYLE, (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
            Theme.StyleWindow(m.Handle);
        }

        static float Scale(ToolStrip s) => s.DeviceDpi / 96f;

        /// <summary>Row heights and paddings for the current scale; the menu is at least 230 px wide.</summary>
        internal static void Relayout(ToolStripDropDownMenu m)
        {
            foreach (ToolStripItem i in m.Items) Size(m, i);
            int w = 0;                                       // all rows as wide as the widest, so marks at the
            foreach (ToolStripItem i in m.Items) w = Math.Max(w, i.Width);   // right end are never clipped
            foreach (ToolStripItem i in m.Items) i.Width = w;
            m.MinimumSize = new System.Drawing.Size((int)(230 * Scale(m)), 0);
            m.PerformLayout();
        }

        static void Size(ToolStripDropDownMenu m, ToolStripItem i)
        {
            float k = Scale(m);
            if (i is ToolStripSeparator) { i.AutoSize = false; i.Height = (int)(9 * k); return; }
            i.AutoSize = false;
            i.Height = (int)((i is MenuHeader ? 24 : 32) * k);
            i.Padding = new Padding((int)(36 * k), 0, (int)(28 * k), 0);   // glyph column, tick/arrow column
            using var g = m.CreateGraphics();
            using var bold = i is MenuHeader ? Theme.Ui(8f) : null;
            int text = TextRenderer.MeasureText(g, i.Text, bold ?? m.Font).Width;
            i.Width = Math.Max((int)(220 * k), text + i.Padding.Horizontal + (int)(8 * k));
            if (i is ToolStripMenuItem mi && mi.DropDown is ToolStripDropDownMenu sub) Apply(sub);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.Bg);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }   // DWM draws a thin rounded border
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            float k = Scale(e.ToolStrip!);
            var item = e.Item;
            var row = new Rectangle(Point.Empty, item.Size);
            if (item is not MenuHeader && item.Enabled && (item.Selected || item.Pressed))
            {
                var r = row;
                r.Inflate(-(int)(2 * k), -(int)(1 * k));
                var old = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Theme.FillRound(e.Graphics, item.Pressed ? Theme.Pressed : Theme.Hover, r, (int)(4 * k));
                e.Graphics.SmoothingMode = old;
            }
            // a submenu arrow, or a tick for a chosen option, at the right end of the row
            // The menu sizes its rows itself: measure from the menu's own right edge, in row coordinates.
            int right = e.ToolStrip!.ClientSize.Width - e.ToolStrip.Padding.Right - item.Bounds.Left;
            var end = new Rectangle(right - (int)(26 * k), 0, (int)(20 * k), row.Height);
            if (right > row.Width) row.Width = right;
            if (item is ToolStripMenuItem sub && sub.HasDropDownItems) DrawMark(e.Graphics, end, k, Theme.Dim, arrow: true);
            else if (item is ToolStripMenuItem mi && mi.Checked) DrawMark(e.Graphics, end, k, Theme.Accent, arrow: false);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var g = e.Graphics;
            float k = Scale(e.ToolStrip!);
            var item = e.Item;
            var row = new Rectangle(Point.Empty, item.Size);
            bool header = item is MenuHeader;
            var color = header ? Theme.Dim : item.Enabled ? Theme.Text : Theme.Dim;

            // glyph column (the header shows the app icon)
            var glyphBox = new Rectangle((int)(8 * k), 0, (int)(24 * k), row.Height);
            if (header)
            {
                int px = (int)(16 * k);
                using var ico = Theme.AppIcon(lightBackground: false, px).ToBitmap();      // our menus are always dark
                g.DrawImage(ico, new Rectangle(glyphBox.Left + (glyphBox.Width - px) / 2, (row.Height - px) / 2, px, px));
            }
            else if (item is GlyphItem gi && gi.Glyph != null)
                DrawGlyph(g, gi.Glyph, glyphBox, color, 11f * k);

            using var f = header ? Theme.Ui(8f) : null;
            var tr = new Rectangle(item.Padding.Left, 0, row.Width - item.Padding.Horizontal, row.Height);
            TextRenderer.DrawText(g, item.Text, f ?? item.Font, tr, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }     // drawn with the text

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { }          // drawn with the text

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            float k = Scale(e.ToolStrip!);
            int y = e.Item.Height / 2;
            using var p = new Pen(Theme.Line, Math.Max(1, k));
            e.Graphics.DrawLine(p, (int)(10 * k), y, e.Item.Width - (int)(10 * k), y);
        }

        /// <summary>A tick or a submenu chevron drawn as lines (crisp at any scale, never clipped like font glyphs).</summary>
        static void DrawMark(Graphics g, Rectangle box, float k, Color color, bool arrow)
        {
            float cx = box.Left + box.Width / 2f, cy = box.Top + box.Height / 2f, u = 4f * k;
            var pts = arrow
                ? new[] { new PointF(cx - u * 0.5f, cy - u), new PointF(cx + u * 0.5f, cy), new PointF(cx - u * 0.5f, cy + u) }
                : new[] { new PointF(cx - u * 1.1f, cy), new PointF(cx - u * 0.3f, cy + u * 0.8f), new PointF(cx + u * 1.2f, cy - u * 0.8f) };
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var p = new Pen(color, 1.4f * k) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(p, pts);
            g.SmoothingMode = old;
        }

        static void DrawGlyph(Graphics g, string glyph, Rectangle box, Color color, float px)
        {
            using var f = new Font("Segoe Fluent Icons", px, FontStyle.Regular, GraphicsUnit.Pixel);
            var old = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            TextRenderer.DrawText(g, glyph, f, box, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            g.TextRenderingHint = old;
        }
    }
}
