using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Native;
using MMTerminal.Sessions;
using MMTerminal.Terminal;
using MMTerminal.Ui;

namespace MMTerminal;

public partial class MainWindow : Window
{
    private const double MinSidebarWidth = 160;

    private readonly AppSettings _settings = AppSettings.Load();
    private bool _loaded;

    public IReadOnlyList<ShellProfile> Profiles { get; } = ShellDetector.Detect();
    public ObservableCollection<TabModel> Tabs { get; } = new();
    public ObservableCollection<SidebarNode> SidebarRoots { get; } = new();

    public MainWindow(StartupOptions startup)
    {
        InitializeComponent();
        DataContext = this;
        InitTheme();
        InitSessions();
        InitVault();
        BuildShortcutHints();
        RestoreWindowPlacement();

        SourceInitialized += (_, _) =>
        {
            // Exact spot and monitor of last time (Left/Top alone go wrong across monitors with different scales).
            if (WindowPlacement.Restore(this, _settings.MainPlacement) is { } maximized)
                WindowState = maximized ? WindowState.Maximized : WindowState.Normal;
            ThemeManager.ApplyChrome(this);
            WindowEffects.SetOpacity(this, _settings.Opacity);
        };
        if (AppPaths.IsElevated)
        {
            Title = L.T("Mᴹ Terminal — Administrador");
            AdminBadge.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) =>
        {
            _loaded = true;
            OpacitySlider.Value = Math.Round(_settings.Opacity * 100);
            ApplySidebarVisibility();
            OpenStartupItems(startup);
        };
        // Once on its monitor (after the first render), place it again: arriving on a monitor with another
        // scale makes WPF resize it.
        ContentRendered += (_, _) =>
        {
            if (WindowState == WindowState.Normal) WindowPlacement.Restore(this, _settings.MainPlacement);
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            if (_restartRequested && Environment.ProcessPath is { } exe)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
        };
    }

    private bool _restartRequested;

    /// <summary>Closes normally (the user can still cancel, e.g. with open tabs) and starts again.</summary>
    private void RestartApp()
    {
        _restartRequested = true;
        Close();
        _restartRequested = false; // only still running here if closing was cancelled
    }

    /// <summary>
    /// Command-line items if given; otherwise the tabs the user chose to keep last time.
    /// With neither, the app starts on the empty screen with the shortcut list.
    /// </summary>
    private void OpenStartupItems(StartupOptions startup)
    {
        var restoring = startup.Open.Count == 0;
        var items = restoring
            ? _settings.RestoreTabs.Select(r => (r.Kind, r.Value, r.Panel)).ToList()
            : startup.Open.Select(o => (o.Kind, o.Value, Panel: -1)).ToList();
        var multiExec = startup.MultiExec || (restoring && _settings.RestoreMultiExec);
        var panels = restoring ? RestorePanels() : [];

        foreach (var (kind, value, index) in items)
        {
            var into = index >= 0 && index < panels.Count ? panels[index] : null;
            switch (kind)
            {
                case "shell" when Profiles.FirstOrDefault(p => p.Id.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } profile:
                    OpenProfile(profile, into);
                    break;
                case "session" when _store.Sessions.FirstOrDefault(s =>
                        s.Id == value || s.Name.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } session:
                    OpenSession(session, into);
                    break;
                case "ssh" when SessionInfo.ParseQuick(value) is { } quick:
                    OpenSession(quick, into);
                    break;
                case "rdp" when SessionInfo.ParseQuick("rdp:" + value) is { } quickRdp:
                    OpenSession(quickRdp, into);
                    break;
                default:
                    Log.Info($"Nada encontrado para --{kind} {value}");
                    break;
            }
        }
        // Panels saved empty (or whose sessions no longer exist) are not recreated.
        foreach (var empty in Panels.Where(p => p.Tabs.Count == 0).ToList())
            RemovePanel(empty);
        foreach (var panel in Panels)
            panel.SelectedTab = panel.Tabs[0];
        // Nothing to reopen: the welcome screen, no panel at all.
        if (Panels.Count > 0) ActivatePanel(Panels[0], bringForward: false);
        UpdateEmptyHint();
        RestoreDetachedPanels(panels);
        if (multiExec && Tabs.Count > 0) SetMultiExec(true);
    }

