using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Native;
using MMTerminal.Ui;

namespace MMTerminal;

/// <summary>
/// Panels: tabs are grouped in panels of up to 12 (chips in the toolbar, after MultiExec). A panel shows one tab,
/// or all of them as an equal-cell grid in MultiExec, and can be detached to its own window — another monitor,
/// full screen. Each kind of connection has panels of its own: SHELL, SSH, RDP. There are none until something is
/// opened; opening past 12 creates the next panel by itself, and a panel whose last tab closes goes away.
/// </summary>
public partial class MainWindow
{
    public ObservableCollection<PanelModel> Panels { get; } = new();

    /// <summary>Where the user works: keyboard shortcuts, new sessions, the SFTP browser.</summary>
    private PanelModel? _activePanel;

    /// <summary>The docked panel visible in this window.</summary>
    private PanelModel? _shownPanel;

    private long _panelUse;

    private TabModel? ActiveTab => _activePanel?.SelectedTab;

    // ---- Panels ----

    private PanelModel CreatePanel(PanelKind kind, string? name = null)
    {
        var panel = new PanelModel(kind, name ?? NextPanelName(kind));
        var view = new PanelView(panel) { Visibility = Visibility.Collapsed };
        view.TabMouseDown += OnTabMouseDown;
        view.CloseTabRequested += CloseTab;
        view.TabDropped += (tab, index) => ReorderTab(panel, tab, index);
        view.SelectionChangedByUser += () => OnPanelSelectionChanged(panel);
        view.SyncToggled += () =>
        {
            panel.Synced = !panel.Synced;
            UpdateMultiExecLabel();
        };
        view.DetachToggled += () =>
        {
            if (panel.IsDetached) DockPanel(panel);
            else DetachPanel(panel);
        };
        view.FullScreenToggled += () => panel.Window?.ToggleFullScreen();
        PanelArea.Children.Add(view);
        Panels.Add(panel);
        view.Layout(_multiExec);
        return panel;
    }

    private string NextPanelName(PanelKind kind)
    {
        string Name(int n) => kind switch
        {
            PanelKind.Rdp => L.F("RDP {0}", n),
            PanelKind.Ssh => L.F("SSH {0}", n),
            _ => L.F("SHELL {0}", n),
        };
        var i = 1;
        while (Panels.Any(p => p.Name == Name(i))) i++;
        return Name(i);
    }

    /// <summary>Where a new tab of that kind goes: the active panel, else the last used one with room, else a new panel.</summary>
    private PanelModel PanelFor(PanelKind kind)
    {
        if (_activePanel is { } active && active.Kind == kind && !active.IsFull) return active;
        return Panels.Where(p => p.Kind == kind && !p.IsFull).OrderByDescending(p => p.LastUsed).FirstOrDefault()
               ?? CreatePanel(kind);
    }

    /// <summary>Makes a panel the one the user works in; a docked one is shown, a detached one is brought forward.</summary>
    private void ActivatePanel(PanelModel panel, bool bringForward = true)
    {
        var changed = !ReferenceEquals(_activePanel, panel);
        _activePanel = panel;
        panel.LastUsed = ++_panelUse;
        foreach (var p in Panels) p.IsActive = ReferenceEquals(p, panel);
        if (!panel.IsDetached) ShowDocked(panel);
        else if (bringForward)
        {
            if (panel.Window!.WindowState == WindowState.Minimized) panel.Window.WindowState = WindowState.Normal;
            panel.Window.Activate();
        }
        if (changed && SftpPanel.Visibility == Visibility.Visible && _settings.SidebarVisible) RefreshSftpPanel();
        UpdateEmptyHint();
    }

    /// <summary>Shows that docked panel in the main window; null = none (the welcome screen).</summary>
    private void ShowDocked(PanelModel? panel)
    {
        _shownPanel = panel;
        foreach (var p in Panels.Where(p => !p.IsDetached))
            p.View.SetShown(ReferenceEquals(p, panel));
        UpdateEmptyHint();
    }

