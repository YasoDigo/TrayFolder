using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TrayFolder
{
    /// <summary>
    /// A second, sleeping copy of this exe ("--guard PID"). It waits for the app to end, however it ends
    /// (crash, Task Manager, an updater killing it), then makes sure the ^ menu is visible again and the
    /// mouse is free, and ends too. It uses no CPU while waiting.
    /// </summary>
    internal static class Guard
    {
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);

        /// <summary>Started once by the app.</summary>
        public static void Start()
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--guard {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception ex) { Log.Write("guard not started: " + ex.Message); }
        }

        /// <summary>The guard process itself.</summary>
        public static void Run(uint pid)
        {
            IntPtr app = Native.OpenProcess(0x00100000 /* SYNCHRONIZE */, false, pid);
            if (app != IntPtr.Zero)
            {
                EmptyWorkingSet(new IntPtr(-1));        // it only sleeps: give the memory back
                WaitForSingleObject(app, 0xFFFFFFFF);
                Native.CloseHandle(app);
            }
            Native.ClipCursor(IntPtr.Zero);
            if (FlyoutCloak.Reveal(FlyoutCloak.Find(Native.ExplorerPid()))) Log.Write("guard: the app ended while ^ was invisible; made it visible again");
        }
    }
}
