using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TrayFolder
{
    /// <summary>Our windows drawn into pictures without showing them (for checking the look).</summary>
    internal static class Previews
    {
        /// <summary>TrayFolder.exe --marks OUT.png: one folder drawn with every running-mark style, side by side.</summary>
        public static void RenderMarks(string outFile, string? folder, string[]? extra = null)
        {
            var settings = Settings.Load();
            settings.NoSave = true;                    // a picture only: never touch the user's settings
            AppCatalog.LoadAsync().Wait();
            var trays = Catalog.TrayItems(null);
            var f = settings.Folders.FirstOrDefault(x => x.Name == folder) ?? settings.Folders.First(x => x.Items.Count > 0);
            // Extra programs to see how they look: "path" as it is, "!path" drawn as closed.
            var closed = new HashSet<string>();
            foreach (var e in extra ?? Array.Empty<string>())
            {
                var d = new ItemDef { App = e.TrimStart('!'), Exe = e.TrimStart('!'), Title = System.IO.Path.GetFileNameWithoutExtension(e) };
                if (e.StartsWith("!")) closed.Add(d.Id);
                f.Items.Add(d);
            }
            var shots = new List<Bitmap>();
            foreach (var (key, _) in Theme.OpenMarks.Prepend(("warm-up", "")))
            {
                Theme.OpenMark = key;
                using var panel = new FolderPanel();
                var items = FolderView.Resolve(settings, Array.Empty<AppNotes>(), f, trays);
                foreach (var p in items) if (closed.Contains(p.Id)) p.Open = false;
                panel.SetItems(f.Id, f.Name, items);
                panel.CreateControl();
                panel.Size = panel.Wanted();
                var bmp = new Bitmap(panel.Width, panel.Height);
                for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(100); }   // icons load in the background
                panel.DrawToBitmap(bmp, new Rectangle(Point.Empty, panel.Size));
                if (key == "warm-up") bmp.Dispose(); else shots.Add(bmp);
            }
            int gap = 40, w = shots.Max(b => b.Width), h = shots[0].Height;
            using var sheet = new Bitmap(w * shots.Count + gap * (shots.Count + 1), h + 2 * gap);
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.FromArgb(20, 20, 20));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using var font = Theme.Ui(10f);
                using var br = new SolidBrush(Theme.Text);
                for (int i = 0; i < shots.Count; i++)
                {
                    int x = gap + i * (w + gap);
                    g.DrawString($"{i + 1}. {Theme.OpenMarks[i].Text}", font, br, x, 10);
                    g.DrawImageUnscaled(shots[i], x, gap);
                    shots[i].Dispose();
                }
            }
            sheet.Save(outFile);
        }

        /// <summary>
        /// The window as a picture. Icons are loaded on their own thread once they are first drawn: drawn
        /// once to ask for them, and again when they had time to arrive.
        /// </summary>
        static Bitmap Drawn(Control c)
        {
            var b = new Bitmap(c.Width, c.Height);
            var all = new Rectangle(Point.Empty, c.Size);
            c.DrawToBitmap(b, all);
            for (int i = 0; i < 30; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
            c.DrawToBitmap(b, all);
            return b;
        }

        /// <summary>TrayFolder.exe --preview DIR: every folder and the editor as pictures.</summary>
        public static void RenderPreview(string dir, bool onlyFolders)
        {
            System.IO.Directory.CreateDirectory(dir);
            var settings = Settings.Load();
            settings.NoSave = true;                    // a picture only: never touch the user's settings
            if (Theme.OpenMarks.Any(m => m.Key == settings.OpenMark)) Theme.OpenMark = settings.OpenMark;
            var trays = Catalog.TrayItems(null);
            Func<FolderDef, List<TrayItem>, List<PanelItem>> resolve = (f, t) => FolderView.Resolve(settings, Array.Empty<AppNotes>(), f, t);

            // For pictures that are shown to others: nothing of this PC but what the folders hold.
            if (onlyFolders)
            {
                var used = settings.Folders.SelectMany(f => resolve(f, trays)).Where(p => p.Tray != null).Select(p => p.Tray!.Id).ToHashSet();
                trays = trays.Where(t => used.Contains(t.Id)).ToList();
            }

            int n = 0;
            foreach (var f in settings.Folders)
            {
                using var panel = new FolderPanel();
                panel.SetItems(f.Id, f.Name, resolve(f, trays));
                panel.CreateControl();
                panel.Size = panel.Wanted();
                using var bmp = Drawn(panel);
                bmp.Save(System.IO.Path.Combine(dir, $"panel{n++}.png"));
            }
            using (var ed = new EditorForm(settings, () => trays, resolve, () => { }))
            {
                ed.StartPosition = FormStartPosition.Manual;
                ed.Location = new Point(-6000, -6000);
                ed.ShowInTaskbar = false;
                ed.Show();
                Application.DoEvents();
                using var bmp = Drawn(ed);
                bmp.Save(System.IO.Path.Combine(dir, "editor.png"));
                ed.ShowIcons();
                using var page = Drawn(ed);
                page.Save(System.IO.Path.Combine(dir, "icons.png"));
            }
        }
    }
}
