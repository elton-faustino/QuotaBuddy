using System.Globalization;

namespace QuotaBuddy;

public enum AppLanguage { English, Portuguese }

public static class Strings
{
    public static AppLanguage Current { get; private set; } = AppLanguage.English;

    public static bool Pt => Current == AppLanguage.Portuguese;

    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Pt ? "pt-BR" : "en-US");

    public static string Tag => Pt ? "pt" : "en";

    public static void Use(AppLanguage language) => Current = language;

    public static void Use(string? tag) => Current = tag != null && tag.StartsWith("pt", StringComparison.OrdinalIgnoreCase) ? AppLanguage.Portuguese : AppLanguage.English;

    public static string T(string english, string portuguese) => Pt ? portuguese : english;
}
