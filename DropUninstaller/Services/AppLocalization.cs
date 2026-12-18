using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace DropUninstaller.Services;

/// The app's UI language.
///
/// Every text in the code is written as T("Nederlands", "English"). Dutch
/// and English come straight from those two arguments; any other language
/// looks the English sentence up in its own embedded Languages/{code}.json
/// ({ "English sentence": "translation" }). A sentence that isn't
/// translated (yet) shows in English — never as an empty label.
///
/// Texts with values in them use placeholders — TF("'{0}' draait nog",
/// "'{0}' is still running", name) — so the sentence stays the same for
/// the lookup and the values are filled in after translating.
public static class AppLocalization
{
    public sealed record Language(string Code, string NativeName);

    /// Every language the app offers, in its own name. "en" and "nl" are
    /// built in; the others need a Languages/{Code}.json.
    public static readonly IReadOnlyList<Language> Languages = new[]
    {
        new Language("en", "English"),
        new Language("nl", "Nederlands"),
        new Language("de", "Deutsch"),
        new Language("fr", "Français"),
        new Language("es", "Español"),
        new Language("it", "Italiano"),
        new Language("pt-BR", "Português (Brasil)"),
        new Language("pt-PT", "Português (Portugal)"),
        new Language("pl", "Polski"),
        new Language("cs", "Čeština"),
        new Language("hu", "Magyar"),
        new Language("ro", "Română"),
        new Language("sv", "Svenska"),
        new Language("da", "Dansk"),
        new Language("nb", "Norsk bokmål"),
        new Language("fi", "Suomi"),
        new Language("el", "Ελληνικά"),
        new Language("tr", "Türkçe"),
        new Language("ru", "Русский"),
        new Language("uk", "Українська"),
        new Language("ja", "日本語"),
        new Language("ko", "한국어"),
        new Language("zh-Hans", "简体中文"),
        new Language("zh-Hant", "繁體中文"),
        new Language("id", "Bahasa Indonesia"),
        new Language("vi", "Tiếng Việt"),
    };

    /// The active language code ("en", "nl", "de", ...).
    public static string Current { get; private set; } = "en";

    public static bool Dutch => Current == "nl";

    /// The culture matching the active language, for dates and numbers.
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en");

    private static Dictionary<string, string>? _table;

    /// Languages that actually have a translation file (plus en/nl) — only
    /// these are offered in Settings.
    public static IReadOnlyList<Language> Available =>
        Languages.Where(l => l.Code is "en" or "nl" || HasTable(l.Code)).ToList();

    public static void Apply(string languageSetting)
    {
        Current = Resolve(languageSetting);
        _table = Current is "en" or "nl" ? null : LoadTable(Current);
        try
        {
            Culture = CultureInfo.GetCultureInfo(Current);
        }
        catch (CultureNotFoundException)
        {
            Culture = CultureInfo.GetCultureInfo("en");
        }
    }

    /// "auto" picks Windows' own display language when the app has it
    /// (pt-BR before pt-PT, zh-Hant for Taiwan/Hong Kong/Macau), else English.
    /// A stored code the app no longer has also falls back to auto.
    private static string Resolve(string setting)
    {
        if (setting != "auto" && Available.Any(l => l.Code == setting))
            return setting;

        var ui = CultureInfo.CurrentUICulture;
        var exact = Available.FirstOrDefault(l => l.Code.Equals(ui.Name, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact.Code;

        return ui.TwoLetterISOLanguageName.ToLowerInvariant() switch
        {
            "pt" when Available.Any(l => l.Code == "pt-BR") && ui.Name != "pt-PT" => "pt-BR",
            "zh" when ui.Name is "zh-TW" or "zh-HK" or "zh-MO" or "zh-Hant" && Available.Any(l => l.Code == "zh-Hant") => "zh-Hant",
            "zh" when Available.Any(l => l.Code == "zh-Hans") => "zh-Hans",
            "no" or "nn" when Available.Any(l => l.Code == "nb") => "nb",
            var two => Available.FirstOrDefault(l => l.Code == two)?.Code ?? "en",
        };
    }

    public static string T(string nl, string en)
    {
        if (Current == "nl")
            return nl;
        if (_table is not null && _table.TryGetValue(en, out var translated) && !string.IsNullOrEmpty(translated))
            return translated;
        return en;
    }

    /// T with {0}, {1}, ... filled in after translating. A translation whose
    /// placeholders don't fit (a typo in a language file) falls back to the
    /// English sentence instead of throwing. (Its own name, not a T overload:
    /// `var t = AppLocalization.T;` is used all over and needs T to be the
    /// only method by that name.)
    public static string TF(string nl, string en, params object?[] args)
    {
        var format = T(nl, en);
        try
        {
            return string.Format(Culture, format, args);
        }
        catch (FormatException)
        {
            return string.Format(Culture, Current == "nl" ? nl : en, args);
        }
    }

    private const string ResourcePrefix = "DropUninstaller.Languages.";

    private static bool HasTable(string code) =>
        typeof(AppLocalization).Assembly.GetManifestResourceInfo(ResourcePrefix + code + ".json") is not null;

    private static Dictionary<string, string>? LoadTable(string code)
    {
        try
        {
            using var stream = typeof(AppLocalization).Assembly.GetManifestResourceStream(ResourcePrefix + code + ".json");
            if (stream is null)
                return null;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        }
        catch
        {
            // A broken language file must never stop the app: English it is.
            return null;
        }
    }
}
