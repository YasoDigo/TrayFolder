using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayFolder
{
    /// <summary>The app's own right-click menu: short, one line per thing.</summary>
    internal static class AppMenu
    {
        public static ContextMenuStrip Build(bool autostart, string mark, Action edit, Action refresh, Action toggleAutostart,
            Action<string> setMark, string? language, Action<string?> setLanguage, Action log, Action exit)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add(new MenuHeader("Tray Folder"));
            menu.Items.Add(new GlyphItem(Lang.T("Edit folders…", "Klasörleri düzenle…"), "", (_, _) => edit()));
            menu.Items.Add(new GlyphItem(Lang.T("Refresh the list", "Listeyi yenile"), "", (_, _) => refresh()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new GlyphItem(Lang.T("Start with Windows", "Windows ile başlat"), "", (_, _) => toggleAutostart()) { Checked = autostart, Name = "autostart" });
            var marks = new GlyphItem(Lang.T("Running app marker", "Açık uygulama işareti"), "");
            foreach (var (key, text) in Theme.OpenMarks)
            {
                var mi = new ToolStripMenuItem(text) { Checked = mark == key, Tag = key };
                mi.Click += (_, _) =>
                {
                    setMark(key);
                    foreach (ToolStripMenuItem o in marks.DropDownItems) o.Checked = (string)o.Tag! == key;
                };
                marks.DropDownItems.Add(mi);
            }
            menu.Items.Add(marks);
            var languages = new GlyphItem(Lang.T("Language", "Dil"), "\uE774");
            foreach (var (key, text) in Lang.Choices)
                languages.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => setLanguage(key)) { Checked = language == key });
            menu.Items.Add(languages);
            menu.Items.Add(new GlyphItem(Lang.T("Open the log", "Günlüğü aç"), "", (_, _) => log()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new GlyphItem(Lang.T("Exit", "Çıkış"), "", (_, _) => exit()));
            DarkMenu.Apply(menu);
            return menu;
        }

        /// <summary>
        /// Opened above the taskbar like Windows' tray menus. NotifyIcon's built-in menu opens at the
        /// cursor, i.e. over the taskbar; after the Start menu was used the taskbar stays above other
        /// top-most windows and hid it. Taking the foreground makes it close on an outside click.
        /// </summary>
        public static void ShowAtMouse(ContextMenuStrip menu)
        {
            var at = Cursor.Position;
            var wa = Screen.FromPoint(at).WorkingArea;
            if (menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.Name == "autostart") is ToolStripMenuItem a) a.Checked = Autostart.On;
            DarkMenu.Relayout(menu);
            var size = menu.GetPreferredSize(Size.Empty);
            int x = Math.Max(wa.Left, Math.Min(at.X - size.Width / 2, wa.Right - size.Width));
            int y = Math.Max(wa.Top, Math.Min(at.Y, wa.Bottom) - size.Height - 4);
            menu.Show(new Point(x, y));
            if (menu.IsHandleCreated) Native.SetForegroundWindow(menu.Handle);
        }
    }

    /// <summary>"Start with Windows": one value in the user's Run key.</summary>
    internal static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool On
        {
            get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("TrayFolder") is string; }
        }

        public static void Toggle()
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (On) k.DeleteValue("TrayFolder", false);
            else k.SetValue("TrayFolder", $"\"{Application.ExecutablePath}\"");
        }
    }
}
