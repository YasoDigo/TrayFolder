using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TrayFolder
{
    /// <summary>
    /// What a folder shows now. <see cref="Resolve"/> only works it out and changes nothing; what is
    /// learned about the saved items from the icons that exist is written by <see cref="Learn"/>, which
    /// runs when the icons were read, not while something is drawn.
    /// </summary>
    internal static class FolderView
    {
        /// <summary>The folder's items (resolved against running programs) plus, for an automatic folder,
        /// the hidden tray icons that no folder holds.</summary>
        /// <param name="withOpen">Also work out which programs are open (needed only for drawing the panel).</param>
        public static List<PanelItem> Resolve(Settings settings, IReadOnlyList<AppNotes> notes, FolderDef f, List<TrayItem> trays, bool withOpen = true)
        {
            var list = new List<PanelItem>();
            foreach (var d in f.Items)
            {
                var p = new PanelItem { Id = d.Id, Def = d, App = d.App, Exe = d.Exe, Tray = Catalog.Find(trays, d) };
                p.Exe ??= p.Tray?.Exe;
                if (p.Tray == null && d.App == null) continue;           // a tray icon whose program is not running
                p.Name = d.Label ?? (d.App != null ? AppCatalog.NameOf(d.App, d.Title) : p.Tray!.Name);
                list.Add(p);
            }
            if (f.AutoHidden)
            {
                // Not already in some folder: by id, and by program (a new version gets a new id).
                var placed = settings.PlacedTrayIds();
                var placedApps = settings.Folders.SelectMany(x => x.Items).Select(i => Catalog.AppKey(i.Exe)).Where(k => k.Length > 0).ToHashSet();
                var linked = list.Where(p => p.Tray != null).Select(p => p.Tray!.Id).ToHashSet();
                foreach (var t in trays.Where(t => !t.Promoted && !t.Unseen && !placed.Contains(t.Id) && !linked.Contains(t.Id) && !f.Excluded.Contains(t.Id)
                                                   && !placedApps.Contains(Catalog.AppKey(t.Exe))))
                    list.Add(new PanelItem { Id = "auto:" + t.Id, Tray = t, Exe = t.Exe, Name = t.Name });
            }
            foreach (var p in list) Badges.Show(settings, notes, p);
            if (withOpen) foreach (var p in list) p.Open = Running.IsOpen(p);
            return list;
        }

        /// <summary>
        /// Saved items follow their programs: the icon's current id and exe, how to start the program once
        /// it is closed, its name. True when something changed (the settings then need saving).
        /// </summary>
        public static bool Learn(Settings settings, List<TrayItem> trays)
        {
            bool changed = false;
            foreach (var f in settings.Folders)
                foreach (var d in f.Items)
                {
                    if (Catalog.Find(trays, d) is not TrayItem t)
                    {
                        // Linked to another program's icon by an older version: let it go.
                        if (trays.FirstOrDefault(x => x.Id == d.Tray) is TrayItem wrong && !Catalog.Fits(d, wrong))
                        {
                            Log.Write($"'{d.Title}' was linked to the icon of {wrong.Exe}: link removed");
                            d.Tray = null;
                            changed = true;
                        }
                        continue;
                    }
                    if (Catalog.Relink(d, t)) changed = true;
                    if (d.App == null && !Opener.OnlyByCommandLine(d.Exe) && AppCatalog.LaunchTargetFor(d.Exe) is string start)
                    {
                        // Added from its tray icon: learn how to start it, or it vanishes once the program is closed.
                        d.App = start;
                        d.Title = t.Name;
                        changed = true;
                        Log.Write($"item '{d.Title}' can now be started when closed: {start}");
                    }
                    // Older versions remembered the exe's file name as the title ("WhatsApp.Root"): use the tray name.
                    if (d.Title != null && d.Exe != null && d.Title == Path.GetFileNameWithoutExtension(d.Exe) && t.Name != d.Title) { d.Title = t.Name; changed = true; }
                }
            return changed;
        }
    }
}
