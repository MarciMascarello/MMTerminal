using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MMTerminal.Core;
using MMTerminal.Models;

namespace MMTerminal.Ui;

/// <summary>
/// Permanent container of one tab's terminal. In MultiExec it shows a header and becomes a tile;
/// the terminal itself never changes parent (re-parenting a WebView2 destroys it).
/// </summary>
public sealed class TileFrame : Border
{
    private readonly TabModel _tab;
    private readonly Border _header;
    private readonly Button _syncButton;
    private bool _tiled;
    private bool _parked;

    /// <summary>How far off to the left a parked element is moved: well outside any window, far below 32767.</summary>
    public const double ParkOffset = 20000;

    public TileFrame(TabModel tab)
    {
        _tab = tab;

        var badge = new ContentControl
        {
            Content = tab,
            ContentTemplate = (DataTemplate)Application.Current.FindResource("BadgeTemplate"),
            Margin = new Thickness(0, 0, 8, 0),
            Focusable = false,
        };
        var title = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(TabModel.Title)) { Source = tab });

        _syncButton = new Button
        {
            Style = (Style)Application.Current.FindResource("ChipButton"),
            ToolTip = L.T("Clique para incluir/excluir este terminal da digitação simultânea"),
        };
        _syncButton.Click += (_, _) =>
        {
            _tab.Synced = !_tab.Synced;
            UpdateLook();
        };
        // Remote desktops never take part in mirrored typing.
        if (!tab.View.SupportsTextInput) _syncButton.Visibility = Visibility.Collapsed;

        var headerContent = new DockPanel();
        DockPanel.SetDock(_syncButton, Dock.Right);
        headerContent.Children.Add(_syncButton);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(badge);
        left.Children.Add(title);
        headerContent.Children.Add(left);

        _header = new Border
        {
            Height = 28,
            Padding = new Thickness(8, 0, 6, 0),
            Child = headerContent,
            Visibility = Visibility.Collapsed,
        };
        _header.SetResourceReference(Border.BackgroundProperty, "Bg");
        _header.MouseLeftButtonDown += (_, _) => _tab.View.FocusTerminal();

        var layout = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        layout.Children.Add(_header);
        layout.Children.Add((UIElement)tab.View);
        Child = layout;

        UpdateLook();
    }

    private bool _isActive;

    /// <summary>The tile the user is typing in (highlighted border).</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            UpdateLook();
        }
    }

    /// <summary>Tile look (header + border) for MultiExec; plain for the tab view.</summary>
    public bool Tiled
    {
        get => _tiled;
        set
        {
            _tiled = value;
            _header.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            BorderThickness = value ? new Thickness(1) : new Thickness(0);
            ApplyMargin();
            UpdateLook();
        }
    }

    /// <summary>
    /// A remote desktop behind another tab: kept visible at its size but moved out of the window, instead of being
    /// collapsed. Collapsing hides the ActiveX (OLE "hide" verb), which the RDP control does not take well — a file
    /// copy over a shared drive stalls and the connection can drop; mstsc never hides it either.
    /// </summary>
    public bool Parked
    {
        get => _parked;
        set
        {
            _parked = value;
            IsHitTestVisible = !value;
            ApplyMargin();
        }
    }

    private void ApplyMargin()
    {
        var m = _tiled ? 2 : 0;
        Margin = _parked ? new Thickness(m - ParkOffset, m, m + ParkOffset, m) : new Thickness(m);
    }

    private void UpdateLook()
    {
        var synced = _tab.Synced;
        // Resource references (not copies), so a theme change recolors the tile live.
        SetResourceReference(BorderBrushProperty, _isActive ? "Accent" : "Border");
        _syncButton.Content = synced ? L.T("⇄ sincronizado") : L.T("isolado");
        _syncButton.SetResourceReference(Control.ForegroundProperty, synced ? "Accent" : "Muted");
        _header.Opacity = synced ? 1 : 0.75;
    }
}
