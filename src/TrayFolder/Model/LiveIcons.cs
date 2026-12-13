using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

namespace TrayFolder
{
    /// <summary>One tray icon as it looked when last captured.</summary>
    internal sealed class LiveIcon
    {
        public Bitmap Image = null!;
        public string Print = "";       // exact pixel fingerprint (cache key)
        public string Sig = "";         // the look at 16×16, for tolerant comparison (LiveIcons.Same)
        public bool[]? Shape;           // the outline, filled (LiveIcons.ShapeOf)
        public DateTime At;
    }

    /// <summary>
    /// The tray icons as they look now (captured from the taskbar and the invisible ^ menu), by button
    /// name. Windows' registry snapshot is never updated, so this is what shows an app's real state
    /// (Kaspersky's colour, Steam's or Fluxer's unread dot).
    /// </summary>
    internal static class LiveIcons
    {
        static readonly object Gate = new();
        static readonly Dictionary<string, LiveIcon> ByName = new();
        public static event Action? Changed;

        public static void Update(Dictionary<string, Bitmap> captured)
        {
            bool changed = false;
            lock (Gate)
            {
                var now = DateTime.Now;
                foreach (var (name, img) in captured)
                {
                    var px = Pixels.From(img);
                    string print = px.Fingerprint();
                    if (ByName.TryGetValue(name, out var old) && old.Print == print) { old.At = now; img.Dispose(); continue; }
                    ByName[name] = new LiveIcon { Image = img, Print = print, Sig = SigOf(px), Shape = ShapeOf(px), At = now };
                    changed = true;
                }
                // Names change with tooltips ("AltSnap (Off)" → "(On)"): forget what was not seen for a while.
                foreach (var gone in ByName.Where(kv => (now - kv.Value.At).TotalMinutes > 15).Select(kv => kv.Key).ToList())
                    ByName.Remove(gone);
            }
            if (changed) Changed?.Invoke();
        }

        /// <summary>These icons were seen again unchanged (the cheap look found nothing new).</summary>
        public static void Touch(IEnumerable<string> names)
        {
            lock (Gate)
            {
                var now = DateTime.Now;
                foreach (var n in names) if (ByName.TryGetValue(n, out var li)) li.At = now;
            }
        }

        /// <summary>Items whose changed icon was already logged (one log line per new look).</summary>
        public static readonly HashSet<string> Reported = new();

        const int S = 16;

        /// <summary>The icon at 16×16, premultiplied RGB (soft edges fade toward black), base64.</summary>
        public static string SigOf(Pixels img)
        {
            var bytes = new byte[S * S * 3];
            int i = 0;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    var c = img[x * img.Width / S, y * img.Height / S];
                    bytes[i++] = (byte)(c.R * c.A / 255); bytes[i++] = (byte)(c.G * c.A / 255); bytes[i++] = (byte)(c.B * c.A / 255);
                }
            return Convert.ToBase64String(bytes);
        }

        public static bool IsSig(string s)
        {
            try { return Convert.FromBase64String(s).Length == S * S * 3; } catch { return false; }
        }

        /// <summary>How many of the 256 pixels clearly differ (a channel by more than 96).</summary>
        public static int Diff(string a, string b)
        {
            if (!IsSig(a) || !IsSig(b)) return S * S;
            var x = Convert.FromBase64String(a); var y = Convert.FromBase64String(b);
            int n = 0;
            for (int i = 0; i < x.Length; i += 3)
                if (Math.Abs(x[i] - y[i]) > 96 || Math.Abs(x[i + 1] - y[i + 1]) > 96 || Math.Abs(x[i + 2] - y[i + 2]) > 96) n++;
            return n;
        }

        /// <summary>
        /// Same look: fewer than 6 pixels clearly differ. A shifted soft edge changes a few pixels a
        /// little; an unread dot (≥ 3×3 px) or a recoloured icon changes many by a lot.
        /// </summary>
        public static bool Same(string a, string b) => Diff(a, b) < 6;

