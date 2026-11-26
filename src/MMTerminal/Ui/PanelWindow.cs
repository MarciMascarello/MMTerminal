using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Native;

namespace MMTerminal.Ui;

/// <summary>
/// A detached panel: its own window, so it can go to another monitor and full screen (F11).
/// Closing it gives the panel back to the main window; the sessions keep running.
/// </summary>
public sealed class PanelWindow : Window
{
    private readonly PanelModel _panel;

    /// <summary>Set by the main window when the app itself is closing, so the panel is not docked back.</summary>
    public bool AppExiting { get; set; }

    public PanelWindow(PanelModel panel, double opacity)
    {
        _panel = panel;
        Icon = Application.Current.MainWindow?.Icon;
        Width = 1000;
        Height = 680;
        MinWidth = 420;
        MinHeight = 260;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        UpdateTitle();
        panel.PropertyChanged += OnPanelChanged;
        SourceInitialized += (_, _) =>
        {
            ThemeManager.ApplyChrome(this);
            WindowEffects.SetOpacity(this, opacity);
        };
    }

    public bool IsFullScreen => WindowStyle == WindowStyle.None;

    /// <summary>Where the window is — or, in full screen, where it was before (what to save for next time).</summary>
    public string? Placement => IsFullScreen ? _placementBeforeFullScreen : WindowPlacement.Capture(this);

    private string? _placementBeforeFullScreen;

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PanelModel.Name) or nameof(PanelModel.Count)) UpdateTitle();
    }

    private void UpdateTitle() => Title = $"Mᴹ Terminal — {_panel.Name} ({_panel.Count})";

    /// <summary>F11: no borders, no title bar, the whole monitor it is on; F11 again puts it back exactly.</summary>
    public void ToggleFullScreen()
    {
        if (IsFullScreen)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            if (WindowPlacement.Restore(this, _placementBeforeFullScreen) == true) WindowState = WindowState.Maximized;
        }
        else
        {
            _placementBeforeFullScreen = WindowPlacement.Capture(this);
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            // Sized by hand to the monitor: covers the taskbar too, and stays right on monitors with other scales.
            WindowPlacement.CoverMonitor(this);
        }
        _panel.View.SetFullScreenGlyph(IsFullScreen);
    }

    /// <summary>Keys pressed while focus is outside the terminals (the tab strip) still reach the shortcuts.</summary>
    public event Action<KeyEventArgs>? ShortcutKey;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }
        ShortcutKey?.Invoke(e);
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _panel.PropertyChanged -= OnPanelChanged;
        base.OnClosed(e);
    }
}
