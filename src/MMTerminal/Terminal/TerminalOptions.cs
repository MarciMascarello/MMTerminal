using MMTerminal.Core;

namespace MMTerminal.Terminal;

/// <summary>Everything the xterm.js page needs to build a terminal. Serialized as-is to the page.</summary>
public sealed record TerminalOptions(
    string FontFamily,
    double FontSize,
    int Scrollback,
    IReadOnlyDictionary<string, string> Theme,
    bool WindowsPty,
    bool Highlighting,
    double DefaultFontSize)
{
    public string Background => Theme["background"];

    public static TerminalOptions ForLocalShell(AppSettings s) =>
        new(s.FontFamily, s.FontSize, s.Scrollback, Ui.ThemeManager.TerminalTheme(), WindowsPty: true, s.Highlighting, s.BaseFontSize);

    public static TerminalOptions ForRemote(AppSettings s) =>
        new(s.FontFamily, s.FontSize, s.Scrollback, Ui.ThemeManager.TerminalTheme(), WindowsPty: false, s.Highlighting, s.BaseFontSize);

    public object ToPageConfig() => new
    {
        fontFamily = FontFamily,
        fontSize = FontSize,
        // What Ctrl+0 returns to.
        defaultFontSize = DefaultFontSize,
        scrollback = Scrollback,
        theme = Theme,
        highlighting = Highlighting,
        // Lets xterm.js apply ConPTY-specific reflow/wrapping heuristics.
        windowsPty = WindowsPty ? new { backend = "conpty", buildNumber = Environment.OSVersion.Version.Build } : null,
    };
}

public static class TerminalThemes
{
    public static readonly IReadOnlyDictionary<string, string> Default = new Dictionary<string, string>
    {
        ["background"] = "#1E2128",
        ["foreground"] = "#D7DAE0",
        ["cursor"] = "#3FD1A8",
        ["cursorAccent"] = "#1E2128",
        ["selectionBackground"] = "#3A4150",
        ["black"] = "#2B303B",
        ["red"] = "#E06C75",
        ["green"] = "#98C379",
        ["yellow"] = "#E5C07B",
        ["blue"] = "#61AFEF",
        ["magenta"] = "#C678DD",
        ["cyan"] = "#56B6C2",
        ["white"] = "#ABB2BF",
        ["brightBlack"] = "#5C6370",
        ["brightRed"] = "#F07A84",
        ["brightGreen"] = "#A8D98A",
        ["brightYellow"] = "#F0CF8F",
        ["brightBlue"] = "#7CC0FF",
        ["brightMagenta"] = "#D694EC",
        ["brightCyan"] = "#6FD0DC",
        ["brightWhite"] = "#E6E9EF",
    };

    /// <summary>Light theme: ANSI colors dark enough to read on white.</summary>
    public static readonly IReadOnlyDictionary<string, string> Light = new Dictionary<string, string>
    {
        ["background"] = "#FFFFFF",
        ["foreground"] = "#24292F",
        ["cursor"] = "#1F8F7A",
        ["cursorAccent"] = "#FFFFFF",
        ["selectionBackground"] = "#C8D3E0",
        ["black"] = "#24292F",
        ["red"] = "#CF222E",
        ["green"] = "#116329",
        ["yellow"] = "#7D4E00",
        ["blue"] = "#0969DA",
        ["magenta"] = "#8250DF",
        ["cyan"] = "#1B7C83",
        ["white"] = "#6E7781",
        ["brightBlack"] = "#57606A",
        ["brightRed"] = "#A40E26",
        ["brightGreen"] = "#1A7F37",
        ["brightYellow"] = "#633C01",
        ["brightBlue"] = "#218BFF",
        ["brightMagenta"] = "#A475F9",
        ["brightCyan"] = "#3192AA",
        ["brightWhite"] = "#8C959F",
    };
}