        /// <summary>The shape (see <see cref="ShapeOf"/>) of the button with this exact name, if captured.</summary>
        public static bool[]? ShapeByName(string name)
        {
            lock (Gate) return ByName.TryGetValue(name, out var li) ? li.Shape : null;
        }

        /// <summary>
        /// The icon's silhouette on a 16×16 grid with its holes filled: what stays when the colours and
        /// the fill change (an empty grey battery and a full yellow one have the same shape). Null for an
        /// empty picture.
        /// </summary>
        public static bool[]? ShapeOf(Bitmap img) => ShapeOf(Pixels.From(img));

        static bool[]? ShapeOf(Pixels img)
        {
            var on = new bool[S * S];
            int count = 0;
            for (int cy = 0; cy < S; cy++)
                for (int cx = 0; cx < S; cx++)
                {
                    int x0 = cx * img.Width / S, x1 = Math.Max(x0 + 1, (cx + 1) * img.Width / S);
                    int y0 = cy * img.Height / S, y1 = Math.Max(y0 + 1, (cy + 1) * img.Height / S);
                    bool any = false;
                    for (int y = y0; y < y1 && !any; y++)
                        for (int x = x0; x < x1 && !any; x++)
                            any = img[x, y].A > 96;
                    if (any) { on[cy * S + cx] = true; count++; }
                }
            if (count == 0 || count == S * S) return null;           // nothing, or a full square says nothing
            // fill the holes: whatever the outside cannot reach belongs to the shape
            var outside = new bool[S * S];
            var todo = new Stack<int>();
            for (int i = 0; i < S; i++) foreach (int c in new[] { i, (S - 1) * S + i, i * S, i * S + S - 1 }) if (!on[c] && !outside[c]) { outside[c] = true; todo.Push(c); }
            while (todo.Count > 0)
            {
                int c = todo.Pop(), x = c % S, y = c / S;
                foreach (var (nx, ny) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
                {
                    if (nx < 0 || ny < 0 || nx >= S || ny >= S) continue;
                    int n = ny * S + nx;
                    if (!on[n] && !outside[n]) { outside[n] = true; todo.Push(n); }
                }
            }
            for (int i = 0; i < on.Length; i++) on[i] = !outside[i];
            return on;
        }

        /// <summary>How much two shapes overlap: shared cells / all cells (1 = the same shape).</summary>
        public static double Overlap(bool[] a, bool[] b)
        {
            int both = 0, any = 0;
            for (int i = 0; i < a.Length; i++) { if (a[i] && b[i]) both++; if (a[i] || b[i]) any++; }
            return any == 0 ? 0 : both / (double)any;
        }

        static readonly Dictionary<string, LiveIcon> ById = new();

        /// <summary>Goes up with every <see cref="Forget"/>: an unchanged taskbar must then be pictured again all the same.</summary>
        public static int Forgotten => Volatile.Read(ref _forgotten);
        static int _forgotten;

        /// <summary>Forgets the picture taken of this icon; the next read takes a new one.</summary>
        public static void Forget(TrayItem t)
        {
            lock (Gate)
            {
                if (t.LiveName != null) ByName.Remove(t.LiveName);
                ById.Remove(t.Id);
            }
            Interlocked.Increment(ref _forgotten);
        }

        /// <summary>
        /// The live icon of a tray item: by its exact button name; when the tooltip just changed, the last
        /// one seen for this item. Never by a similar name: that could be another program's icon.
        /// </summary>
        public static LiveIcon? For(TrayItem? t)
        {
            if (t == null) return null;
            lock (Gate)
            {
                if (t.LiveName != null && ByName.TryGetValue(t.LiveName, out var exact)) return ById[t.Id] = exact;
                return ById.GetValueOrDefault(t.Id);
            }
        }
    }
}
