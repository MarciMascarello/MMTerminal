using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MMTerminal.Core;
using MMTerminal.Vault;

namespace MMTerminal.Ui;

/// <summary>
/// Picks the vault credential of a session: search box plus the vault's folders, so it stays usable with hundreds
/// of passwords (a plain menu ran off the screen). Folders start closed, except the one holding the current choice.
/// </summary>
public sealed class CredentialPickerWindow : Window
{
    private readonly IReadOnlyList<Credential> _credentials;
    private readonly HashSet<string> _collapsed = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly string? _currentId;
    private readonly Func<string, double>? _folderOrder;

    /// <summary>What was chosen: <see cref="NoneChosen"/> = "ask for the password", else <see cref="ChosenId"/>.</summary>
    public string? ChosenId { get; private set; }
    public bool NoneChosen { get; private set; }
    public bool CreateRequested { get; private set; }

    /// <param name="folderOrder">The vault's manual folder order, so the picker shows the same tree as the vault panel.</param>
    public CredentialPickerWindow(IReadOnlyList<Credential> credentials, string? currentId, Func<string, double>? folderOrder = null)
    {
        _credentials = credentials;
        _currentId = currentId;
        _folderOrder = folderOrder;
        Title = L.T("Credencial do cofre");
        Width = 440;
        Height = 520;
        MinWidth = 340;
        MinHeight = 300;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = Application.Current.MainWindow?.Icon;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        SourceInitialized += (_, _) => ThemeManager.ApplyChrome(this);

        // Every folder starts closed except the path to the current credential.
        foreach (var c in credentials)
            foreach (var f in CredentialTree.PathTo(c.Folder)) _collapsed.Add(f);
        if (credentials.FirstOrDefault(c => c.Id == currentId) is { } current)
            foreach (var f in CredentialTree.PathTo(current.Folder)) _collapsed.Remove(f);

        _search = new TextBox { Style = Res<Style>("SearchBox"), Tag = L.T("Buscar por nome, usuário ou pasta…"), Margin = new Thickness(0, 0, 0, 8) };
        _search.TextChanged += (_, _) => Refresh();
        _search.PreviewKeyDown += OnSearchKey;

        _list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = RowTemplate(),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.SetResourceReference(ForegroundProperty, "Text");
        _list.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && ItemUnder(e.OriginalSource) is { } row) Choose(row);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _list.SelectedItem is CredentialRow row)
            {
                Choose(row);
                e.Handled = true;
            }
        };

        var none = new Button { Style = Res<Style>("LinkButton"), Content = L.T("Nenhuma — pedir senha ao conectar"), HorizontalAlignment = HorizontalAlignment.Left };
        none.Click += (_, _) =>
        {
            NoneChosen = true;
            DialogResult = true;
        };
        var create = new Button { Style = Res<Style>("DialogButton"), Content = L.T("Nova credencial…") };
        create.Click += (_, _) =>
        {
            CreateRequested = true;
            DialogResult = true;
        };
        var cancel = new Button { Style = Res<Style>("DialogButton"), Content = L.T("Cancelar"), IsCancel = true };

        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        DockPanel.SetDock(create, Dock.Left);
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(create);
        buttons.Children.Add(cancel);

        var root = new DockPanel { Margin = new Thickness(16, 12, 16, 14) };
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(none, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(_search);
        root.Children.Add(none);
        root.Children.Add(buttons);
        root.Children.Add(_list);
        Content = root;

        Refresh();
        Loaded += (_, _) =>
        {
            _search.Focus();
            if (_list.SelectedItem is { } selected) _list.ScrollIntoView(selected);
        };
    }

    private void Refresh()
    {
        var rows = CredentialTree.Build(_credentials, c => c.Username ?? "", _collapsed, _search.Text, folderOrder: _folderOrder);
        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(r => !r.IsFolder && r.Key == _currentId)
                             ?? (_search.Text.Trim().Length > 0 ? rows.FirstOrDefault(r => !r.IsFolder) : null);
    }

    private void Choose(CredentialRow row)
    {
        if (row.IsFolder)
        {
            if (!_collapsed.Add(row.Key)) _collapsed.Remove(row.Key);
            Refresh();
            return;
        }
        ChosenId = row.Key;
        DialogResult = true;
    }

    /// <summary>Arrows move through the list and Enter takes the highlighted credential, without leaving the search box.</summary>
    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (_list.ItemsSource is not List<CredentialRow> rows || rows.Count == 0) return;
        var index = _list.SelectedIndex;
        switch (e.Key)
        {
            case Key.Down:
                _list.SelectedIndex = Math.Min(index + 1, rows.Count - 1);
                break;
            case Key.Up:
                _list.SelectedIndex = Math.Max(index - 1, 0);
                break;
            case Key.Enter when _list.SelectedItem is CredentialRow row:
                Choose(row);
                break;
            default:
                return;
        }
        if (_list.SelectedItem is { } item) _list.ScrollIntoView(item);
        e.Handled = true;
    }

    private CredentialRow? ItemUnder(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ListBoxItem item) return item.DataContext as CredentialRow;
        return null;
    }

    /// <summary>Same look as the vault panel: indent, chevron, icon, name with the user below, count on folders.</summary>
    private static DataTemplate RowTemplate()
    {
        var icon = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        var panel = new FrameworkElementFactory(typeof(DockPanel));
        panel.SetBinding(MarginProperty, new System.Windows.Data.Binding(nameof(CredentialRow.Indent)));

        var chevron = new FrameworkElementFactory(typeof(TextBlock));
        chevron.SetValue(DockPanel.DockProperty, Dock.Left);
        chevron.SetValue(TextBlock.FontFamilyProperty, icon);
        chevron.SetValue(TextBlock.FontSizeProperty, 9.0);
        chevron.SetValue(WidthProperty, 12.0);
        chevron.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        chevron.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CredentialRow.Chevron)));
        panel.AppendChild(chevron);

        var glyph = new FrameworkElementFactory(typeof(TextBlock));
        glyph.SetValue(DockPanel.DockProperty, Dock.Left);
        glyph.SetValue(TextBlock.FontFamilyProperty, icon);
        glyph.SetValue(MarginProperty, new Thickness(2, 0, 10, 0));
        glyph.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        glyph.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CredentialRow.Glyph)));
        panel.AppendChild(glyph);

        var count = new FrameworkElementFactory(typeof(TextBlock));
        count.SetValue(DockPanel.DockProperty, Dock.Right);
        count.SetValue(TextBlock.FontSizeProperty, 11.0);
        count.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        count.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        count.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CredentialRow.CountText)));
        panel.AppendChild(count);

        var texts = new FrameworkElementFactory(typeof(StackPanel));
        texts.SetValue(MarginProperty, new Thickness(0, 3, 0, 3));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CredentialRow.Name)));
        texts.AppendChild(name);
        var detail = new FrameworkElementFactory(typeof(TextBlock));
        detail.SetValue(TextBlock.FontSizeProperty, 11.0);
        detail.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        detail.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CredentialRow.Detail)));
        detail.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(CredentialRow.DetailVisibility)));
        texts.AppendChild(detail);
        panel.AppendChild(texts);

        return new DataTemplate { VisualTree = panel };
    }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);
}
