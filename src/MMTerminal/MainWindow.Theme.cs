using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using MMTerminal.Core;
using MMTerminal.Ui;

namespace MMTerminal;

/// <summary>Theme button on the rail: light / dark / system and the accent color.</summary>
public partial class MainWindow
{
    private const string Check = "";

    private void InitTheme()
    {
        ThemeManager.Initialize(_settings);
        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();
    }

    private void OnThemeChanged()
    {
        // TreeView selection uses the system highlight keys; point them at the themed brushes.
        var r = SessionTree.Resources;
        r[SystemColors.HighlightBrushKey] = FindResource("Selected");
        r[SystemColors.HighlightTextBrushKey] = FindResource("Text");
        r[SystemColors.InactiveSelectionHighlightBrushKey] = FindResource("Hover");
        r[SystemColors.InactiveSelectionHighlightTextBrushKey] = FindResource("Text");

        var theme = ThemeManager.TerminalTheme();
        foreach (var tab in Tabs) tab.View.ApplyTheme(theme);
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ThemeButton, Placement = PlacementMode.Right };

        menu.Items.Add(SectionHeader(L.T("Tema")));
        foreach (var (mode, label) in new[] { ("system", L.T("Sistema (seguir o Windows)")), ("dark", L.T("Escuro")), ("light", L.T("Claro")) })
            menu.Items.Add(MenuEntry(label, () => SetTheme(mode, null, null), _settings.ThemeMode == mode ? Check : ""));

        menu.Items.Add(new Separator());
        menu.Items.Add(SectionHeader(L.T("Cor de destaque")));
        var followsWindows = _settings.AccentMode == "system";
        var windows = ThemeManager.WindowsAccent() is { } w ? $"#{w.R:X2}{w.G:X2}{w.B:X2}" : null;
        menu.Items.Add(ColorEntry(L.T("Usar a cor do Windows"), windows, followsWindows,
            () => SetTheme(null, "system", null)));
        foreach (var (name, hex) in ThemeManager.Presets)
        {
            var selected = !followsWindows && string.Equals(_settings.AccentColor, hex, StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(ColorEntry(L.T(name), hex, selected, () => SetTheme(null, "preset", hex)));
        }

        var isCustom = !followsWindows && !ThemeManager.Presets.Any(p =>
            string.Equals(p.Hex, _settings.AccentColor, StringComparison.OrdinalIgnoreCase));
        menu.Items.Add(ColorEntry(isCustom ? L.F("Personalizada ({0})…", _settings.AccentColor) : L.T("Personalizada…"),
            isCustom ? _settings.AccentColor : null, isCustom, PickCustomAccent));

        menu.Items.Add(new Separator());
        menu.Items.Add(SectionHeader(L.T("Idioma")));
        var auto = L.Languages.First(l => l.Code == L.AutoLanguage()).Name;
        menu.Items.Add(MenuEntry(L.F("Automático ({0})", auto), () => SetLanguage("auto"),
            gesture: _settings.Language is not ("pt" or "it" or "en") ? "✓" : ""));
        foreach (var (code, name) in L.Languages)
            menu.Items.Add(MenuEntry(name, () => SetLanguage(code), gesture: _settings.Language == code ? "✓" : ""));
        menu.IsOpen = true;
    }

    /// <summary>The language is applied at startup, so switching offers to restart now.</summary>
    private void SetLanguage(string code)
    {
        if (_settings.Language == code) return;
        _settings.Language = code;
        if (!AppPaths.IsElevated) _settings.Save();
        var effective = code == "auto" ? L.AutoLanguage() : code;
        if (effective == L.Lang) return;
        if (Dialogs.Confirm(this, L.T("Idioma"), L.T("O novo idioma é aplicado ao reiniciar o MMTerminal. Reiniciar agora?"), L.T("Reiniciar")))
            RestartApp();
    }

    private void PickCustomAccent()
    {
        var initial = _settings.AccentMode == "preset" && _settings.AccentColor.StartsWith('#') ? _settings.AccentColor : "#";
        var input = Dialogs.Prompt(this, L.T("Cor personalizada"), L.T("Cor em hexadecimal (ex.: #FF8800):"), initial);
        if (input is null) return;
        var hex = input.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (hex.Length != 7 || ThemeManager.TryParse(hex) is null)
        {
            Dialogs.Info(this, L.T("Cor personalizada"), L.F("\"{0}\" não é uma cor válida. Use o formato #RRGGBB.", input));
            return;
        }
        SetTheme(null, "preset", hex.ToUpperInvariant());
    }

    private void SetTheme(string? mode, string? accentMode, string? accentColor)
    {
        if (mode is not null) _settings.ThemeMode = mode;
        if (accentMode is not null) _settings.AccentMode = accentMode;
        if (accentColor is not null) _settings.AccentColor = accentColor;
        ThemeManager.Apply();
        // The admin window never writes settings (the normal window owns them).
        if (!AppPaths.IsElevated) _settings.Save();
    }

    private static MenuItem SectionHeader(string text)
    {
        // Not disabled (the template would dim it); just not clickable or focusable.
        var item = new MenuItem
        {
            Header = text, FontSize = 11, FontWeight = FontWeights.SemiBold,
            IsHitTestVisible = false, Focusable = false,
        };
        item.SetResourceReference(ForegroundProperty, "Muted");
        return item;
    }

    /// <summary>A color choice: swatch (or a palette glyph when there is no color), name, and a check when selected.</summary>
    private static MenuItem ColorEntry(string name, string? hex, bool selected, Action action)
    {
        var item = MenuEntry(name, action, gesture: selected ? "✓" : "");
        if (hex == "neutral")
        {
            var swatch = Swatch();
            swatch.SetResourceReference(Shape.FillProperty, "Text");
            item.Icon = swatch;
        }
        else if (hex is not null && ThemeManager.TryParse(hex) is { } color)
        {
            var swatch = Swatch();
            swatch.Fill = new SolidColorBrush(color);
            item.Icon = swatch;
        }
        else
        {
            var glyph = new TextBlock
            {
                Text = "",
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 13,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            item.Icon = glyph;
        }
        if (selected) item.FontWeight = FontWeights.SemiBold;
        return item;
    }

    private static Ellipse Swatch()
    {
        var e = new Ellipse { Width = 14, Height = 14, StrokeThickness = 1 };
        e.SetResourceReference(Shape.StrokeProperty, "Border");
        return e;
    }
}
