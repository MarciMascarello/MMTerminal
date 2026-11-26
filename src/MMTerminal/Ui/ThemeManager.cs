using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using MMTerminal.Core;
using MMTerminal.Native;

namespace MMTerminal.Ui;

/// <summary>
/// Light / dark / follow-Windows theme plus an accent color (preset, custom, or the Windows accent).
/// Every themed brush is an application resource referenced with DynamicResource, so replacing the
/// resources restyles the whole UI live; terminals are told separately (see <see cref="Changed"/>).
/// </summary>
public static class ThemeManager
{
    public static readonly (string Name, string Hex)[] Presets =
    [
        ("Verde", "#3FD1A8"),
        ("Azul", "#3B8EEA"),
        ("Roxo", "#9D7CF2"),
        ("Rosa", "#E4579C"),
        ("Vermelho", "#E5534B"),
        ("Laranja", "#F08C3A"),
        ("Amarelo", "#E3B341"),
        ("Neutro", "neutral"), // white on dark, near-black on light
    ];

    private static AppSettings? _settings;

    /// <summary>Raised after the theme or accent changed (UI thread).</summary>
    public static event Action? Changed;

    public static bool IsDark { get; private set; } = true;
    public static Color Accent { get; private set; } = (Color)ColorConverter.ConvertFromString("#3FD1A8");
    public static string AccentHex => $"#{Accent.R:X2}{Accent.G:X2}{Accent.B:X2}";

    /// <summary>Title bar color as COLORREF (0x00BBGGRR), matching the window background.</summary>
    public static int CaptionColorBgr { get; private set; } = 0x001E1917;

    public static void Initialize(AppSettings settings)
    {
        var first = _settings is null;
        _settings = settings;
        if (!first)
        {
            Apply();
            return;
        }
        // Windows theme/accent changes arrive here; re-apply when we follow them.
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)) return;
            if (_settings is { ThemeMode: "system" } or { AccentMode: "system" })
                Application.Current?.Dispatcher.BeginInvoke(Apply);
        };
        Apply();
    }

    public static void Apply()
    {
        if (_settings is null) return;
        IsDark = _settings.ThemeMode switch
        {
            "light" => false,
            "system" => !WindowsUsesLightApps(),
            _ => true,
        };
        var palette = IsDark ? DarkPalette : LightPalette;
        Accent = ResolveAccent(_settings, palette["Bg"]);

        var resources = Application.Current.Resources;
        foreach (var (key, color) in palette) resources[key] = Frozen(color);
        resources["Accent"] = Frozen(Accent);
        resources["AccentSoft"] = Frozen(Mix(palette["Bg"], Accent, IsDark ? 0.28 : 0.22));
        resources["AccentText"] = Frozen(Luminance(Accent) > 0.45 ? Color.FromRgb(0x10, 0x14, 0x18) : Colors.White);

        var bg = palette["Bg"];
        CaptionColorBgr = bg.R | (bg.G << 8) | (bg.B << 16);
        foreach (Window w in Application.Current.Windows) ApplyChrome(w);
        Changed?.Invoke();
    }

    /// <summary>Dark/light title bar in the window's color. Call from SourceInitialized for new windows.</summary>
    public static void ApplyChrome(Window window)
    {
        if (new WindowInteropHelper(window).Handle == IntPtr.Zero) return;
        WindowEffects.UseTitleBar(window, IsDark, CaptionColorBgr);
    }

    /// <summary>The xterm.js theme for the current mode, with the cursor in the accent color.</summary>
    public static IReadOnlyDictionary<string, string> TerminalTheme()
    {
        var theme = new Dictionary<string, string>(IsDark ? Terminal.TerminalThemes.Default : Terminal.TerminalThemes.Light)
        {
            ["cursor"] = AccentHex,
        };
        theme["cursorAccent"] = theme["background"];
        return theme;
    }

    // ---- Accent ----

    private static Color ResolveAccent(AppSettings s, Color bg)
    {
        Color accent;
        if (s.AccentMode == "system" && WindowsAccent() is { } windows)
            accent = windows;
        else if (s.AccentColor == "neutral")
            accent = IsDark ? Color.FromRgb(0xE6, 0xE9, 0xEF) : Color.FromRgb(0x2B, 0x30, 0x38);
        else
            accent = TryParse(s.AccentColor) ?? (Color)ColorConverter.ConvertFromString("#3FD1A8");
        // Keep the accent readable on the background (e.g. a dark Windows accent on the dark theme).
        return EnsureContrast(accent, bg, 3.0);
    }

    public static Color? TryParse(string? hex)
    {
        try { return hex is null ? null : (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// The Windows accent in the shade Windows itself uses for the current mode: its AccentPalette holds
    /// lighter shades (for dark mode) and darker ones (for light mode) around the base color.
    /// </summary>
    public static Color? WindowsAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (key?.GetValue("AccentPalette") is byte[] { Length: >= 32 } palette)
            {
                var i = IsDark ? 1 : 4; // Light2 on dark, Dark1 on light
                return Color.FromRgb(palette[i * 4], palette[i * 4 + 1], palette[i * 4 + 2]);
            }
            using var dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (dwm?.GetValue("AccentColor") is int abgr)
                return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        return null;
    }

    private static bool WindowsUsesLightApps()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ---- Palettes ----

    private static readonly Dictionary<string, Color> DarkPalette = new()
    {
        ["Bg"] = Hex("#17191E"),
        ["Panel"] = Hex("#1D2026"),
        ["Surface"] = Hex("#1E2128"),
        ["Input"] = Hex("#15171C"),
        ["Hover"] = Hex("#2A2E37"),
        ["Selected"] = Hex("#30353F"),
        ["Border"] = Hex("#2A2E36"),
        ["Text"] = Hex("#D7DAE0"),
        ["Muted"] = Hex("#8B919D"),
        ["ScrollThumb"] = Hex("#3A3F4B"),
    };

    private static readonly Dictionary<string, Color> LightPalette = new()
    {
        ["Bg"] = Hex("#ECEEF2"),
        ["Panel"] = Hex("#F6F7F9"),
        ["Surface"] = Hex("#FFFFFF"),
        ["Input"] = Hex("#FFFFFF"),
        ["Hover"] = Hex("#E1E4EA"),
        ["Selected"] = Hex("#D6DBE3"),
        ["Border"] = Hex("#D3D8E0"),
        ["Text"] = Hex("#1F2328"),
        ["Muted"] = Hex("#646C78"),
        ["ScrollThumb"] = Hex("#C3C9D2"),
    };

    // ---- Color helpers ----

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static double Channel(byte c)
    {
        var v = c / 255.0;
        return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

    private static double Contrast(Color a, Color b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>Moves the color toward white (dark bg) or black (light bg) until it reaches the ratio.</summary>
    private static Color EnsureContrast(Color color, Color bg, double ratio)
    {
        var target = Luminance(bg) < 0.5 ? Colors.White : Colors.Black;
        for (var i = 0; i < 10 && Contrast(color, bg) < ratio; i++) color = Mix(color, target, 0.15);
        return color;
    }
}
