using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Sessions;
using MMTerminal.Ui;

namespace MMTerminal.Rdp;

/// <summary>
/// A remote desktop inside a tab. The RDP ActiveX lives in a WindowsFormsHost; when the session ends,
/// the host is hidden (WPF cannot draw over it) and a status panel offers Reconnect / Close.
/// </summary>
public sealed class RdpView : UserControl, ITabContent
{
    private static readonly TimeSpan ResizeDelay = TimeSpan.FromMilliseconds(400);

    private readonly SessionInfo _session;
    private readonly ISessionCredentials? _credentials;
    private readonly WindowsFormsHost _host;
    private readonly Border _statusPanel;
    private readonly TextBlock _statusTitle;
    private readonly TextBlock _statusText;
    private readonly Button _reconnectButton;
    private readonly Button _closeButton;
    private readonly DispatcherTimer _resizeTimer;

    private RdpAxHost? _ax;
    private dynamic? _rdp;
    private bool _started;
    private bool _connecting;
    private bool _connected;
    private bool _disposed;
    private bool _askPassword;
    private string? _typedPassword;

    public RdpView(SessionInfo session, ISessionCredentials? credentials)
    {
        _session = session;
        _credentials = credentials;
        Focusable = true;

        _host = new WindowsFormsHost { Background = Brushes.Black };

        _statusTitle = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        _statusText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 560,
            Margin = new Thickness(0, 8, 0, 0),
        };
        _reconnectButton = new Button { Content = L.T("Reconectar (R)"), Style = Res<Style>("AccentButton"), Margin = new Thickness(0) };
        _reconnectButton.Click += (_, _) => Reconnect();
        _closeButton = new Button { Content = L.T("Fechar aba (Ctrl+D)"), Style = Res<Style>("DialogButton") };
        _closeButton.Click += (_, _) =>
        {
            Log.Info($"RDP {_session.Host}: fechar aba pelo botão");
            Exited?.Invoke(0);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(_reconnectButton);
        buttons.Children.Add(_closeButton);
        var status = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        status.Children.Add(_statusTitle);
        status.Children.Add(_statusText);
        status.Children.Add(buttons);
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _statusPanel = new Border { Child = status, Visibility = Visibility.Collapsed };
        _statusPanel.SetResourceReference(Border.BackgroundProperty, "Surface");

        var root = new Grid();
        root.Children.Add(_host);
        root.Children.Add(_statusPanel);
        Content = root;

        _resizeTimer = new DispatcherTimer { Interval = ResizeDelay };
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer.Stop();
            _resizeTimer.Interval = ResizeDelay;
            UpdateRemoteResolution();
        };
        SizeChanged += (_, _) =>
        {
            _resizeTimer.Stop();
            _resizeTimer.Start();
        };
        KeyDown += OnStatusKeyDown;
        // The ActiveX needs a real window handle; wait until the host is laid out.
        Loaded += (_, _) => Dispatcher.BeginInvoke(StartFirstConnection, DispatcherPriority.Background);
    }

    public event Action<int?>? Exited;
    public event Action? Focused;
    // Nothing to report for these on a remote desktop.
    public event Action<string>? TitleChanged { add { } remove { } }
    public event Action<string>? ShortcutInvoked { add { } remove { } }
    public event Action<double>? FontSizeChanged { add { } remove { } }

    public bool SupportsTextInput => false;
    public Action<string>? InputHandler { get; set; }

    public void SendInput(string data) { }
    public void PasteLocal(string text) { }
    public void SetHighlighting(bool enabled) { }
    public void ApplyTheme(IReadOnlyDictionary<string, string> theme) { }

    public void FocusTerminal()
    {
        if (_disposed) return;
        if (_statusPanel.Visibility == Visibility.Visible) _reconnectButton.Focus();
        else _ax?.Focus();
    }

    // ---- Connection ----

    private void StartFirstConnection()
    {
        if (_started || _disposed) return;
        _started = true;
        try
        {
            CreateControl();
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao criar o controle RDP", ex);
            ShowStatus(L.T("Cliente RDP indisponível"), L.T("Não foi possível carregar o controle de Área de Trabalho Remota do Windows (mstscax.dll).") + "\n" + ex.Message, canReconnect: false);
            return;
        }
        Connect();
    }

    /// <summary>Creates the newest RDP control available, falling back to older versions.</summary>
    private void CreateControl()
    {
        Exception? last = null;
        foreach (var clsid in RdpAxHost.Clsids)
        {
            var ax = new RdpAxHost(clsid) { Dock = System.Windows.Forms.DockStyle.Fill };
            try
            {
                _host.Child = ax;
                ax.CreateControl();
                if (ax.Ocx is null) throw new COMException(L.F("Controle {0} não inicializou.", clsid));
                _ax = ax;
                _rdp = ax.Ocx;
                HookEvents(ax.Ocx);
                // Only a click picks this desktop; focus handed back when its window returns to the front does not.
                ax.GotFocus += (_, _) =>
                {
                    if (System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None) Focused?.Invoke();
                };
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                _host.Child = null;
                ax.Dispose();
            }
        }
        throw last ?? new COMException(L.T("Nenhum controle RDP disponível."));
    }

    private void HookEvents(object ocx)
    {
        ComEventsHelper.Combine(ocx, RdpEvents.Iid, RdpEvents.OnConnected, new Action(OnConnected));
        ComEventsHelper.Combine(ocx, RdpEvents.Iid, RdpEvents.OnLoginComplete, new Action(OnLoginComplete));
        ComEventsHelper.Combine(ocx, RdpEvents.Iid, RdpEvents.OnDisconnected, new Action<int>(OnDisconnected));
        ComEventsHelper.Combine(ocx, RdpEvents.Iid, RdpEvents.OnFatalError, new Action<int>(OnFatalError));
    }

    private void Connect()
    {
        if (_rdp is null || _disposed || _connecting || _connected) return;

        var (savedUser, savedPassword) = _credentials?.Resolve(_session) ?? (null, null);
        var user = string.IsNullOrWhiteSpace(_session.Username) ? savedUser : _session.Username;
        var password = _askPassword ? null : _typedPassword ?? savedPassword;
        // The server rejects any password the client supplies; Windows' own prompt asks for it instead.
        var byWindows = _session.RdpPasswordByWindows;
        if (byWindows) password = null;

        if (password is null && !byWindows)
        {
            var login = Dialogs.PromptLogin(Window.GetWindow(this)!, $"RDP — {_session.Name}", L.F("Entrar em {0}", _session.Target),
                user, offerSave: _credentials?.CanSave(_session) == true);
            if (login is null)
            {
                ShowStatus(L.T("Conexão cancelada"), $"{_session.Target}", canReconnect: true);
                return;
            }
            user = login.Username;
            password = login.Password;
            _typedPassword = password;
            if (login.Save) _credentials?.Save(_session, user, password);
        }
        _askPassword = false;

        dynamic rdp = _rdp;
        rdp.Server = _session.Host;
        var (userName, domain) = RdpUserName.Split(user);
        rdp.UserName = userName;
        Try(() => rdp.Domain = domain);
        Log.Info($"RDP {_session.Host}: usuário '{userName}', domínio '{domain}'{(byWindows ? ", senha pelo Windows" : "")}");
        var (width, height) = DesktopSize();
        rdp.DesktopWidth = width;
        rdp.DesktopHeight = height;
        rdp.ColorDepth = 32;
        Try(() => rdp.ConnectingText = L.F("Conectando a {0}…", _session.Host));

        object? advanced = NewestAdvancedSettings(rdp);
        if (advanced is not null)
        {
            dynamic adv = advanced;
            Try(() => adv.RDPPort = _session.Port);
            Try(() => adv.EnableCredSspSupport = _session.RdpNla);
            Try(() => adv.AuthenticationLevel = 2);       // warn (Windows dialog) if the server identity cannot be verified
            Try(() => adv.RedirectClipboard = true);
            Try(() => adv.EnableAutoReconnect = true);
            Try(() => adv.SmartSizing = true);            // scaling fallback when the server cannot change resolution live
            Try(() => adv.ContainerHandledFullScreen = 1);
        }
        ApplyDrives(rdp, advanced);
        // Windows keys (Alt+Tab, Win...) go to the remote machine while this tab has focus.
        Try(() => rdp.SecuredSettings3.KeyboardHookMode = 1);

        if (password is not null) SetPassword(rdp, advanced, password);

        // The control paints a white screen while connecting; show our own panel until it is connected.
        ShowStatus(L.F("Conectando a {0}…", _session.Target), "", canReconnect: false, showClose: true);
        _connecting = true;
        try
        {
            rdp.Connect();
        }
        catch (Exception ex)
        {
            _connecting = false;
            Log.Error($"RDP {_session.Host}", ex);
            ShowStatus(L.T("Falha ao conectar"), ex.Message, canReconnect: true);
        }
    }

    private void Reconnect()
    {
        if (_disposed || _connecting || _connected || _rdp is null) return;
        Connect();
    }

    private void OnConnected()
    {
        _connected = true;
        // Not every server raises OnLoginComplete (xrdp does not), so "connected" ends the connecting phase.
        _connecting = false;
        Log.Info($"RDP {_session.Host}: conectado");
        ShowHost();
        FocusTerminal();
        // The display-control channel comes up a moment after the connection; apply the tab size then.
        _resizeTimer.Stop();
        _resizeTimer.Interval = TimeSpan.FromSeconds(2);
        _resizeTimer.Start();
    }

    private void OnLoginComplete() => UpdateRemoteResolution();

    private void OnDisconnected(int reason)
    {
        _connected = false;
        _connecting = false;
        _disconnectedSignal?.TrySetResult();
        if (_disposed) return;

        var description = DescribeDisconnect(reason);
        Log.Info($"RDP {_session.Host}: desconectado, motivo {reason}, estendido {ExtendedReason()} — {description.Replace('\n', ' ')}");
        if (RdpDisconnectReasons.IsLogonFailure(reason))
        {
            _askPassword = true;
            _typedPassword = null;
            ShowStatus(L.T("Usuário ou senha incorretos"), description, canReconnect: true);
        }
        else if (RdpDisconnectReasons.IsNormal(reason))
        {
            ShowStatus(L.T("Sessão encerrada"), _session.Target, canReconnect: true);
        }
        else
        {
            ShowStatus(L.T("Conexão encerrada"), description, canReconnect: true);
        }
    }

    private void OnFatalError(int code)
    {
        _connected = false;
        _connecting = false;
        if (!_disposed) ShowStatus(L.T("Erro no cliente RDP"), L.F("Código {0}.", code), canReconnect: true);
    }

    /// <summary>
    /// The control's ExtendedDisconnectReason (ExtendedDisconnectReasonCode in the RDP ActiveX docs), logged so a
    /// drop reported only as "code 1" can be told apart; "?" when it cannot be read.
    /// </summary>
    private string ExtendedReason()
    {
        try { return ((uint)((dynamic)_rdp!).ExtendedDisconnectReason).ToString(); }
        catch { return "?"; }
    }

    private string DescribeDisconnect(int reason)
    {
        try
        {
            dynamic rdp = _rdp!;
            uint extended = (uint)rdp.ExtendedDisconnectReason;
            string text = rdp.GetErrorDescription((uint)reason, extended);
            return string.IsNullOrWhiteSpace(text) ? L.F("Código {0}.", reason) : text + "\n" + L.F("(código {0})", reason);
        }
        catch
        {
            return L.F("Código {0}.", reason);
        }
    }

    // ---- Resolution follows the tab size ----

    /// <summary>
    /// The tab's size in device pixels. Taken from this WPF element, not the ActiveX: the control may not be
    /// laid out yet (or be collapsed) when a connection starts, and would report a tiny size.
    /// </summary>
    private (int Width, int Height) DesktopSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var w = ActualWidth > 0 ? ActualWidth * dpi.DpiScaleX : 1280;
        var h = ActualHeight > 0 ? ActualHeight * dpi.DpiScaleY : 800;
        // The protocol accepts 200..8192; some servers insist on an even width.
        var width = Math.Clamp((int)w, 200, 8192) & ~1;
        var height = Math.Clamp((int)h, 200, 8192);
        return (width, height);
    }

    private (int Width, int Height) _appliedSize;

    private void UpdateRemoteResolution()
    {
        if (!_connected || _rdp is null || _disposed) return;
        var size = DesktopSize();
        if (size == _appliedSize) return;
        var (width, height) = size;
        var scale = (uint)Math.Clamp(Math.Round(VisualTreeHelper.GetDpi(this).DpiScaleX * 100), 100, 500);
        try
        {
            dynamic rdp = _rdp;
            rdp.UpdateSessionDisplaySettings((uint)width, (uint)height, (uint)width, (uint)height, 0u, scale, 100u);
            _appliedSize = size;
            Log.Info($"RDP {_session.Host}: resolução {width}x{height} (escala {scale}%)");
        }
        catch (Exception ex)
        {
            // Older servers: smart sizing scales the picture instead.
            Log.Info($"RDP sem redimensionamento dinâmico ({_session.Host}): {ex.Message}");
        }
    }

    // ---- Status panel ----

    private void ShowHost()
    {
        _statusPanel.Visibility = Visibility.Collapsed;
        _host.Visibility = Visibility.Visible;
    }

    private void ShowStatus(string title, string text, bool canReconnect, bool showClose = true)
    {
        _statusTitle.Text = title;
        _statusText.Text = text;
        _statusText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _reconnectButton.Visibility = canReconnect ? Visibility.Visible : Visibility.Collapsed;
        _closeButton.Visibility = showClose ? Visibility.Visible : Visibility.Collapsed;
        _host.Visibility = Visibility.Collapsed;
        _statusPanel.Visibility = Visibility.Visible;
        if (canReconnect) Dispatcher.BeginInvoke(() => _reconnectButton.Focus(), DispatcherPriority.Input);
    }

    private void OnStatusKeyDown(object sender, KeyEventArgs e)
    {
        if (_statusPanel.Visibility != Visibility.Visible) return;
        if (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.None)
        {
            Reconnect();
            e.Handled = true;
        }
        else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Exited?.Invoke(0);
            e.Handled = true;
        }
    }

    // ---- Helpers ----

    /// <summary>
    /// The documented way is AdvancedSettings.ClearTextPassword (IDispatch); IMsTscNonScriptable is the
    /// fallback for controls that do not expose it there.
    /// </summary>
    private static void SetPassword(object rdp, object? advanced, string password)
    {
        if (advanced is not null)
        {
            try
            {
                advanced.GetType().InvokeMember("ClearTextPassword", BindingFlags.SetProperty, null, advanced, [password]);
                return;
            }
            catch (Exception ex) when (ex is COMException or MissingMethodException or TargetInvocationException)
            {
                Log.Info($"ClearTextPassword via AdvancedSettings indisponível: {ex.Message}");
            }
        }
        ((IMsTscNonScriptable)rdp).SetClearTextPassword(password);
    }

    /// <summary>
    /// Local drives shared with the server (<see cref="SessionInfo.RdpDrives"/>). "All" is the AdvancedSettings
    /// switch plus drives plugged in later; a chosen few are marked one by one in the control's drive collection.
    /// </summary>
    private void ApplyDrives(object rdp, object? advanced)
    {
        var setting = _session.RdpDrives;
        var all = setting == "*";
        var letters = all || string.IsNullOrWhiteSpace(setting)
            ? new HashSet<char>()
            : setting.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(l => l.Length > 0).Select(l => char.ToUpperInvariant(l[0])).ToHashSet();
        if (advanced is not null)
        {
            dynamic adv = advanced;
            Try(() => adv.RedirectDrives = all);
        }
        try
        {
            var client = (IMsRdpClientNonScriptable3)rdp;
            client.SetRedirectDynamicDrives(all);
            if (all)
            {
                Log.Info($"RDP {_session.Host}: todos os drives compartilhados");
                return;
            }
            var drives = client.GetDriveCollection();
            var shared = new List<string>();
            for (uint i = 0, n = drives.GetDriveCount(); i < n; i++)
            {
                var drive = drives.GetDriveByIndex(i);
                var name = drive.GetName();
                var share = name.Length > 0 && letters.Contains(char.ToUpperInvariant(name[0]));
                drive.SetRedirectionState(share);
                if (share) shared.Add(name.Trim());
            }
            if (letters.Count > 0) Log.Info($"RDP {_session.Host}: drives compartilhados: {string.Join(", ", shared)}");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Info($"RDP {_session.Host}: não foi possível escolher os drives: {ex.Message}");
        }
    }

    /// <summary>AdvancedSettingsN objects extend each other; take the newest this control exposes.</summary>
    private static object? NewestAdvancedSettings(object rdp)
    {
        for (var n = 9; n >= 2; n--)
        {
            try
            {
                var value = rdp.GetType().InvokeMember($"AdvancedSettings{n}", BindingFlags.GetProperty, null, rdp, null);
                if (value is not null) return value;
            }
            catch (Exception ex) when (ex is COMException or MissingMethodException or TargetInvocationException)
            {
            }
        }
        return null;
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or TargetInvocationException) { }
    }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    public void Dispose() => _ = CloseAsync();

    /// <summary>A live remote desktop: closing its tab signs out of the remote session first.</summary>
    public bool IsConnected => _connected && !_disposed;

    private TaskCompletionSource? _disconnectedSignal;

    /// <summary>
    /// Signs out of the remote Windows session (Win+R, "logoff", Enter — the ActiveX has no log-off call of its
    /// own) and waits for the server to end it. Returns false when it did not end in time (e.g. a Linux/xrdp
    /// server, a locked screen): the caller then just disconnects, as before.
    /// </summary>
    public async Task<bool> LogOffAsync(TimeSpan timeout)
    {
        if (!IsConnected || _rdp is null || _ax is null) return false;
        try
        {
            _disconnectedSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var keys = (IMsRdpClientNonScriptable)_rdp;
            // The keys go to the session only while the control has the keyboard.
            _ax.Focus();
            Log.Info($"RDP {_session.Host}: log-off");
            Press(keys, (WinKey, false), (0x13, false), (0x13, true), (WinKey, true)); // Win+R: Run
            await Task.Delay(1200);
            if (!IsConnected) return true;
            _ax.Focus();
            foreach (var code in LogoffScanCodes) Press(keys, (code, false), (code, true));
            Press(keys, (0x1C, false), (0x1C, true)); // Enter
            var finished = await Task.WhenAny(_disconnectedSignal.Task, Task.Delay(timeout));
            return finished == _disconnectedSignal.Task;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error($"RDP {_session.Host}: log-off", ex);
            return false;
        }
        finally
        {
            _disconnectedSignal = null;
        }
    }

    // Scan codes are key positions, so "logoff" types right on QWERTY, QWERTZ and AZERTY servers alike.
    /// <summary>
    /// Ctrl+Alt+Del in the remote session (lock, change password, Task Manager…). Pressed on this PC the keys always
    /// go to the local Windows, so it is sent as scan codes, like mstsc's Ctrl+Alt+End.
    /// </summary>
    public void SendCtrlAltDel()
    {
        if (!IsConnected || _rdp is null || _ax is null) return;
        try
        {
            _ax.Focus();
            Press((IMsRdpClientNonScriptable)_rdp,
                (CtrlKey, false), (AltKey, false), (DelKey, false), (DelKey, true), (AltKey, true), (CtrlKey, true));
            Log.Info($"RDP {_session.Host}: Ctrl+Alt+Del enviado");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error($"RDP {_session.Host}: Ctrl+Alt+Del", ex);
        }
    }

    private const int CtrlKey = 0x1D;
    private const int AltKey = 0x38;
    private const int DelKey = 0x53 | 0x100; // Delete (extended, not the keypad's)
    private const int WinKey = 0x5B | 0x100; // left Windows key (extended)
    private static readonly int[] LogoffScanCodes = [0x26, 0x18, 0x22, 0x18, 0x21, 0x21]; // l o g o f f

    private static void Press(IMsRdpClientNonScriptable keys, params (int Code, bool Up)[] events) =>
        keys.SendKeys(events.Length, events.Select(e => e.Up ? (short)-1 : (short)0).ToArray(), events.Select(e => e.Code).ToArray());

    /// <summary>
    /// Disconnects like closing mstsc: the server keeps or ends the session according to its policy.
    /// Must run on the UI thread (the control is STA) and never waits on events, so app exit cannot hang.
    /// </summary>
    public Task CloseAsync()
    {
        if (_disposed) return Task.CompletedTask;
        _disposed = true;
        _resizeTimer.Stop();
        try
        {
            if ((_connected || _connecting) && _rdp is not null) ((dynamic)_rdp).Disconnect();
        }
        catch (Exception ex)
        {
            Log.Error("RDP disconnect", ex);
        }
        try
        {
            _host.Child = null;
            _ax?.Dispose();
            _host.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("RDP dispose", ex);
        }
        return Task.CompletedTask;
    }
}
