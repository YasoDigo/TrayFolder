using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace TrayFolder
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Before anything of WinForms is loaded: this process only sleeps.
            if (args.Length == 2 && args[0] == "--guard" && uint.TryParse(args[1], out uint app)) { Guard.Run(app); return; }
            if (args.Length == 1 && args[0] == "--quit") { Environment.ExitCode = Quit.Ask() ? 0 : 1; return; }
            Start(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Start(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            if (Commands.Run(args)) return;

            using var single = new Mutex(true, "TrayFolder-single-instance", out bool first);
            if (!first) return;
            // A UI mistake should cost one action, not the whole app (and the folder icons with it).
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => Log.Write("UI error: " + e.Exception);
            Guard.Start();
            Application.Run(new TrayApp());
        }
    }
}
