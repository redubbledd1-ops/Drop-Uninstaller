using System.Globalization;

namespace DropUninstaller.Services;

/// Minimal two-language (NL/EN) switch. "auto" detects Dutch from the
/// system's UI culture and falls back to English for anything else.
public static class AppLocalization
{
    public static bool Dutch { get; private set; }

    public static void Apply(string languageSetting)
    {
        Dutch = languageSetting switch
        {
            "nl" => true,
            "en" => false,
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("nl", StringComparison.OrdinalIgnoreCase)
        };
    }

    public static string T(string nl, string en) => Dutch ? nl : en;
}
