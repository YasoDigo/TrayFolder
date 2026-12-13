using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace TrayFolder
{
    /// <summary>Reads where a .lnk shortcut points (cached; shortcuts rarely change).</summary>
    internal static class Shortcut
    {
        static readonly Dictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr fd, uint flags);
            // The rest of the interface is not used; only its first method is called.
        }

        /// <summary>The file the shortcut starts, or null (not a shortcut, broken, or an app id inside).</summary>
        public static string? Target(string lnk)
        {
            lock (Cache)
                if (Cache.TryGetValue(lnk, out var known)) return known;
            string? result = null;
            try
            {
                var link = new ShellLink();
                try
                {
                    ((IPersistFile)link).Load(lnk, 0);
                    var sb = new StringBuilder(1024);
                    ((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                    if (sb.Length > 0) result = Environment.ExpandEnvironmentVariables(sb.ToString());
                }
                finally { Marshal.ReleaseComObject(link); }
            }
            catch (Exception ex) { Log.Write($"shortcut '{lnk}': {ex.Message}"); }
            lock (Cache) Cache[lnk] = result;
            return result;
        }
    }
}
