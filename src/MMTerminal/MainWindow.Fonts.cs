using System.Windows;
using MMTerminal.Core;
using MMTerminal.Terminal;
using MMTerminal.Ui;

namespace MMTerminal;

/// <summary>Font button on the rail: terminal font family (installed in Windows) and size.</summary>
public partial class MainWindow
{
    private void FontButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FontPickerWindow(FontCatalog.FirstFamily(_settings.FontFamily), _settings.BaseFontSize) { Owner = this };
        // Live preview in every open terminal; on Cancel the picker sends the original back.
        picker.Previewed += (family, size) => ApplyTerminalFont(FontCatalog.ToCss(family), size, _settings.BaseFontSize);
        if (picker.ShowDialog() != true) return;

        _settings.FontFamily = FontCatalog.ToCss(picker.ResultFamily);
        _settings.FontSize = _settings.BaseFontSize = picker.ResultSize;
        ApplyTerminalFont(_settings.FontFamily, _settings.FontSize, _settings.BaseFontSize);
        if (!AppPaths.IsElevated) _settings.Save();
    }

    private void ApplyTerminalFont(string css, double size, double baseSize)
    {
        foreach (var tab in Tabs)
            if (tab.View is TerminalView terminal) terminal.SetFont(css, size, baseSize);
    }
}
