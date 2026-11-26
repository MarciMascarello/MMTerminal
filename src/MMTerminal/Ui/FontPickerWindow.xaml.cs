using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MMTerminal.Core;

namespace MMTerminal.Ui;

/// <summary>
/// Terminal font: a family installed in Windows plus a size. Every change is previewed live in the open
/// terminals through <see cref="Previewed"/>; Cancel puts the original back.
/// </summary>
public partial class FontPickerWindow : Window
{
    private const double MinSize = 6, MaxSize = 40;
    private const string Sample =
        "user@server:~$ ls -la /var/log\n" +
        "drwxr-xr-x  2 root root 4096 app.log\n" +
        "0O 1lI| {}[]() <= => != == -> ~ @#$%\n" +
        "ÀÉÎÕÜ ção àèìòù ñ ß €";

    private sealed record Row(string Name, string Tag);

    private readonly string _originalFamily;
    private readonly double _originalSize;
    private bool _ready;

    /// <summary>Raised with (family, size) whenever the choice changes, and with the original on Cancel.</summary>
    public event Action<string, double>? Previewed;

    public string ResultFamily { get; private set; }
    public double ResultSize { get; private set; }

    public FontPickerWindow(string family, double size)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyChrome(this);
        _originalFamily = ResultFamily = family;
        _originalSize = ResultSize = size;

        Preview.Text = Sample;
        SizeBox.Text = size.ToString("0.#", CultureInfo.CurrentCulture);
        // A family chosen earlier that is not monospace: show everything so it can be selected.
        ShowAllBox.IsChecked = FontCatalog.Installed.Any(f => Same(f.Name, family) && !f.IsMonospace);
        Fill();
        _ready = true;
        UpdatePreview();
        Loaded += (_, _) =>
        {
            FontList.ScrollIntoView(FontList.SelectedItem);
            SearchBox.Focus();
        };
        Closed += (_, _) =>
        {
            if (DialogResult != true) Previewed?.Invoke(_originalFamily, _originalSize);
        };
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void Fill()
    {
        var filter = SearchBox.Text.Trim();
        var showAll = ShowAllBox.IsChecked == true;
        var rows = FontCatalog.Installed
            .Where(f => showAll || f.IsMonospace || Same(f.Name, ResultFamily))
            .Where(f => filter.Length == 0 || f.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .Select(f => new Row(f.Name, Same(f.Name, FontCatalog.DefaultFamily) ? L.T("padrão")
                : f.IsMonospace ? "" : L.T("proporcional")))
            .ToList();
        // The default is always offered, even if Windows lacks it (the terminal then falls back to Consolas).
        if (!rows.Any(r => Same(r.Name, FontCatalog.DefaultFamily)) && filter.Length == 0)
            rows.Insert(0, new Row(FontCatalog.DefaultFamily, L.T("padrão")));

        var wasReady = _ready;
        _ready = false;
        FontList.ItemsSource = rows;
        FontList.SelectedItem = rows.FirstOrDefault(r => Same(r.Name, ResultFamily));
        _ready = wasReady;
    }

    private void UpdatePreview()
    {
        if (!_ready) return;
        Preview.FontFamily = new FontFamily(ResultFamily + ", Consolas");
        Preview.FontSize = ResultSize;
        Preview.LineHeight = Math.Round(ResultSize * 1.35);
        Previewed?.Invoke(ResultFamily, ResultSize);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Fill();

    /// <summary>↓ from the search box goes into the list, like a combo box.</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || FontList.Items.Count == 0) return;
        if (FontList.SelectedIndex < 0) FontList.SelectedIndex = 0;
        (FontList.ItemContainerGenerator.ContainerFromIndex(FontList.SelectedIndex) as ListBoxItem)?.Focus();
        e.Handled = true;
    }

    private void ShowAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) Fill();
    }

    private void FontList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || FontList.SelectedItem is not Row row) return;
        ResultFamily = row.Name;
        UpdatePreview();
    }

    private void SizeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        if (double.TryParse(SizeBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var size)
            || double.TryParse(SizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out size))
        {
            if (size is >= MinSize and <= MaxSize)
            {
                ResultSize = size;
                UpdatePreview();
            }
        }
    }

    private void Smaller_Click(object sender, RoutedEventArgs e) => SetSize(ResultSize - 1);
    private void Larger_Click(object sender, RoutedEventArgs e) => SetSize(ResultSize + 1);

    private void SetSize(double size)
    {
        size = Math.Clamp(Math.Round(size), MinSize, MaxSize);
        SizeBox.Text = size.ToString("0.#", CultureInfo.CurrentCulture); // TextChanged applies it
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        ResultFamily = FontCatalog.DefaultFamily;
        SearchBox.Text = "";
        ShowAllBox.IsChecked = false;
        Fill();
        FontList.ScrollIntoView(FontList.SelectedItem);
        SetSize(FontCatalog.DefaultSize);
        UpdatePreview();
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
