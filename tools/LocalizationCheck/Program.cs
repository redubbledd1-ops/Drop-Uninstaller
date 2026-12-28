// Localization check for Drop Uninstaller.
//
//   dotnet run --project tools/LocalizationCheck            check only
//   dotnet run --project tools/LocalizationCheck -- --write also rewrite the files
//
// 1. Reads every .cs file of the app and collects each T("nl", "en"),
//    TF("nl", "en", ...) and Refuse("nl", "en") call. The English text is the
//    key the language files use.
// 2. Writes DropUninstaller/Languages/_source.json: { english: dutch }, every
//    text once, in code order — the list a translator works from. (Files
//    starting with "_" are not built into the app.)
// 3. Checks every DropUninstaller/Languages/<code>.json:
//      missing   — English texts without a translation (shown in English)
//      obsolete  — translations for texts the code no longer has
//      broken    — {0} placeholders that don't match the English text; the
//                  app would fall back to English for those, but they are
//                  still errors
//    With --write, obsolete keys are dropped and the file is re-sorted in
//    code order, so diffs stay readable.
//
// Exit code 1 when a call can't be read (not plain string literals), when
// Dutch and English placeholders differ, or when a language file is broken.
// Missing translations are reported but don't fail the check.

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var write = args.Contains("--write");
var repo = FindRepoRoot();
var appDir = Path.Combine(repo, "DropUninstaller");
var langDir = Path.Combine(appDir, "Languages");
Directory.CreateDirectory(langDir);

var methodNames = new HashSet<string> { "T", "t", "TF", "Refuse" };
var entries = new List<(string En, string Nl, string Where)>();
var errors = new List<string>();

foreach (var file in Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
             .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                      && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
{
    var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file);
    foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
    {
        var name = call.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax { Name: IdentifierNameSyntax id } => id.Identifier.Text,
            _ => null,
        };
        if (name is null || !methodNames.Contains(name) || call.ArgumentList.Arguments.Count < 2)
            continue;

        var line = call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var where = $"{Path.GetRelativePath(repo, file)}:{line}";

        var nl = Constant(call.ArgumentList.Arguments[0].Expression);
        var en = Constant(call.ArgumentList.Arguments[1].Expression);
        if (nl is null || en is null)
        {
            // AppLocalization's own T(nl, en) and Refuse's inner T(nl, en)
            // pass variables through — those texts are collected at the caller.
            var text = call.ToString();
            if (text is not ("T(nl, en)" or "AppLocalization.T(nl, en)"))
                errors.Add($"{where}: not plain string literals: {Shorten(text)}");
            continue;
        }

        if (!Placeholders(nl).SetEquals(Placeholders(en)))
            errors.Add($"{where}: Dutch and English use different placeholders: \"{Shorten(en)}\"");

        entries.Add((en, nl, where));
    }
}

// Every English text once, first occurrence wins. The same English with two
// different Dutch texts is fine (Dutch doesn't use the files), but worth a note.
var source = new List<(string En, string Nl)>();
var seen = new Dictionary<string, string>();
var notes = new List<string>();
foreach (var (en, nl, where) in entries)
{
    if (seen.TryGetValue(en, out var firstNl))
    {
        if (firstNl != nl)
            notes.Add($"{where}: same English as elsewhere, different Dutch: \"{Shorten(en)}\"");
        continue;
    }
    seen[en] = nl;
    source.Add((en, nl));
}

var json = new JsonSerializerOptions
{
    WriteIndented = true,
    // Keep é, ü, 日本語 etc. readable in the files.
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

WriteJson(Path.Combine(langDir, "_source.json"), source.Select(s => KeyValuePair.Create(s.En, s.Nl)));
Console.WriteLine($"{source.Count} texts ({entries.Count} calls) -> Languages/_source.json");

foreach (var file in Directory.EnumerateFiles(langDir, "*.json").Where(f => !Path.GetFileName(f).StartsWith('_')).Order())
{
    var code = Path.GetFileNameWithoutExtension(file);
    Dictionary<string, string> table;
    try
    {
        table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? new();
    }
    catch (JsonException ex)
    {
        errors.Add($"Languages/{code}.json: not valid JSON: {ex.Message}");
        continue;
    }

    var missing = source.Count(s => !table.TryGetValue(s.En, out var v) || string.IsNullOrWhiteSpace(v));
    var obsolete = table.Keys.Where(k => !seen.ContainsKey(k)).ToList();
    var broken = table.Where(kv => seen.ContainsKey(kv.Key) && !string.IsNullOrEmpty(kv.Value)
                                   && !Placeholders(kv.Key).SetEquals(Placeholders(kv.Value)))
                      .Select(kv => kv.Key).ToList();

    Console.WriteLine($"{code,-8} {source.Count - missing,4}/{source.Count} translated, {missing} missing, {obsolete.Count} obsolete, {broken.Count} broken");
    foreach (var key in broken)
        errors.Add($"Languages/{code}.json: placeholders don't match: \"{Shorten(key)}\"");

    if (write)
    {
        var ordered = source.Where(s => table.ContainsKey(s.En)).Select(s => KeyValuePair.Create(s.En, table[s.En]));
        WriteJson(file, ordered);
    }
}

foreach (var note in notes)
    Console.WriteLine($"note: {note}");
foreach (var error in errors)
    Console.WriteLine($"ERROR: {error}");
return errors.Count == 0 ? 0 : 1;

// ---- helpers ----

void WriteJson(string path, IEnumerable<KeyValuePair<string, string>> pairs)
{
    // A plain Dictionary keeps insertion order when nothing is removed.
    var dict = new Dictionary<string, string>();
    foreach (var (k, v) in pairs)
        dict[k] = v;
    File.WriteAllText(path, JsonSerializer.Serialize(dict, json) + "\n", new UTF8Encoding(false));
}

// The value of a string literal, "a" + "b", or an interpolated string without
// holes. Anything else (a variable, a $"...{x}...") is null.
static string? Constant(ExpressionSyntax e) => e switch
{
    LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.StringLiteralExpression) => lit.Token.ValueText,
    BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.AddExpression)
        => Constant(bin.Left) is { } l && Constant(bin.Right) is { } r ? l + r : null,
    ParenthesizedExpressionSyntax p => Constant(p.Expression),
    InterpolatedStringExpressionSyntax interp when interp.Contents.All(c => c is InterpolatedStringTextSyntax)
        => string.Concat(interp.Contents.Cast<InterpolatedStringTextSyntax>().Select(c => c.TextToken.ValueText)),
    _ => null,
};

// {0}, {1:0.#} -> "0", "1". Escaped {{ }} are not placeholders.
static HashSet<string> Placeholders(string s) =>
    Regex.Matches(s.Replace("{{", "").Replace("}}", ""), @"\{(\d+)(?:[,:][^}]*)?\}")
         .Select(m => m.Groups[1].Value).ToHashSet();

static string Shorten(string s)
{
    s = s.Replace("\n", "\\n");
    return s.Length > 80 ? s[..77] + "..." : s;
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "DropUninstaller", "Services")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run this from inside the Drop Uninstaller repository.");
}
