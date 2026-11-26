using System.Globalization;
using System.Reflection;
using System.Windows.Markup;
using Microsoft.Win32;

namespace MMTerminal.Core;

/// <summary>
/// UI language. Portuguese is the source language: every UI string is written in Portuguese in the code
/// and used as the key; <c>L.T("Conectar")</c> returns it in the current language.
/// Translations live in Core/Strings/*.cs as (pt, it, en) triples.
///
/// The language is fixed at startup (changing it needs a restart): the user's choice in the app, else the
/// language picked in the installer, else the Windows display language.
/// </summary>
public static class L
{
    public static readonly (string Code, string Name)[] Languages =
    [
        ("pt", "Português"),
        ("it", "Italiano"),
        ("en", "English"),
    ];

    private static Dictionary<string, string> _table = new();

    /// <summary>"pt", "it" or "en".</summary>
    public static string Lang { get; private set; } = "pt";

    public static CultureInfo Culture => Lang switch
    {
        "it" => CultureInfo.GetCultureInfo("it-IT"),
        "en" => CultureInfo.GetCultureInfo("en-US"),
        _ => CultureInfo.GetCultureInfo("pt-BR"),
    };

    /// <param name="setting">AppSettings.Language: "auto", "pt", "it" or "en".</param>
    public static void Init(string? setting)
    {
        Lang = Resolve(setting);
        _table = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Lang == "pt") return;
        var index = Lang == "it" ? 1 : 2;
        foreach (var (pt, it, en) in AllEntries())
            _table[pt] = index == 1 ? it : en;
    }

    /// <summary>The string in the current language (the Portuguese text itself when untranslated).</summary>
    public static string T(string pt) => _table.TryGetValue(pt, out var s) && s.Length > 0 ? s : pt;

    /// <summary>Translate, then fill {0}, {1}… placeholders.</summary>
    public static string F(string pt, params object?[] args) => string.Format(Culture, T(pt), args);

    /// <summary>What "auto" resolves to right now (installer choice, else Windows).</summary>
    public static string AutoLanguage()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\MMTerminal");
            // Written by the installer: the Inno Setup language name.
            switch (key?.GetValue("Language") as string)
            {
                case "brazilianportuguese": return "pt";
                case "italian": return "it";
                case "english": return "en";
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "pt" => "pt",
            "it" => "it",
            _ => "en",
        };
    }

    private static string Resolve(string? setting) =>
        setting is "pt" or "it" or "en" ? setting : AutoLanguage();

    /// <summary>Every (pt, it, en) array declared as a static field of <see cref="Strings"/>.</summary>
    internal static IEnumerable<(string Pt, string It, string En)> AllEntries() =>
        typeof(Strings).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => f.FieldType == typeof((string, string, string)[]))
            .SelectMany(f => ((string, string, string)[])f.GetValue(null)!);
}

/// <summary>Translation tables, one partial file per area (Core/Strings/*.cs).</summary>
internal static partial class Strings;

/// <summary>XAML: <c>Text="{l:T 'Nova sessão'}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string text) => Text = text;

    [ConstructorArgument("text")]
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
