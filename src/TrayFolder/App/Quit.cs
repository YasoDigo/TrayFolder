using System;
using System.Diagnostics;
using System.Threading;

namespace TrayFolder
{
    /// <summary>
    /// "TrayFolder.exe --quit": asks the running app to end as if "Çıkış" was chosen, and waits for it. The
    /// installer uses it before it replaces or removes the exe.
    /// </summary>
    internal static class Quit
    {
        const string Name = "TrayFolder-quit";
        static EventWaitHandle? _asked;

        /// <summary>Called by the app; <paramref name="quit"/> runs on a pool thread.</summary>
        public static void Listen(Action quit)
        {
            _asked = new EventWaitHandle(false, EventResetMode.AutoReset, Name);
            ThreadPool.RegisterWaitForSingleObject(_asked, (_, _) => quit(), null, Timeout.Infinite, executeOnlyOnce: true);
        }

        /// <summary>True when no app is left running (or none was). The guard ends right after the app and is waited for too.</summary>
        public static bool Ask()
        {
            if (EventWaitHandle.TryOpenExisting(Name, out var e)) using (e) e.Set();
            var until = Stopwatch.StartNew();
            while (true)
            {
                int others = 0;
                foreach (var p in Process.GetProcessesByName("TrayFolder"))
                    using (p) if (p.Id != Environment.ProcessId && p.SessionId == Process.GetCurrentProcess().SessionId) others++;
                if (others == 0) return true;
                if (until.ElapsedMilliseconds > 8000) return false;
                Thread.Sleep(50);
            }
        }
    }
}
