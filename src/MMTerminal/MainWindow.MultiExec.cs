using System.Windows;
using System.Windows.Threading;
using MMTerminal.Models;

namespace MMTerminal;

/// <summary>
/// MultiExec: every panel lays its tabs out as a grid, and what is typed in a synced tile goes to the synced tiles
/// of every synced panel — so 3 panels of 12 on 3 monitors (or 10 panels, one visible) take the same command.
/// A panel switched to "isolated" becomes a group of its own.
/// </summary>
public partial class MainWindow
{
    private bool _multiExec;

    private void MultiExec_Click(object sender, RoutedEventArgs e) => SetMultiExec(MultiExecButton.IsChecked == true);

    private void SetMultiExec(bool on)
    {
        _multiExec = on;
        MultiExecButton.IsChecked = on;
        PasteAllButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        foreach (var panel in Panels) panel.View.Layout(on);
        UpdateMultiExecLabel();
        if (ActiveTab is { } active)
            Dispatcher.BeginInvoke(active.View.FocusTerminal, DispatcherPriority.Background);
    }

    /// <summary>Terminals that receive what is typed in a synced tile of <paramref name="panel"/>.</summary>
    private IEnumerable<TabModel> MirrorTargets(PanelModel panel)
    {
        var panels = panel.Synced
            ? Panels.Where(p => p.IsText && p.Synced)
            : [panel];
        return panels.SelectMany(p => p.Tabs).Where(t => t.Synced && t.View.SupportsTextInput);
    }

    /// <summary>Keystrokes typed in <paramref name="source"/>: mirrored while MultiExec is on and the tile is synced.</summary>
    private void RouteInput(TabModel source, string data)
    {
        if (!_multiExec || !source.Synced || source.Panel is not { } panel)
        {
            source.View.SendInput(data);
            return;
        }
        foreach (var tab in MirrorTargets(panel)) tab.View.SendInput(data);
    }

    private void PasteAll_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (System.Runtime.InteropServices.COMException) { return; }
        if (text.Length == 0) return;

        // Same group as typing in the active panel. Each terminal pastes on its own, so nothing is mirrored twice.
        var panel = _activePanel is { IsText: true } p ? p : Panels.FirstOrDefault(x => x.IsText);
        if (panel is null) return;
        foreach (var tab in MirrorTargets(panel)) tab.View.PasteLocal(text);
        ActiveTab?.View.FocusTerminal();
    }

    private void UpdateMultiExecLabel()
    {
        var terminals = Tabs.Count(t => t.View.SupportsTextInput);
        var synced = Panels.Where(p => p.IsText && p.Synced).SelectMany(p => p.Tabs).Count(t => t.Synced);
        MultiExecLabel.Text = _multiExec ? $"MultiExec · {synced}/{terminals}" : "MultiExec";
    }
}
