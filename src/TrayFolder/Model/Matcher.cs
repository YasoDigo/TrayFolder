using System;
using System.Collections.Generic;
using System.Linq;

namespace TrayFolder
{
    /// <summary>
    /// Pairs registry entries (exe + first tooltip) with live flyout buttons (current tooltip).
    /// Tooltips change at run time ("PowerToys v0.85.1" in the registry, "PowerToys v0.102.3290" live),
    /// so the match is by leading words and the exe name, not equality.
    /// </summary>
    internal static class Matcher
    {
        static readonly char[] Seps = { ' ', '\t', '\r', '\n', '|', '-', ':', '(', ')', ',', '.', '·' };

        static string[] Words(string s) =>
            s.ToLowerInvariant().Split(Seps, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>The text stands in the name as whole words ("VPN" is in "VPN: on", not in "OpenVPNx").</summary>
        internal static bool HasWords(string name, string text)
        {
            for (int i = name.IndexOf(text, StringComparison.Ordinal); i >= 0; i = name.IndexOf(text, i + 1, StringComparison.Ordinal))
            {
                int end = i + text.Length;
                if ((i == 0 || !char.IsLetterOrDigit(name[i - 1]) || !char.IsLetterOrDigit(text[0]))
                    && (end == name.Length || !char.IsLetterOrDigit(name[end]) || !char.IsLetterOrDigit(text[^1]))) return true;
            }
            return false;
        }

        public static int Score(TrayEntry e, string buttonName)
        {
            string name = buttonName.ToLowerInvariant();
            string tip = e.Tooltip.Trim().ToLowerInvariant();
            int score = 0;

            if (tip.Length > 0 && HasWords(name, tip)) score = 100;
            else
            {
                var tw = Words(tip); var nw = Words(name);
                int lead = 0;
                while (lead < tw.Length && lead < nw.Length && tw[lead] == nw[lead]) lead++;
                if (lead > 0 && (tw[0].Length >= 3 || lead > 1)) score = 40 + 10 * lead;
            }

            string stem = e.ExeStem.ToLowerInvariant();
            // AutoHotkey: the live tooltip is the script name(s), the registry holds another script's name.
            if (stem.StartsWith("autohotkey") && name.Contains(".ahk")) score = Math.Max(score, 45);
            // "WhatsApp.Root" → "whatsapp", "tailscale-ipn" → "tailscale": the first part is the app's name.
            int dot = stem.IndexOfAny(new[] { '.', '-', '_' });
            if (dot >= 4) stem = stem.Substring(0, dot);
            if (stem.Length >= 4)
            {
                if (name.Contains(stem))
                {
                    score += 30;
                    // Many apps (Element, WhatsApp) register no tooltip at all: the exe name is all there is.
                    if (tip.Length == 0) score = Math.Max(score, 50);
                }
                else if (stem.Length >= 6 && name.Contains(stem.Substring(0, 6))) score += 15;
            }
            return score;
        }

        /// <summary>
        /// Assigns buttons to entries greedily by score. Returns entry index → button index.
        /// </summary>
        public static Dictionary<int, int> Assign(IReadOnlyList<TrayEntry> entries, IReadOnlyList<string> buttons)
        {
            var pairs = new List<(int s, int e, int b)>();
            for (int i = 0; i < entries.Count; i++)
                for (int j = 0; j < buttons.Count; j++)
                {
                    int s = Score(entries[i], buttons[j]);
                    if (s >= 40) pairs.Add((s, i, j));
                }
            var result = new Dictionary<int, int>();
            var usedB = new HashSet<int>();
            foreach (var p in pairs.OrderByDescending(p => p.s))
            {
                if (result.ContainsKey(p.e) || usedB.Contains(p.b)) continue;
                result[p.e] = p.b;
                usedB.Add(p.b);
            }
            return result;
        }
    }
}
