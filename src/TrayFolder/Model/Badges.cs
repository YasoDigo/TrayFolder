using System;
using System.Collections.Generic;

namespace TrayFolder
{
    /// <summary>
    /// The dots: is there something new at a program? <see cref="Show"/> only decides, <see cref="Learn"/>
    /// remembers how an icon normally looks and which news were already opened.
    /// </summary>
    internal static class Badges
    {
        enum Look { None, First, SeenAfterUse, Normal, Dismissed, News }

        /// <summary>Sets the item's badge. Changes nothing else.</summary>
        public static void Show(Settings settings, IReadOnlyList<AppNotes> notes, PanelItem p)
        {
            p.Badge = 0; p.BadgeWhy = null; p.IconChanged = false;

            // 1) Action Center: notifications newer than the last time the user opened the item here or had
            //    the program in front (read in the app itself → seen; WhatsApp leaves its toasts in the
            //    Action Center after that).
            var n = Notifications.For(notes, p.Aumid, p.Exe, p.Name);
            var seen = settings.Seen.TryGetValue(p.Id, out var s) ? s : DateTimeOffset.MinValue;
            var front = AppActivity.Front(p.Exe);
            if (front > seen) seen = front;
            p.BadgeLatest = n?.Latest ?? default;
            if (n != null && n.Latest > seen) { p.Badge = n.Count; p.BadgeWhy = $"{n.Count} bildirim"; }
            if (!HasOwnLook(p)) return;

            // 2) An unread count in the tray tooltip ("WhatsApp (3)"): shown until the count is gone or the
            //    user opened the item with this very tooltip.
            int unread = Unread(p);
            if (unread > 0 && !(settings.DismissedName.TryGetValue(p.Id, out var dn) && dn == p.LiveName))
            {
                p.Badge = Math.Max(p.Badge, unread);
                p.BadgeWhy ??= Lang.T($"{unread} unread (icon text)", $"{unread} okunmamış (simge yazısı)");
            }

            // 3) Apps that only mark news on their tray icon (Steam, Fluxer): it differs from its normal look.
            if (Judge(settings, p, front, out var live) == Look.News)
            {
                p.IconChanged = true; p.Badge = Math.Max(p.Badge, 1);
                p.BadgeWhy ??= Lang.T("its icon changed", "simgesi değişti");
                if (LiveIcons.Reported.Add(p.Id + live!.Print)) Log.Write($"icon of '{p.Name}' changed ({LiveIcons.Diff(live.Sig, settings.SeenIcon[p.Id])} px differ) → dot");
            }
        }

        /// <summary>Remembers normal looks and forgets what is over. True when something changed.</summary>
        public static bool Learn(Settings settings, PanelItem p)
        {
            if (!HasOwnLook(p)) return false;
            bool changed = Unread(p) == 0 && settings.DismissedName.Remove(p.Id);
            switch (Judge(settings, p, AppActivity.Front(p.Exe), out var live))
            {
                case Look.First:
                case Look.SeenAfterUse:
                    if (settings.SeenIcon.ContainsKey(p.Id)) Log.Write($"normal look of '{p.Name}' learned again (seen right after it was used)");
                    settings.SeenIcon[p.Id] = live!.Sig;
                    settings.DismissedIcon.Remove(p.Id);
                    return true;
                case Look.Normal:                       // back to normal: the user dealt with it in the app
                    return settings.DismissedIcon.Remove(p.Id) || changed;
                default:
                    return changed;
            }
        }

        /// <summary>The user opened the item: what it shows now is no news any more.</summary>
        public static void Opened(Settings settings, PanelItem p)
        {
            settings.Seen[p.Id] = DateTimeOffset.Now;
            if (p.IconChanged && LiveIcons.For(p.Tray) is LiveIcon li) settings.DismissedIcon[p.Id] = li.Sig;
            if (Unread(p) > 0) settings.DismissedName[p.Id] = p.LiveName!;
        }

        static bool HasOwnLook(PanelItem p) =>
            !p.Id.StartsWith("auto:") && !string.Equals(p.Entry?.ExeStem, "explorer", StringComparison.OrdinalIgnoreCase);

        static int Unread(PanelItem p) =>
            AppActivity.UnreadInName(p.LiveName, p.Entry?.ExeStem, p.Exe != null ? System.IO.Path.GetFileNameWithoutExtension(p.Exe) : null,
                                     p.App != null ? AppCatalog.NameOf(p.App) : null);

        static Look Judge(Settings settings, PanelItem p, DateTimeOffset front, out LiveIcon? live)
        {
            live = LiveIcons.For(p.Tray);
            if (live == null) return Look.None;
            if (!settings.SeenIcon.TryGetValue(p.Id, out var normal) || !LiveIcons.IsSig(normal)) return Look.First;
            // Looks are compared with a tolerance (LiveIcons.Same): edge pixels shift a little between
            // captures; a badge or a colour change does not.
            if (LiveIcons.Same(live.Sig, normal)) return Look.Normal;
            // Seen while the user was in the program or within a minute of leaving it: that is how the icon
            // looks with nothing unread. The first sight may have caught it with news on it (Fluxer's
            // envelope), which would turn the logic upside down; this puts it right.
            if (front != DateTimeOffset.MinValue && (live.At - front.LocalDateTime).TotalSeconds is >= -10 and <= 60) return Look.SeenAfterUse;
            return settings.DismissedIcon.TryGetValue(p.Id, out var dismissed) && LiveIcons.Same(live.Sig, dismissed) ? Look.Dismissed : Look.News;
        }
    }
}
