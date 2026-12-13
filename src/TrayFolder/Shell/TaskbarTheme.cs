using System;
using Microsoft.Win32;

namespace TrayFolder
{
    /// <summary>Is the taskbar light or dark (Settings > Personalization > Colors), and when does it change.</summary>
    internal static class TaskbarTheme
    {
        /// <summary>Replaced by the self-test.</summary>
        public static Func<bool> Light = () =>
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is int v && v == 1;

        /// <summary>Raised once per change, on any thread.</summary>
        public static event Action? Changed;

        static bool _was;

        public static void Watch()
        {
            _was = Light();
            // Windows tells every program at once that "some setting" changed; which one is for us to find out.
            SystemEvents.UserPreferenceChanged += (_, _) =>
            {
                bool now = Light();
                if (now == _was) return;
                _was = now;
                Log.Write($"the taskbar turned {(now ? "light" : "dark")}");
                Changed?.Invoke();
            };
        }
    }
}
