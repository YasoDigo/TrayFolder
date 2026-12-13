using System.Globalization;

namespace TrayFolder
{
    /// <summary>
    /// The app speaks English and Turkish. Both texts stand side by side where they are used, so one is
    /// not changed without seeing the other.
    /// </summary>
    internal static class Lang
    {
        public static bool Turkish { get; private set; } = WindowsIsTurkish;

        static bool WindowsIsTurkish => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

        /// <summary>For the menu. Language names are written in their own language.</summary>
        public static (string? Key, string Text)[] Choices => new (string?, string)[] { (null, T("As in Windows", "Windows gibi")), ("en", "English"), ("tr", "Türkçe") };

        /// <summary>"en", "tr", or null for Windows' own.</summary>
        public static void Choose(string? key) => Turkish = key == null ? WindowsIsTurkish : key == "tr";

        public static string T(string english, string turkish) => Turkish ? turkish : english;
    }
}