    /// <summary>What to save so the tab can be reopened next time; null if it cannot be.</summary>
    private RestoreItem? ToRestoreItem(TabModel tab) => tab.Source switch
    {
        ShellProfile profile => new RestoreItem("shell", profile.Id),
        SessionInfo session when _store.Sessions.Any(s => s.Id == session.Id) => new RestoreItem("session", session.Id),
        SessionInfo quick => new RestoreItem(quick.Kind == SessionKind.Rdp ? "rdp" : "ssh", quick.Target),
        _ => null,
    } is { } item ? item with { Panel = tab.Panel is { } p ? Panels.IndexOf(p) : -1 } : null;

    private ShellProfile DefaultProfile =>
        Profiles.FirstOrDefault(p => p.Id == _settings.DefaultShellId) ?? Profiles[0];

    // ---- Side panels ----

    /// <summary>Rail icons switch panels; clicking the icon of the panel already open collapses it.</summary>
    private void RailButton_Click(object sender, RoutedEventArgs e)
    {
        var panel = (string)((FrameworkElement)sender).Tag;
        if (_settings.SidebarVisible) _settings.SidebarWidth = SidebarColumn.ActualWidth;

        if (_settings.SidebarVisible && _settings.SidebarPanel == panel)
        {
            _settings.SidebarVisible = false;
        }
        else
        {
            _settings.SidebarPanel = panel;
            _settings.SidebarVisible = true;
        }
        ApplySidebarVisibility();
    }

    private void ApplySidebarVisibility()
    {
        var visible = _settings.SidebarVisible;
        SidebarColumn.MinWidth = visible ? MinSidebarWidth : 0;
        SidebarColumn.Width = new GridLength(visible ? Math.Max(MinSidebarWidth, _settings.SidebarWidth) : 0);
        SplitterColumn.Width = new GridLength(visible ? 4 : 0);
        Sidebar.Visibility = Splitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

        var panel = _settings.SidebarPanel is "shells" or "vault" or "sftp" ? _settings.SidebarPanel : "sessions";
        ShellsPanel.Visibility = panel == "shells" ? Visibility.Visible : Visibility.Collapsed;
        VaultPanel.Visibility = panel == "vault" ? Visibility.Visible : Visibility.Collapsed;
        SftpPanel.Visibility = panel == "sftp" ? Visibility.Visible : Visibility.Collapsed;
        SessionsPanel.Visibility = panel == "sessions" ? Visibility.Visible : Visibility.Collapsed;
        ShellsRailButton.IsChecked = visible && panel == "shells";
        VaultRailButton.IsChecked = visible && panel == "vault";
        SftpRailButton.IsChecked = visible && panel == "sftp";
        SessionsRailButton.IsChecked = visible && panel == "sessions";
        if (visible && panel == "vault") RefreshVaultPanel();
        if (visible && panel == "sftp") RefreshSftpPanel();
    }

