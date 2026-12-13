using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace TrayFolder
{
    /// <summary>Notifications of one app that are in the Action Center right now.</summary>
    internal sealed class AppNotes
    {
        public string Aumid = "";
        public string DisplayName = "";
        public int Count;
        public DateTimeOffset Latest;
    }

    /// <summary>
    /// Watches the Action Center through UserNotificationListener (the user's own permission in
    /// Settings → Privacy → Notifications). Only the app id, name and time are read, never the text.
    /// </summary>
    internal sealed class Notifications : IDisposable
    {
        readonly Timer _timer;
        volatile List<AppNotes> _current = new();
        int _running;
        long _askedAt;
        string _lastSig = "";
        public event Action? Changed;
        public bool Available { get; private set; }

        public Notifications()
        {
            try
            {
                var status = UserNotificationListener.Current.GetAccessStatus();
                Available = status == UserNotificationListenerAccessStatus.Allowed;
                Log.Write("notification access: " + status);
            }
            catch (Exception ex) { Log.Write("notification listener unavailable: " + ex.Message); }
            _timer = new Timer(_ => Poll(), null, Available ? 500 : Timeout.Infinite, 3000);
        }

        public IReadOnlyList<AppNotes> Current => _current;

        async void Poll()
        {
            // Asking every 3 s is for the dot to show soon; with nobody at the screen every 15 s will do.
            if (Native.IdleMilliseconds() > 120_000 && Environment.TickCount64 - _askedAt < 14_000) return;
            if (Interlocked.Exchange(ref _running, 1) == 1) return;
            _askedAt = Environment.TickCount64;
            try
            {
                var list = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
                ulong t0 = Cycles();
                var groups = list
                    .GroupBy(n => n.AppInfo?.AppUserModelId ?? "")
                    .Select(g => new AppNotes
                    {
                        Aumid = g.Key,
                        DisplayName = SafeName(g.First()),
                        Count = g.Count(),
                        Latest = g.Max(n => n.CreationTime),
                    }).ToList();
                string sig = string.Join(";", groups.Select(g => $"{g.Aumid}:{g.Count}:{g.Latest.Ticks}"));
                _current = groups;
                Cost.Add("notifications", Cycles() - t0);
                if (sig != _lastSig) { _lastSig = sig; Changed?.Invoke(); }
            }
            catch (Exception ex) { Log.Write("notification poll failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref _running, 0); }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr t, out ulong c);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        static ulong Cycles() => QueryThreadCycleTime(GetCurrentThread(), out var c) ? c : 0;

        static string SafeName(UserNotification n)
        {
            try { return n.AppInfo?.DisplayInfo?.DisplayName ?? ""; } catch { return ""; }
        }

        /// <summary>
        /// The notifications that belong to an item: same AppUserModelID, the AUMID is the exe path,
        /// or the notifying app's name matches the item's name / exe name.
        /// </summary>
        public static AppNotes? For(IReadOnlyList<AppNotes> all, string? aumid, string? exe, string name)
        {
            string stem = exe != null ? System.IO.Path.GetFileNameWithoutExtension(exe) : "";
            int dot = stem.IndexOf('.');
            if (dot >= 4) stem = stem.Substring(0, dot);                 // "WhatsApp.Root" → "WhatsApp"
            foreach (var n in all)
            {
                if (aumid != null && string.Equals(n.Aumid, aumid, StringComparison.OrdinalIgnoreCase)) return n;
                if (exe != null && string.Equals(TrayRegistry.ResolvePath(n.Aumid), exe, StringComparison.OrdinalIgnoreCase)) return n;
                if (exe != null && SamePackage(n.Aumid, exe)) return n;
            }
            foreach (var n in all)
            {
                if (n.DisplayName.Length == 0) continue;
                if (string.Equals(n.DisplayName, name, StringComparison.CurrentCultureIgnoreCase)) return n;
                if (stem.Length >= 4 && n.DisplayName.Replace(" ", "").Equals(stem, StringComparison.OrdinalIgnoreCase)) return n;
                // The item shows a live tooltip ("Element | depo"), the notification the app's name ("Element").
                if (n.DisplayName.Length >= 4 && name.Length > n.DisplayName.Length
                    && name.StartsWith(n.DisplayName, StringComparison.CurrentCultureIgnoreCase) && !char.IsLetterOrDigit(name[n.DisplayName.Length])) return n;
            }
            return null;
        }

        /// <summary>"5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App" and "…\WindowsApps\5319275A.WhatsAppDesktop_2.26…__cv1g1gvanyjgm\…".</summary>
        internal static bool SamePackage(string aumid, string exe)
        {
            int bang = aumid.IndexOf('!');
            if (bang < 0) return false;
            string family = aumid.Substring(0, bang);
            int us = family.LastIndexOf('_');
            if (us <= 0) return false;
            string pkg = family.Substring(0, us), pub = family.Substring(us + 1);
            return exe.Contains(@"\WindowsApps\" + pkg + "_", StringComparison.OrdinalIgnoreCase)
                && exe.Contains("__" + pub, StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose() => _timer.Dispose();
    }
}
