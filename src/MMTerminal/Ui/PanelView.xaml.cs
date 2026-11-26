using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MMTerminal.Core;
using MMTerminal.Models;

namespace MMTerminal.Ui;

/// <summary>
/// One panel on screen: its tab strip and its terminals. The same instance moves between the main window
/// and a detached <see cref="PanelWindow"/>; the terminals inside it are never recreated.
/// </summary>
public partial class PanelView : UserControl
{
    public PanelView(PanelModel panel)
    {
        Panel = panel;
        panel.View = this;
        DataContext = panel;
        InitializeComponent();
        panel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PanelModel.Synced) or nameof(PanelModel.Window)) UpdateButtons();
        };
        UpdateButtons();
    }

    public PanelModel Panel { get; }

    // Requests handled by the main window, which owns every panel.
    public event Action<TabModel, MouseButtonEventArgs, FrameworkElement>? TabMouseDown;
    public event Action<TabModel>? CloseTabRequested;
    public event Action? SelectionChangedByUser;
    public event Action? SyncToggled;
    public event Action? DetachToggled;
    public event Action? FullScreenToggled;

    /// <summary>A tab was dragged within the strip: move it to this index (counted before it is taken out).</summary>
    public event Action<TabModel, int>? TabDropped;

    private bool _multiExec;

    /// <summary>Grid shape for n terminals: equal cells only, never a stretched one; at most 4 × 3.</summary>
    public static (int Cols, int Rows) GridFor(int count) => count switch
    {
        <= 1 => (1, 1),
        2 => (2, 1),
        <= 4 => (2, 2),
        <= 6 => (3, 2),
        <= 9 => (3, 3),
        _ => (4, 3),
    };

    /// <summary>Tab mode: only the selected terminal. MultiExec: every terminal in an equal-cell grid.</summary>
    public void Layout(bool multiExec)
    {
        _multiExec = multiExec;
        var host = FrameHost;
        host.RowDefinitions.Clear();
        host.ColumnDefinitions.Clear();
        var tabs = Panel.Tabs;
        var active = Panel.SelectedTab;
        EmptyText.Visibility = tabs.Count == 0 && ShowEmptyText ? Visibility.Visible : Visibility.Collapsed;

        if (!multiExec)
        {
            foreach (var tab in tabs)
            {
                Place(tab.Frame, 0, 0);
                tab.Frame.Tiled = false;
                tab.Frame.IsActive = false;
                var shown = ReferenceEquals(tab, active);
                // Remote desktops behind the selected tab are parked, never hidden (see TileFrame.Parked).
                tab.Frame.Parked = !shown && !tab.View.SupportsTextInput;
                tab.Frame.Visibility = shown || tab.Frame.Parked ? Visibility.Visible : Visibility.Collapsed;
            }
            UpdateButtons();
            return;
        }

        var (cols, rows) = GridFor(tabs.Count);
        for (var r = 0; r < rows; r++) host.RowDefinitions.Add(new RowDefinition());
        for (var c = 0; c < cols; c++) host.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < tabs.Count; i++)
        {
            var tab = tabs[i];
            Place(tab.Frame, i / cols, i % cols);
            tab.Frame.Tiled = true;
            tab.Frame.Parked = false;
            tab.Frame.IsActive = ReferenceEquals(tab, active);
            tab.Frame.Visibility = Visibility.Visible;
        }
        UpdateButtons();
    }

    /// <summary>
    /// Shown in the main window, or not. A panel with remote desktops is parked out of the window rather than
    /// collapsed, for the same reason as a parked tab (<see cref="TileFrame.Parked"/>).
    /// </summary>
    public void SetShown(bool shown)
    {
        var park = !shown && Panel.Tabs.Any(t => !t.View.SupportsTextInput);
        Visibility = shown || park ? Visibility.Visible : Visibility.Collapsed;
        IsHitTestVisible = !park;
        Margin = park ? new Thickness(-TileFrame.ParkOffset, 0, TileFrame.ParkOffset, 0) : new Thickness(0);
    }

    /// <summary>The "empty panel" hint (the main window shows its own welcome screen when nothing is open).</summary>
    public bool ShowEmptyText { get; set; } = true;

    private static void Place(UIElement frame, int row, int col)
    {
        Grid.SetRow(frame, row);
        Grid.SetColumn(frame, col);
        Grid.SetColumnSpan(frame, 1);
    }

    public void AddFrame(TabModel tab)
    {
        if (tab.Frame.Parent is System.Windows.Controls.Panel old) old.Children.Remove(tab.Frame);
        FrameHost.Children.Add(tab.Frame);
    }

    public void RemoveFrame(TabModel tab) => FrameHost.Children.Remove(tab.Frame);

    public void ScrollToSelected()
    {
        if (Panel.SelectedTab is { } tab) TabStrip.ScrollIntoView(tab);
    }

    private void UpdateButtons()
    {
        // Syncing between panels only means something for terminals, while MultiExec is on.
        SyncButton.Visibility = Panel.IsText && _multiExec ? Visibility.Visible : Visibility.Collapsed;
        SyncButton.Content = Panel.Synced ? L.T("⇄ painel sincronizado") : L.T("painel isolado");
        SyncButton.SetResourceReference(ForegroundProperty, Panel.Synced ? "Accent" : "Muted");
        SyncButton.ToolTip = Panel.Synced
            ? L.T("MultiExec: este painel recebe o que é digitado nos outros painéis sincronizados. Clique para isolar o painel.")
            : L.T("MultiExec: o que é digitado aqui fica só neste painel. Clique para sincronizar com os outros painéis.");

        DetachButton.Content = Panel.IsDetached ? "" : "";
        DetachButton.ToolTip = Panel.IsDetached
            ? L.T("Devolver o painel para a janela principal")
            : L.T("Destacar o painel numa janela própria (outro monitor, tela cheia)");
        FullScreenButton.Visibility = Panel.IsDetached ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetFullScreenGlyph(bool fullScreen)
    {
        FullScreenButton.Content = fullScreen ? "" : "";
        FullScreenButton.ToolTip = fullScreen ? L.T("Sair da tela cheia (F11)") : L.T("Tela cheia (F11)");
    }

    private void TabStrip_SelectionChanged(object sender, SelectionChangedEventArgs e) => SelectionChangedByUser?.Invoke();

    private void TabItem_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TabModel tab) return;
        _dragTab = e.ChangedButton == MouseButton.Left && !IsInsideButton(e.OriginalSource as DependencyObject) ? tab : null;
        _dragStart = e.GetPosition(TabStrip);
        TabMouseDown?.Invoke(tab, e, (FrameworkElement)sender);
    }

    // ---- Reordering tabs by dragging them along the strip ----

    private TabModel? _dragTab;
    private Point _dragStart;
    private InsertionAdorner? _dropHint;

    private void TabItem_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragTab is not { } tab || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(TabStrip) - _dragStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragTab = null;
        if (Panel.Tabs.Count < 2) return;
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(TabModel), tab), DragDropEffects.Move);
        }
        finally
        {
            ClearDropHint();
        }
    }

    private void TabStrip_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DraggedTab(e) is null || DropTarget(e) is not { } target)
        {
            e.Effects = DragDropEffects.None;
            ClearDropHint();
            return;
        }
        var (_, item, after) = target;
        e.Effects = DragDropEffects.Move;
        if (_dropHint?.AdornedElement != item)
        {
            ClearDropHint();
            if (AdornerLayer.GetAdornerLayer(item) is { } layer)
            {
                _dropHint = new InsertionAdorner(item, (Brush)FindResource("Accent"));
                layer.Add(_dropHint);
            }
        }
        _dropHint?.SetMode(after ? InsertionAdorner.Mode.Right : InsertionAdorner.Mode.Left);
    }

    private void TabStrip_DragLeave(object sender, DragEventArgs e) => ClearDropHint();

    private void TabStrip_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ClearDropHint();
        if (DraggedTab(e) is { } tab && DropTarget(e) is { } target) TabDropped?.Invoke(tab, target.Index);
    }

    /// <summary>Only a tab of this very panel can be dropped here.</summary>
    private TabModel? DraggedTab(DragEventArgs e) =>
        e.Data.GetData(typeof(TabModel)) is TabModel tab && Panel.Tabs.Contains(tab) ? tab : null;

    /// <summary>
    /// Where the pointer is: the insertion index, the tab to draw the hint on, and whether the hint goes on its
    /// right edge (past the middle of the last tab) instead of its left one.
    /// </summary>
    private (int Index, ListBoxItem Item, bool After)? DropTarget(DragEventArgs e)
    {
        ListBoxItem? last = null;
        for (var i = 0; i < Panel.Tabs.Count; i++)
        {
            if (TabStrip.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item) continue;
            last = item;
            if (e.GetPosition(item).X < item.ActualWidth / 2) return (i, item, false);
        }
        return last is null ? null : (Panel.Tabs.Count, last, true);
    }

    private void ClearDropHint()
    {
        if (_dropHint is null) return;
        AdornerLayer.GetAdornerLayer(_dropHint.AdornedElement)?.Remove(_dropHint);
        _dropHint = null;
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TabModel tab) CloseTabRequested?.Invoke(tab);
    }

    private void Sync_Click(object sender, RoutedEventArgs e) => SyncToggled?.Invoke();
    private void Detach_Click(object sender, RoutedEventArgs e) => DetachToggled?.Invoke();
    private void FullScreen_Click(object sender, RoutedEventArgs e) => FullScreenToggled?.Invoke();

    /// <summary>True when the click landed on a button inside the tab (the close ✕), which handles itself.</summary>
    public static bool IsInsideButton(DependencyObject? element)
    {
        for (; element is not null and not ListBoxItem; element = element is Visual
                 ? VisualTreeHelper.GetParent(element)
                 : LogicalTreeHelper.GetParent(element))
            if (element is Button) return true;
        return false;
    }
}