    /// <summary>Click opens the shell; Ctrl+Shift+click opens it as administrator (like Windows Terminal).</summary>
    private void ShellItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ShellProfile profile) return;
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) OpenProfileAsAdmin(profile);
        else OpenProfile(profile);
    }

    private void ShellItem_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ShellProfile profile) return;
        e.Handled = true;
        NewTabPopup.IsOpen = false;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        menu.Items.Add(MenuEntry(L.T("Abrir"), () => OpenProfile(profile), "", bold: true));
        if (!AppPaths.IsElevated)
            menu.Items.Add(MenuEntry(L.T("Abrir como administrador"), () => OpenProfileAsAdmin(profile), "", L.T("Ctrl+Shift+clique")));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("Definir como terminal padrão"), () => _settings.DefaultShellId = profile.Id,
            _settings.DefaultShellId == profile.Id ? "" : null, "Ctrl+Shift+T"));
        menu.IsOpen = true;
    }

    /// <summary>
    /// Elevated shells run in a separate elevated Mᴹ Terminal window, never as a tab of this one: a normal-rights
    /// window that can type into an admin shell would let any unelevated program drive that shell.
    /// </summary>
    private void OpenProfileAsAdmin(ShellProfile profile)
    {
        if (AppPaths.IsElevated)
        {
            OpenProfile(profile);
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"--shell {profile.Id}")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user said no at the UAC prompt.
        }
        catch (Exception ex)
        {
            Log.Error("Abrir como administrador", ex);
            Dialogs.Info(this, L.T("Administrador"), L.T("Não foi possível abrir como administrador:") + "\n" + ex.Message);
        }
    }

    // ---- Opening things ----

    private void Open(object source, PanelModel? into = null)
    {
        switch (source)
        {
            case ShellProfile profile: OpenProfile(profile, into); break;
            case SessionInfo session: OpenSession(session, into); break;
        }
    }

    private void OpenProfile(ShellProfile profile, PanelModel? into = null)
    {
        var backend = new PtyBackend(profile.CommandLine, profile.WorkingDirectory,
            ShellDetector.BuildEnvironment(profile.Environment));
        var view = new TerminalView(backend, TerminalOptions.ForLocalShell(_settings));
        var tab = new TabModel(profile.Name, profile.Badge, profile.BadgeColor, view, profile);
        // Same default as Windows Terminal: a clean exit closes the tab, a failure stays visible.
        view.Exited += code => { if (code == 0) CloseTab(tab); };
        AddTab(tab, into is { Kind: PanelKind.Shell } ? into : null);
    }

    private void OpenSession(SessionInfo session, PanelModel? into = null)
    {
        // A snapshot: editing the saved session later does not disturb the running tab.
        var snapshot = session.Clone();
        if (session.Kind == SessionKind.Rdp)
        {
            var rdp = new Rdp.RdpView(snapshot, _sessionCredentials);
            var rdpTab = new TabModel(session.Name, session.Badge, session.BadgeColor, rdp, snapshot)
            {
                ToolTip = session.Target,
                Synced = false, // never part of MultiExec typing
            };
            rdp.Exited += _ => CloseTab(rdpTab);
            AddTab(rdpTab, into is { Kind: PanelKind.Rdp } ? into : null);
            return;
        }
        var backend = new SshBackend(snapshot, KnownHosts.Instance, _sessionCredentials);
        var view = new TerminalView(backend, TerminalOptions.ForRemote(_settings));
        var tab = new TabModel(session.Name, session.Badge, session.BadgeColor, view, snapshot) { ToolTip = session.Target, Ssh = backend };
        // Once logged in, the SFTP panel can browse this server with the same credentials.
        backend.Connected += () => Dispatcher.BeginInvoke(() => OnSshConnected(tab));
        // Only raised by Ctrl+D on an ended session.
        view.Exited += _ => CloseTab(tab);
        AddTab(tab, into is { Kind: PanelKind.Ssh } ? into : null);
    }

    private void QuickConnectBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            QuickConnectBox.Clear();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        e.Handled = true;

        var session = SessionInfo.ParseQuick(QuickConnectBox.Text);
        if (session is null)
        {
            Dialogs.Info(this, L.T("Conexão rápida"),
                L.T("SSH: usuário@host ou usuário@host:porta\nÁrea de Trabalho Remota: rdp:host ou rdp:usuário@host\nO usuário é opcional."));
            return;
        }
        QuickConnectBox.Clear();
        OpenSession(session);
    }

    // ---- Tabs ----

    private void ToggleHighlighting()
    {
        _settings.Highlighting = !_settings.Highlighting;
        foreach (var tab in Tabs) tab.View.SetHighlighting(_settings.Highlighting);
    }

    private void NewTabButton_Click(object sender, RoutedEventArgs e) => NewTabPopup.IsOpen = true;

    private void NewTabMenuItem_Click(object sender, RoutedEventArgs e)
    {
        NewTabPopup.IsOpen = false;
        ShellItem_Click(sender, e);
    }

    /// <summary>
    /// The welcome screen: while the main window shows no panel, or nothing at all is open. Over the whole area
    /// when there is no panel; below the tab strip of an empty panel.
    /// </summary>
    private void UpdateEmptyHint()
    {
        var show = _shownPanel is null || (Tabs.Count == 0 && _shownPanel.Count == 0);
        EmptyOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        EmptyOverlay.Margin = new Thickness(0, _shownPanel is null ? 0 : 34, 0, 0);
    }

    private void OpenDefaultTerminal_Click(object sender, RoutedEventArgs e) => RunShortcut("newtab");

    private static readonly (string Keys, string What)[] Shortcuts =
    [
        ("Ctrl+Shift+T", L.T("Novo terminal padrão")),
        ("Ctrl+Tab  ·  Ctrl+PgDn", L.T("Próxima aba")),
        ("Ctrl+Shift+Tab  ·  Ctrl+PgUp", L.T("Aba anterior")),
        ("Ctrl+1 … Ctrl+8  ·  Ctrl+9", L.T("Ir para a aba  ·  última aba")),
        ("Ctrl+Shift+W", L.T("Fechar a aba")),
        ("Ctrl+Shift+M", L.T("MultiExec (digitar em todas)")),
        ("F11", L.T("Painel em tela cheia (numa janela própria)")),
        (L.T("Ctrl+clique  ·  Shift+clique"), L.T("Selecionar várias sessões")),
        ("Enter  ·  Ctrl+Enter", L.T("Abrir as selecionadas  ·  em MultiExec")),
        ("Ctrl+C  ·  Ctrl+V", L.T("Copiar e colar sessões (duplicar)")),
        (L.T("Ctrl + roda  ·  Ctrl+0"), L.T("Tamanho da fonte  ·  padrão")),
        (L.T("Botão direito"), L.T("Copiar seleção / colar")),
    ];

    private void BuildShortcutHints()
    {
        var mono = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas");
        for (var i = 0; i < Shortcuts.Length; i++)
        {
            ShortcutHints.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var chip = new Border
            {
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 3, 16, 3),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = Shortcuts[i].Keys, FontFamily = mono, FontSize = 12 },
            };
            var what = new TextBlock
            {
                Text = Shortcuts[i].What,
                VerticalAlignment = VerticalAlignment.Center,
            };
            chip.SetResourceReference(Border.BackgroundProperty, "Hover");
            what.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid.SetRow(chip, i);
            Grid.SetRow(what, i);
            Grid.SetColumn(what, 1);
            ShortcutHints.Children.Add(chip);
            ShortcutHints.Children.Add(what);
        }
    }

    // ---- Shortcuts ----
    // Handled here when WPF has focus (or WebView2 forwards the accelerator), and via the page's
    // 'k' messages when xterm.js has it; either way they end up in RunShortcut.

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        HandleShortcutKey(e, _shownPanel);
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }

    /// <summary>Also called by detached panel windows, for their own panel.</summary>
    private void HandleShortcutKey(KeyEventArgs e, PanelModel? panel)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var command = (Keyboard.Modifiers, key) switch
        {
            (ModifierKeys.Control | ModifierKeys.Shift, Key.T) => "newtab",
            (ModifierKeys.Control | ModifierKeys.Shift, Key.W) => "closetab",
            (ModifierKeys.Control | ModifierKeys.Shift, Key.M) => "multiexec",
            (ModifierKeys.Control, Key.Tab or Key.PageDown) => "nexttab",
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab) => "prevtab",
            (ModifierKeys.Control, Key.PageUp) => "prevtab",
            (ModifierKeys.Control, >= Key.D1 and <= Key.D9) => "tab:" + (key - Key.D0),
            (ModifierKeys.Control, >= Key.NumPad1 and <= Key.NumPad9) => "tab:" + (key - Key.NumPad0),
            (ModifierKeys.None, Key.F11) => "fullscreen",
            _ => null,
        };
        if (command is null) return;
        RunShortcut(command, panel);
        e.Handled = true;
    }

    /// <summary>Tab shortcuts act on the panel they were pressed in.</summary>
    private void RunShortcut(string command, PanelModel? panel = null)
    {
        panel ??= _activePanel;
        var tabs = panel?.Tabs;
        switch (command)
        {
            case "newtab":
                if (Profiles.Count > 0)
                    OpenProfile(DefaultProfile, panel is { Kind: PanelKind.Shell, IsFull: false } ? panel : null);
                break;
            case "closetab":
                if (panel?.SelectedTab is { } tab) CloseTab(tab);
                break;
            case "multiexec":
                SetMultiExec(!_multiExec);
                break;
            case "fullscreen":
                // F11: a docked panel goes to its own window first, then full screen.
                if (panel is null) break;
                if (!panel.IsDetached) DetachPanel(panel);
                panel.Window?.ToggleFullScreen();
                break;
            case "nexttab":
            case "prevtab":
                if (tabs is null || tabs.Count < 2) break;
                var step = command == "nexttab" ? 1 : -1;
                var index = panel!.SelectedTab is { } current ? tabs.IndexOf(current) : 0;
                panel.SelectedTab = tabs[(index + step + tabs.Count) % tabs.Count];
                break;
            // Like Chrome: Ctrl+1..8 go to that tab, Ctrl+9 to the last one.
            case not null when command.StartsWith("tab:") && int.TryParse(command[4..], out var n) && tabs is { Count: > 0 }:
                panel!.SelectedTab = tabs[n == 9 ? tabs.Count - 1 : Math.Min(n, tabs.Count) - 1];
                break;
        }
    }

    // ---- About ----

    private void About_Click(object sender, RoutedEventArgs e)
    {
        string webView;
        try { webView = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch { webView = L.T("não encontrado"); }

        var build = AppVersion.BuildInfo is { } info ? $"Build: {info}\n" : "";
        var mode = AppPaths.IsPortable ? L.T("portable") : L.T("instalado");
        if (AppPaths.IsElevated) mode += " · " + L.T("administrador");
        var answer = Dialogs.Choose(this, L.T("Sobre o Mᴹ Terminal"),
            $"Mᴹ Terminal {AppVersion.Display}\n{build}" +
            L.F("Criado por {0}", AppVersion.Author) + "\n\n" +
            L.F("Modo: {0}", mode) + "\n" +
            L.F("Dados: {0}", AppPaths.DataDir) + "\n\n" +
            $".NET {Environment.Version} · WebView2 {webView}\n" +
            $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}",
            L.T("OK"), L.T("Abrir pasta de dados"), L.T("Copiar informações"));
        switch (answer)
        {
            case 1:
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true });
                break;
            case 2:
                try
                {
                    Clipboard.SetText($"Mᴹ Terminal {AppVersion.Display} ({AppVersion.Full}, {mode}) · {AppVersion.Author} · .NET {Environment.Version} · WebView2 {webView} · " +
                                      System.Runtime.InteropServices.RuntimeInformation.OSDescription);
                }
                catch (System.Runtime.InteropServices.COMException) { }
                break;
        }
    }

    // ---- Opacity ----

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loaded) return;
        var percent = Math.Round(e.NewValue);
        OpacityText.Text = $"{percent:0}%";
        _settings.Opacity = percent / 100;
        WindowEffects.SetOpacity(this, _settings.Opacity);
        ApplyOpacityToPanels();
    }

    private void OpacityText_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        OpacityInput.Text = Math.Round(OpacitySlider.Value).ToString();
        OpacityText.Visibility = Visibility.Collapsed;
        OpacityInput.Visibility = Visibility.Visible;
        OpacityInput.Focus();
        OpacityInput.SelectAll();
        e.Handled = true;
    }

    private void OpacityInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) EndOpacityEdit(apply: true);
        else if (e.Key == Key.Escape) EndOpacityEdit(apply: false);
        else return;
        e.Handled = true;
    }

    private void OpacityInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => EndOpacityEdit(apply: true);

    /// <summary>Accepts "85" or "85%"; out-of-range values are clamped to what the slider allows.</summary>
    private void EndOpacityEdit(bool apply)
    {
        if (OpacityInput.Visibility != Visibility.Visible) return;
        OpacityInput.Visibility = Visibility.Collapsed;
        OpacityText.Visibility = Visibility.Visible;
        if (apply && double.TryParse(OpacityInput.Text.Trim().TrimEnd('%'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture, out var value))
            OpacitySlider.Value = Math.Clamp(Math.Round(value), OpacitySlider.Minimum, OpacitySlider.Maximum);
        ActiveTab?.View.FocusTerminal();
    }

    // ---- Window placement ----

    private void RestoreWindowPlacement()
    {
        Width = Math.Max(MinWidth, _settings.WindowWidth);
        Height = Math.Max(MinHeight, _settings.WindowHeight);

        var left = _settings.WindowLeft;
        var top = _settings.WindowTop;
        var onScreen = !double.IsNaN(left) && !double.IsNaN(top)
                       && left >= SystemParameters.VirtualScreenLeft - 50
                       && top >= SystemParameters.VirtualScreenTop - 50
                       && left + 100 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
                       && top + 100 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (onScreen)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    /// <summary>The user already confirmed closing; the second pass (after signing out of RDP) just closes.</summary>
    private bool _closeConfirmed;

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_closeConfirmed)
        {
            if (!ConfirmClose())
            {
                e.Cancel = true;
                return;
            }
            _closeConfirmed = true;
            // Remote desktops are signed out (not just disconnected) before the app goes; that takes a moment.
            var live = Tabs.Select(t => t.View).OfType<Rdp.RdpView>().Where(r => r.IsConnected).ToList();
            if (live.Count > 0)
            {
                e.Cancel = true;
                _ = SignOutThenCloseAsync(live);
                return;
            }
        }

        if (AppPaths.IsElevated)
        {
            CloseDetachedWindows();
            Task.WaitAll(Tabs.Select(t => t.View.CloseAsync()).ToArray(), TimeSpan.FromSeconds(2));
            return;
        }
        FinishClosing();
    }

    private async Task SignOutThenCloseAsync(List<Rdp.RdpView> live)
    {
        Title = L.T("Saindo das sessões remotas…");
        // One at a time for the keys (each needs the keyboard), then all wait for their server together.
        var signingOut = new List<Task>();
        foreach (var rdp in live)
        {
            signingOut.Add(rdp.LogOffAsync(RdpLogOffTimeout));
            await Task.Delay(1600);
        }
        await Task.WhenAll(signingOut);
        Close();
    }

    /// <summary>Asks what to do with the open tabs. False = the user cancelled closing.</summary>
    private bool ConfirmClose()
    {
        if (AppPaths.IsElevated)
        {
            // The admin window is a side window: it never saves settings or tabs, so it cannot
            // overwrite what the main window keeps.
            return Tabs.Count == 0 || Dialogs.Confirm(this, L.T("Fechar a janela de administrador"),
                Tabs.Count == 1 ? L.T("Encerrar o terminal de administrador?") : L.F("Encerrar os {0} terminais de administrador?", Tabs.Count),
                L.T("Fechar"));
        }

        if (Tabs.Count > 0)
        {
            var answer = Dialogs.Choose(this, L.T("Fechar o Mᴹ Terminal"),
                (Tabs.Count == 1 ? L.F("Há {0} aba aberta.", Tabs.Count) : L.F("Há {0} abas abertas.", Tabs.Count)) + "\n" +
                L.T("Reabrir essas abas na próxima vez que o Mᴹ Terminal iniciar?\n\nEm qualquer caso, as sessões são encerradas corretamente agora."),
                L.T("Sim, reabrir depois"), L.T("Não, encerrar tudo"), L.T("Cancelar"));
            if (answer is -1 or 2) return false;
            // Panel by panel, so each tab reopens in its panel (and detached panels on their monitor).
            _settings.RestoreTabs = answer == 0
                ? Panels.SelectMany(p => p.Tabs).Select(ToRestoreItem).OfType<RestoreItem>().ToList()
                : new();
            _settings.RestorePanels = answer == 0 ? SavePanels() : new();
            _settings.RestoreMultiExec = answer == 0 && _multiExec;
        }
        else
        {
            _settings.RestoreTabs = new();
            _settings.RestorePanels = new();
            _settings.RestoreMultiExec = false;
        }
        return true;
    }

    private void FinishClosing()
    {
        CloseDetachedWindows();

        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.WindowLeft = bounds.Left;
        _settings.WindowTop = bounds.Top;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        _settings.MainPlacement = WindowPlacement.Capture(this);
        if (_settings.SidebarVisible) _settings.SidebarWidth = SidebarColumn.ActualWidth;
        _settings.ExpandedFolders = _expandedFolders.Order(SessionStore.FolderComparer).ToList();
        _settings.Save();

        // End every session properly (SSH disconnect, console close) before the process goes away.
        var closing = Tabs.Select(t => t.View.CloseAsync()).ToArray();
        Task.WaitAll(closing, TimeSpan.FromSeconds(2));
    }
}