    private void OnPanelSelectionChanged(PanelModel panel)
    {
        panel.View.Layout(_multiExec);
        panel.View.ScrollToSelected();
        if (!ReferenceEquals(panel, _activePanel)) return;
        if (SftpPanel.Visibility == Visibility.Visible && _settings.SidebarVisible) RefreshSftpPanel();
        FocusSelected(panel);
    }

    /// <summary>
    /// Puts the keyboard in the panel's selected terminal. Deferred so the click or key that got here finishes first.
    /// A selection change only does this for the active panel, so a tab landing in a new panel, a moved tab or a panel
    /// that went away needs it explicitly — otherwise the keyboard stays on a hidden (or disposed) terminal.
    /// </summary>
    private void FocusSelected(PanelModel panel)
    {
        if (panel.SelectedTab is { } tab) Dispatcher.BeginInvoke(tab.View.FocusTerminal, DispatcherPriority.Background);
    }

    private void RemovePanel(PanelModel panel)
    {
        if (panel.Window is { } window)
        {
            panel.Window = null;
            window.AppExiting = true;
            window.Content = null;
            window.Close();
        }
        Panels.Remove(panel);
        PanelArea.Children.Remove(panel.View);
        if (ReferenceEquals(_activePanel, panel) || ReferenceEquals(_shownPanel, panel))
        {
            _activePanel = null;
            _shownPanel = null;
            var next = Panels.Where(p => !p.IsDetached).OrderByDescending(p => p.LastUsed).FirstOrDefault()
                       ?? Panels.OrderByDescending(p => p.LastUsed).FirstOrDefault();
            if (next is null)
            {
                ShowDocked(null);
                return;
            }
            ActivatePanel(next, bringForward: false);
            if (next.IsDetached) ShowLatestDocked();
            else FocusSelected(next);
        }
        UpdateEmptyHint();
    }

    /// <summary>An emptied panel goes away (a detached one keeps its window until it is closed or docked).</summary>
    private void RemoveIfEmpty(PanelModel panel)
    {
        if (panel.Tabs.Count > 0 || panel.IsDetached) return;
        RemovePanel(panel);
    }

    /// <summary>After the shown panel left the main window: show the latest docked one, or the welcome screen.</summary>
    private void ShowLatestDocked()
    {
        if (_shownPanel is { IsDetached: false } && Panels.Contains(_shownPanel)) return;
        ShowDocked(Panels.Where(p => !p.IsDetached).OrderByDescending(p => p.LastUsed).FirstOrDefault());
    }

    // ---- Detach / dock ----

    /// <param name="placement">Where the window was last time (<see cref="WindowPlacement"/>); null = next to this one.</param>
    private void DetachPanel(PanelModel panel, string? placement = null, bool fullScreen = false)
    {
        if (panel.IsDetached) return;
        var window = new PanelWindow(panel, _settings.Opacity);
        PanelArea.Children.Remove(panel.View);
        panel.View.SetShown(true);
        window.Content = panel.View;
        panel.Window = window;

        // Next to the main window, easy to drag to another monitor — unless it has a place from last time.
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Left + 60;
        window.Top = Top + 60;
        window.Width = Math.Max(window.MinWidth, ActualWidth - 120);
        window.Height = Math.Max(window.MinHeight, ActualHeight - 120);
        var maximize = false;
        window.SourceInitialized += (_, _) => maximize = WindowPlacement.Restore(window, placement) == true && !fullScreen;
        // Once on its monitor (after the first render), place it again: arriving on a monitor with another
        // scale makes WPF resize it.
        window.ContentRendered += (_, _) =>
        {
            if (placement is null) return;
            if (!window.IsFullScreen) WindowPlacement.Restore(window, placement);
            if (maximize) window.WindowState = WindowState.Maximized;
        };

        window.ShortcutKey += e => HandleShortcutKey(e, panel);
        // Closing the window gives the panel back to the main window; the sessions keep running.
        window.Closed += (_, _) =>
        {
            if (!window.AppExiting && ReferenceEquals(panel.Window, window)) DockPanel(panel);
        };
        window.Show();
        if (fullScreen) window.ToggleFullScreen();

        ShowLatestDocked();
        ActivatePanel(panel);
    }

