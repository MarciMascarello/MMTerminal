using System.Windows;
using System.Windows.Media;

namespace MMTerminal.Ui;

public sealed record FontChoice(string Name, bool IsMonospace);

/// <summary>
/// Font families installed in Windows, for the terminal font picker. The terminal (xterm.js in WebView2)
/// can use any installed family by name; monospace ones are the ones that make sense for a terminal.
/// </summary>
public static class FontCatalog
{
    public const string DefaultFamily = "Cascadia Mono";
    public const double DefaultSize = 14;

    private static IReadOnlyList<FontChoice>? _installed;

    public static IReadOnlyList<FontChoice> Installed => _installed ??= Load();

    /// <summary>CSS font-family list for the terminal: the chosen font, then safe fallbacks.</summary>
    public static string ToCss(string family) =>
        $"'{family.Replace("'", "")}', 'Cascadia Mono', 'Cascadia Code', Consolas, monospace";

    /// <summary>The first family of a CSS list ("'Fira Code', Consolas" → "Fira Code").</summary>
    public static string FirstFamily(string css)
    {
        var first = css.Split(',')[0].Trim().Trim('\'', '"');
        return first.Length > 0 ? first : DefaultFamily;
    }

    private static List<FontChoice> Load()
    {
        var list = new Dictionary<string, FontChoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in Fonts.SystemFontFamilies)
        {
            var name = family.Source;
            // WPF's composite fallbacks are not real fonts the browser knows.
            if (name.StartsWith("Global ", StringComparison.OrdinalIgnoreCase) || list.ContainsKey(name)) continue;
            var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            try
            {
                // Icon/symbol fonts (Wingdings, Segoe Fluent Icons…) are useless for text.
                if (!typeface.TryGetGlyphTypeface(out var glyphs) || glyphs.Symbol) continue;
                var widths = "iWm.0".Select(c => Advance(glyphs, c)).ToList();
                if (widths.Any(w => w is null)) continue;
                var mono = widths.All(w => Math.Abs(w!.Value - widths[0]!.Value) < 0.001);
                list[name] = new FontChoice(name, mono);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // A broken font file: leave it out.
            }
        }
        return list.Values.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static double? Advance(GlyphTypeface glyphs, char c) =>
        glyphs.CharacterToGlyphMap.TryGetValue(c, out var index) ? glyphs.AdvanceWidths[index] : null;
}
