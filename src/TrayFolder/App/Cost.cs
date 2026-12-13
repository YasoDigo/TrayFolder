using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace TrayFolder
{
    /// <summary>
    /// What the background work costs: CPU cycles spent in each kind of job (measured per thread, so
    /// waiting does not count), written to the log as a share of the total every 30 minutes
    /// (TRAYFOLDER_COSTLOG=seconds for a shorter period while checking).
    /// </summary>
    internal static class Cost
    {
        [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();

        static readonly Dictionary<string, (ulong Cycles, int Runs)> Spent = new();
        static DateTime _since = DateTime.Now;
        static readonly double Period = double.TryParse(Environment.GetEnvironmentVariable("TRAYFOLDER_COSTLOG"), out var s) && s > 0 ? s : 1800;

        static ulong Cycles() => QueryThreadCycleTime(GetCurrentThread(), out var c) ? c : 0;

        public static void Measure(string what, Action a)
        {
            ulong t0 = Cycles();
            try { a(); }
            finally { Add(what, Cycles() - t0); }
        }

        public static void Add(string what, ulong cycles)
        {
            lock (Spent) { var (c, n) = Spent.GetValueOrDefault(what); Spent[what] = (c + cycles, n + 1); }
        }

        /// <summary>Called now and then; logs and restarts the count once the period is over.</summary>
        public static void MaybeReport()
        {
            double min = (DateTime.Now - _since).TotalMinutes;
            if (min * 60 < Period) return;
            string line;
            lock (Spent)
            {
                ulong total = Spent.Values.Aggregate(0UL, (a, v) => a + v.Cycles);
                line = string.Join(", ", Spent.OrderByDescending(kv => kv.Value.Cycles).Select(kv =>
                    $"{kv.Key} {(total == 0 ? 0 : 100.0 * kv.Value.Cycles / total):0}% ({kv.Value.Runs}×, {kv.Value.Cycles / 1e6 / Math.Max(1, kv.Value.Runs):0.0} Mcycles each)"));
                Spent.Clear();
            }
            Log.Write($"cost over {min:0} min: {line}");
            _since = DateTime.Now;
        }
    }
}