    private void DockPanel(PanelModel panel)
    {
        if (panel.Window is not { } window) return;
        panel.Window = null;
        window.Content = null;
        if (window.IsVisible) window.Close();
        panel.View.SetFullScreenGlyph(false);
        PanelArea.Children.Add(panel.View);
        ActivatePanel(panel);
        panel.View.Layout(_multiExec);
    }

    // ---- Tabs in panels ----

    private void AddTab(TabModel tab, PanelModel? into = null)
    {
        var panel = into ?? PanelFor(KindFor(tab));
        tab.View.TitleChanged += title => tab.ToolTip = title;
        tab.View.ShortcutInvoked += command => RunShortcut(command, tab.Panel);
        // Zoom applies to that tab; new tabs start at the last size used.
        tab.View.FontSizeChanged += size => _settings.FontSize = size;
        tab.View.InputHandler = data =>
        {
            // Typing is the user picking this connection too (e.g. after Alt+Tab back to its window).
            UserPicked(tab);
            RouteInput(tab, data);
            NoteSshInput(tab, data);
        };
        // Typing in a terminal makes its panel the active one. In tab mode a hidden terminal can report focus
        // while being swapped out, so only the visible tab counts there.
        tab.View.Focused += () => UserPicked(tab);
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TabModel.Synced)) UpdateMultiExecLabel();
        };

        tab.Panel = panel;
        panel.View.AddFrame(tab);
        panel.Tabs.Add(tab);
        Tabs.Add(tab);
        panel.SelectedTab = tab;
        panel.View.Layout(_multiExec);
        ActivatePanel(panel, bringForward: false);
        FocusSelected(panel);
        UpdateMultiExecLabel();
    }

    private static PanelKind KindFor(TabModel tab) =>
        !tab.View.SupportsTextInput ? PanelKind.Rdp : tab.Source is Sessions.SessionInfo ? PanelKind.Ssh : PanelKind.Shell;

    private static readonly TimeSpan RdpLogOffTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Remote desktops being signed out; their tab closes when the server ends the session.</summary>
    private readonly HashSet<TabModel> _signingOut = new();

    /// <summary>
    /// Closes a tab. A connected remote desktop is signed out first (the X means "leave", not "leave it running"),
    /// then closed; if the server does not end the session in time it is just disconnected, as before.
    /// </summary>
    /// <summary>
    /// The user clicked or typed in this connection: it becomes the one in focus — its panel active, and the SFTP
    /// browser on it — whatever window or panel it is in. Only real clicks/keys count, never a window regaining focus.
    /// </summary>
    private void UserPicked(TabModel tab)
    {
        if (tab.Panel is not { } p) return;
        // In tab mode only the visible tab can be clicked; in MultiExec a click on a tile selects it.
        if (!ReferenceEquals(p.SelectedTab, tab))
        {
            if (!_multiExec) return;
            p.SelectedTab = tab;
        }
        if (!ReferenceEquals(_activePanel, p)) ActivatePanel(p, bringForward: false);
    }

    private void CloseTab(TabModel tab)
    {
        if (tab.View is Rdp.RdpView { IsConnected: true } rdp)
        {
            if (_signingOut.Add(tab)) _ = SignOutThenRemoveAsync(tab, rdp);
            return;
        }
        RemoveTab(tab);
    }

    /// <summary>
    /// Leaves a remote desktop running (a sync, a long job): disconnects without signing out, like mstsc's X.
    /// The X of the tab keeps signing out; this is the deliberate exception, so it asks first.
    /// </summary>
    private void CloseWithoutLogOff(TabModel tab)
    {
        if (!Dialogs.Confirm((tab.Panel?.View is { } view ? Window.GetWindow(view) : null) ?? this, L.T("Fechar sem log-off"),
                L.F("Desconectar de \"{0}\" sem sair da sessão?\n\nOs programas continuam rodando no servidor e a sessão fica aberta até você voltar a ela ou ela ser encerrada lá.", tab.Title),
                L.T("Desconectar")))
            return;
        if (_signingOut.Contains(tab)) return;
        Log.Info($"RDP {tab.ToolTip}: fechado sem log-off");
        RemoveTab(tab);
    }

    private async Task SignOutThenRemoveAsync(TabModel tab, Rdp.RdpView rdp)
    {
        tab.Title = L.F("Saindo de {0}…", tab.Title);
        await rdp.LogOffAsync(RdpLogOffTimeout);
        _signingOut.Remove(tab);
        RemoveTab(tab);
    }

    private void RemoveTab(TabModel tab)
    {
        if (tab.Panel is not { } panel) return;
        var index = panel.Tabs.IndexOf(tab);
        if (index < 0) return;
        var wasSelected = ReferenceEquals(panel.SelectedTab, tab);
        Log.Info($"Aba fechada: {tab.Title}");

        panel.Tabs.RemoveAt(index);
        Tabs.Remove(tab);
        panel.View.RemoveFrame(tab);
        tab.Panel = null;
        tab.View.Dispose();
        tab.Sftp?.Dispose();

        if (wasSelected && panel.Tabs.Count > 0) panel.SelectedTab = panel.Tabs[Math.Min(index, panel.Tabs.Count - 1)];
        panel.View.Layout(_multiExec);
        RemoveIfEmpty(panel);
        UpdateEmptyHint();
        UpdateMultiExecLabel();
    }

    /// <summary>
    /// A tab dragged to another place in its panel's strip. <paramref name="index"/> counts the tab itself, as the
    /// strip showed it; the MultiExec grid follows the new order, and so does the next restore.
    /// </summary>
    private void ReorderTab(PanelModel panel, TabModel tab, int index)
    {
        var from = panel.Tabs.IndexOf(tab);
        if (from < 0) return;
        var to = Math.Clamp(index > from ? index - 1 : index, 0, panel.Tabs.Count - 1);
        if (to == from) return;
        panel.Tabs.Move(from, to);
        panel.SelectedTab = tab;
        panel.View.Layout(_multiExec);
        FocusSelected(panel);
    }

    /// <summary>Moves a tab (its live terminal or desktop) to another panel of the same kind.</summary>
    private void MoveTab(TabModel tab, PanelModel target)
    {
        if (tab.Panel is not { } from || ReferenceEquals(from, target) || target.IsFull) return;
        var index = from.Tabs.IndexOf(tab);
        var wasSelected = ReferenceEquals(from.SelectedTab, tab);
        from.Tabs.Remove(tab);
        from.View.RemoveFrame(tab);
        if (wasSelected && from.Tabs.Count > 0) from.SelectedTab = from.Tabs[Math.Min(index, from.Tabs.Count - 1)];

        tab.Panel = target;
        target.View.AddFrame(tab);
        target.Tabs.Add(tab);
        target.SelectedTab = tab;
        from.View.Layout(_multiExec);
        target.View.Layout(_multiExec);
        ActivatePanel(target);
        FocusSelected(target);
        RemoveIfEmpty(from);
        UpdateMultiExecLabel();
    }

    private void OnTabMouseDown(TabModel tab, MouseButtonEventArgs e, FrameworkElement element)
    {
        switch (e.ChangedButton)
        {
            // Tabs are not focusable (the terminal keeps the keyboard), and a ListBoxItem only selects
            // itself on click when it can take focus — so selection is done here.
            case MouseButton.Left when !PanelView.IsInsideButton(e.OriginalSource as DependencyObject):
                if (tab.Panel is { } p)
                {
                    p.SelectedTab = tab;
                    if (!ReferenceEquals(_activePanel, p)) ActivatePanel(p, bringForward: false);
                }
                break;
            case MouseButton.Middle:
                CloseTab(tab);
                e.Handled = true;
                break;
            case MouseButton.Right:
                ShowTabMenu(tab, element);
                e.Handled = true;
                break;
        }
    }

    // Built in code: a ContextMenu with Click handlers inside a XAML Style breaks the window's named-element wiring.
    private void ShowTabMenu(TabModel tab, FrameworkElement target)
    {
        var panel = tab.Panel!;
        var menu = new ContextMenu { PlacementTarget = target };
        if (tab.View is Rdp.RdpView { IsConnected: true } remote && !_signingOut.Contains(tab))
        {
            menu.Items.Add(MenuEntry(L.T("Enviar Ctrl+Alt+Del"), remote.SendCtrlAltDel, "", "Ctrl+Alt+End"));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(MenuEntry(L.T("Duplicar"), () => Open(tab.Source), ""));
        menu.Items.Add(new Separator());
        foreach (var other in Panels.Where(p => p.Kind == panel.Kind && !ReferenceEquals(p, panel)))
        {
            var item = MenuEntry(other.IsFull ? L.F("Mover para {0} (cheio)", other.Name) : L.F("Mover para {0}", other.Name),
                () => MoveTab(tab, other), "");
            item.IsEnabled = !other.IsFull;
            menu.Items.Add(item);
        }
        if (panel.Tabs.Count > 1)
            menu.Items.Add(MenuEntry(L.T("Mover para um painel novo"), () => MoveTab(tab, CreatePanel(panel.Kind)), ""));
        menu.Items.Add(MenuEntry(panel.IsDetached ? L.T("Devolver o painel para a janela principal") : L.T("Destacar este painel"),
            () => { if (panel.IsDetached) DockPanel(panel); else DetachPanel(panel); }, ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("Fechar"), () => CloseTab(tab), "", "Ctrl+Shift+W"));
        if (tab.View is Rdp.RdpView { IsConnected: true } && !_signingOut.Contains(tab))
            menu.Items.Add(MenuEntry(L.T("Fechar sem log-off…"), () => CloseWithoutLogOff(tab), ""));
        menu.Items.Add(MenuEntry(L.T("Fechar as outras"), () =>
        {
            foreach (var other in panel.Tabs.Where(t => !ReferenceEquals(t, tab)).ToList()) CloseTab(other);
            panel.SelectedTab = tab;
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("Realce de sintaxe (todas as abas)"), ToggleHighlighting,
            _settings.Highlighting ? "" : null));
        menu.IsOpen = true;
    }

    // ---- Panel chips (toolbar) ----

    private void PanelChip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PanelModel panel) return;
        if (e.ClickCount == 2) RenamePanel(panel);
        else ActivatePanel(panel);
        FocusSelected(panel);
        e.Handled = true;
    }

    private void PanelChip_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PanelModel panel) return;
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        menu.Items.Add(MenuEntry(L.T("Renomear…"), () => RenamePanel(panel), "", L.T("duplo clique")));
        menu.Items.Add(MenuEntry(panel.IsDetached ? L.T("Devolver para a janela principal") : L.T("Destacar numa janela própria"),
            () => { if (panel.IsDetached) DockPanel(panel); else DetachPanel(panel); }, ""));
        if (panel.IsDetached)
            menu.Items.Add(MenuEntry(L.T("Tela cheia"), () => panel.Window?.ToggleFullScreen(), "", "F11"));
        if (panel.IsText)
            menu.Items.Add(MenuEntry(L.T("Sincronizado no MultiExec"), () =>
            {
                panel.Synced = !panel.Synced;
                UpdateMultiExecLabel();
            }, panel.Synced ? "" : ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(panel.Tabs.Count == 0 ? L.T("Fechar o painel") : L.F("Fechar o painel e as {0} abas", panel.Tabs.Count),
            () => ClosePanel(panel), ""));
        menu.IsOpen = true;
    }

    /// <summary>"+": an empty panel of the chosen kind, e.g. to move tabs into (right click on a tab).</summary>
    private void NewPanel_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(MenuEntry(L.T("Painel SHELL (terminais locais)"), () => ActivatePanel(CreatePanel(PanelKind.Shell)), ""));
        menu.Items.Add(MenuEntry(L.T("Painel SSH"), () => ActivatePanel(CreatePanel(PanelKind.Ssh)), ""));
        menu.Items.Add(MenuEntry(L.T("Painel RDP"), () => ActivatePanel(CreatePanel(PanelKind.Rdp)), ""));
        menu.IsOpen = true;
    }

    private void RenamePanel(PanelModel panel)
    {
        var name = Dialogs.Prompt(this, L.T("Renomear painel"), L.T("Nome do painel:"), panel.Name);
        if (!string.IsNullOrWhiteSpace(name)) panel.Name = name.Trim();
    }

    private void ClosePanel(PanelModel panel)
    {
        if (panel.Tabs.Count > 0 && !Dialogs.Confirm(this, L.T("Fechar o painel"),
                L.F("Fechar o painel \"{0}\" e encerrar as {1} sessões dele?", panel.Name, panel.Tabs.Count), L.T("Fechar"), danger: true))
            return;
        foreach (var tab in panel.Tabs.ToList()) CloseTab(tab);
        if (!Panels.Contains(panel)) return;
        if (panel.IsDetached) DockPanel(panel);
        RemoveIfEmpty(panel);
    }

    // ---- Keeping panels across restarts ----

    /// <summary>Recreates the saved panels (names, kind, sync, window placement); returns them by saved index.</summary>
    private List<PanelModel> RestorePanels()
    {
        var list = new List<PanelModel>();
        foreach (var state in _settings.RestorePanels)
        {
            // "terminal" = before SHELL/SSH were split (v1.3): the SSH panel; shells then find their own.
            var kind = state.Kind switch { "rdp" => PanelKind.Rdp, "shell" => PanelKind.Shell, _ => PanelKind.Ssh };
            var panel = CreatePanel(kind, RenamedDefault(state.Name));
            panel.Synced = state.Synced;
            list.Add(panel);
        }
        return list;
    }

    /// <summary>Panels saved with the old default name ("Painel 2", in any language) come back as "SSH 2".</summary>
    private static string RenamedDefault(string name) =>
        OldDefaultName.Match(name) is { Success: true } m ? L.F("SSH {0}", m.Groups[1].Value) : name;

    private static readonly System.Text.RegularExpressions.Regex OldDefaultName = new(@"^(?:Painel|Pannello|Panel) (\d+)$");

    private void RestoreDetachedPanels(List<PanelModel> restored)
    {
        for (var i = 0; i < restored.Count && i < _settings.RestorePanels.Count; i++)
        {
            var state = _settings.RestorePanels[i];
            if (state.Detached && Panels.Contains(restored[i]))
                DetachPanel(restored[i], state.Placement, state.FullScreen);
        }
    }

    private List<PanelState> SavePanels() => Panels.Select(p => new PanelState(
        p.Name, p.Kind switch { PanelKind.Rdp => "rdp", PanelKind.Ssh => "ssh", _ => "shell" }, p.Synced, p.IsDetached,
        p.Window?.Placement, p.Window?.IsFullScreen == true)).ToList();

    /// <summary>The app is closing: detached windows close with it (without docking back).</summary>
    private void CloseDetachedWindows()
    {
        foreach (var panel in Panels.Where(p => p.Window is not null))
        {
            panel.Window!.AppExiting = true;
            panel.Window.Close();
        }
    }

    private void ApplyOpacityToPanels()
    {
        foreach (var panel in Panels)
            if (panel.Window is { } w) WindowEffects.SetOpacity(w, _settings.Opacity);
    }
}
