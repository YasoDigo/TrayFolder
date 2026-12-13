using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrayFolder
{
    /// <summary>One thing inside a folder: a tray icon, an app, or both (app with its tray icon).</summary>
    internal sealed class ItemDef
    {
        public string Id { get; set; } = NewId();
        /// <summary>Tray icon id ("reg:&lt;NotifyIconSettings key&gt;" or "name:&lt;first word&gt;").</summary>
        public string? Tray { get; set; }
        /// <summary>What to start: "shell:AppsFolder\&lt;id&gt;" or a file path (.exe/.lnk/anything).</summary>
        public string? App { get; set; }
        /// <summary>The program's exe, when known: links the app to its tray icon and notifications.</summary>
        public string? Exe { get; set; }
        /// <summary>
        /// The program whose tray icon this is (a launcher's icon may belong to another exe), remembered the
        /// first time the two were linked. From then on no other program's icon is taken for it.
        /// </summary>
        public string? TrayExe { get; set; }
        /// <summary>The user picked that tray icon by hand: no other one is ever taken, even a better match.</summary>
        public bool TrayChosen { get; set; }
        /// <summary>Programs (<see cref="Catalog.OwnerKey"/>) the user said are not this item's: never linked again.</summary>
        public List<string>? NotTray { get; set; }
        /// <summary>Which picture is shown: null = the live tray icon or else the program's own,
        /// "app" = always the program's own, "file" = the user's (<see cref="PictureFile"/>).</summary>
        public string? Picture { get; set; }
        /// <summary>Where the user's picture came from; read again from there only for programs and .ico files (sharp at every size).</summary>
        public string? PictureFile { get; set; }
        /// <summary>A copy of it (PNG, base64), so it stays when the file is gone.</summary>
        public string? PictureData { get; set; }
        /// <summary>The app's own name, remembered when it was added (reading the app list is slow).</summary>
        public string? Title { get; set; }
        /// <summary>Custom name.</summary>
        public string? Label { get; set; }

        public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 10);
    }

    internal sealed class FolderDef
    {
        public string Id { get; set; } = ItemDef.NewId();
        public string Name { get; set; } = Lang.T("Folder", "Klasör");
        /// <summary>Segoe Fluent Icons glyph drawn as the folder's tray icon.</summary>
        public string Glyph { get; set; } = "";
        /// <summary>Also show every hidden (^) tray icon that is in no other folder.</summary>
        public bool AutoHidden { get; set; }
        public List<ItemDef> Items { get; set; } = new();
        /// <summary>Tray ids taken out of the automatic list.</summary>
        public HashSet<string> Excluded { get; set; } = new();
    }

    /// <summary>All folders. Stored next to the exe (build\settings.json).</summary>
    internal sealed class Settings
    {
        public int Version { get; set; } = 2;
        public List<FolderDef> Folders { get; set; } = new();
        /// <summary>Per item: when the user last opened it (notifications older than this are "seen").</summary>
        public Dictionary<string, DateTimeOffset> Seen { get; set; } = new();
        /// <summary>Per item: how its live tray icon looks normally (fingerprint, the first look seen).</summary>
        public Dictionary<string, string> SeenIcon { get; set; } = new();
        /// <summary>Per item: a changed look the user has already opened the item for.</summary>
        public Dictionary<string, string> DismissedIcon { get; set; } = new();
        /// <summary>Per item: a tooltip with an unread count the user has already opened the item for.</summary>
        public Dictionary<string, string> DismissedName { get; set; } = new();
        /// <summary>2 = icon looks learned from settled captures (older ones could be mid-animation).</summary>
        public int IconLookVersion { get; set; }
        /// <summary>How a running program is marked in the panel: line, accent, dot, dim, plate.</summary>
        public string OpenMark { get; set; } = "dim";
        /// <summary>"en" or "tr"; null = Windows' own language.</summary>
        public string? Language { get; set; }

        static string FilePath => Path.Combine(AppContext.BaseDirectory, "settings.json");

        static string BackupPath => FilePath + ".bak";      // the version before the last save

        public static Settings Load() => LoadFrom(FilePath, BackupPath);

        /// <summary>
        /// A file that cannot be read is put aside (never overwritten) and the version before it is used.
        /// </summary>
        internal static Settings LoadFrom(string file, string backup)
        {
            Settings? s = null;
            foreach (var path in new[] { file, backup })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    s = Parse(ReadWithRetry(path));
                    if (path == backup) Log.Write("settings: using the version before the last save");
                    break;
                }
                catch (Exception ex)
                {
                    Log.Write($"settings: {Path.GetFileName(path)} cannot be read: {ex.Message}");
                    try { File.Copy(path, $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}", true); } catch { }
                }
            }
            s ??= new Settings();
            if (s.Folders.Count == 0)
                s.Folders.Add(new FolderDef { Name = Lang.T("Hidden icons", "Gizli simgeler"), AutoHidden = true });
            return s;
        }

        static string ReadWithRetry(string path)
        {
            for (int i = 0; ; i++)
                try { return File.ReadAllText(path); }
                catch (IOException) when (i < 10) { System.Threading.Thread.Sleep(100); }    // a backup program or scanner has it open
        }

        /// <summary>Reads v2, or converts the v1 file (one folder: Order/Excluded/Labels/AddNew).</summary>
        internal static Settings Parse(string json)
        {
            var node = JsonNode.Parse(json)?.AsObject();
            if (node != null && node["Version"] is null && node["Order"] is JsonArray order)
            {
                var f = new FolderDef { Name = Lang.T("Hidden icons", "Gizli simgeler"), AutoHidden = node["AddNew"]?.GetValue<bool>() ?? true };
                var excluded = (node["Excluded"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToHashSet() ?? new();
                var labels = node["Labels"] as JsonObject;
                foreach (var id in order.Select(x => x!.GetValue<string>()))
                    if (!excluded.Contains(id))
                        f.Items.Add(new ItemDef { Tray = id, Label = labels?[id]?.GetValue<string>() });
                f.Excluded = excluded;
                Log.Write("settings: converted v1 file into one folder");
                return new Settings { Folders = { f } };
            }
            return JsonSerializer.Deserialize<Settings>(json) ?? throw new JsonException("the file is empty");
        }

        /// <summary>Tests: never write this one to disk.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool NoSave { get; set; }

        public void Save() { if (!NoSave) SaveTo(FilePath, BackupPath); }

        /// <summary>
        /// Written to a file beside it first and then swapped in, so a power cut or a kill in the middle
        /// leaves the old file, never half a new one.
        /// </summary>
        internal void SaveTo(string file, string backup)
        {
            try
            {
                string tmp = file + ".tmp";
                using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(f, this, Indented);
                    f.Flush(flushToDisk: true);
                }
                if (File.Exists(file)) File.Replace(tmp, file, backup, ignoreMetadataErrors: true);
                else File.Move(tmp, file);
            }
            catch (Exception ex) { Log.Write("settings save failed: " + ex.Message); }
        }
        static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

        /// <summary>
        /// Forgets what was remembered about items that no longer exist. Icons of an automatic folder have
        /// no item of their own; theirs is dropped after a month without a click.
        /// </summary>
        public bool Prune()
        {
            var ids = Folders.SelectMany(f => f.Items).Select(i => i.Id).ToHashSet();
            var month = DateTimeOffset.Now.AddDays(-30);
            int gone = 0;
            foreach (var k in Seen.Where(kv => !ids.Contains(kv.Key) && !(kv.Key.StartsWith("auto:") && kv.Value > month)).Select(kv => kv.Key).ToList())
            { Seen.Remove(k); gone++; }
            foreach (var map in new[] { SeenIcon, DismissedIcon, DismissedName })
                foreach (var k in map.Keys.Where(k => !ids.Contains(k) && !(k.StartsWith("auto:") && Seen.ContainsKey(k))).ToList())
                { map.Remove(k); gone++; }
            if (gone > 0) Log.Write($"settings: forgot {gone} leftovers of removed items");
            return gone > 0;
        }

        /// <summary>Tray ids placed explicitly in any folder (these never show up as "automatic").</summary>
        public HashSet<string> PlacedTrayIds() =>
            Folders.SelectMany(f => f.Items).Where(i => i.Tray != null).Select(i => i.Tray!).ToHashSet();
    }
}
