using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using MMTerminal.Core;
using MMTerminal.Models;

namespace MMTerminal.Terminal;

/// <summary>
/// One terminal: an xterm.js page in a WebView2 wired to an <see cref="ITerminalBackend"/>.
///
/// Page protocol: every message is a string whose first char is the type.
///   page → host: H hello · S cols,rows (sized, start backend) · i input (may be mirrored) · I input (this terminal only)
///                · r cols,rows · c copy · v paste request · t title · k shortcut · z font size · F focused
///   host → page: C config json · o output · p paste text · P paste text, local only · f focus · h1/h0 highlighting on/off
///                · T theme json · A font json {fontFamily, fontSize, defaultFontSize}
/// </summary>
public sealed class TerminalView : UserControl, ITabContent
{
    private const string HostName = "app.mmterminal";
    private static Task<CoreWebView2Environment>? s_environment;

    private readonly WebView2 _web;
    private readonly ITerminalBackend _backend;
    private readonly TerminalOptions _options;
    private readonly object _outputLock = new();
    private readonly StringBuilder _pendingOutput = new();
    private CoreWebView2? _core;
    private bool _flushScheduled;
    private bool _initStarted;
    private bool _backendStarted;
    private bool _disposed;

    public event Action<string>? TitleChanged;
    public event Action<int?>? Exited;
    public event Action<string>? ShortcutInvoked;

    /// <summary>The terminal got keyboard focus (reported by the page; WPF does not see focus inside WebView2).</summary>
    public event Action? Focused;

    /// <summary>The user zoomed this terminal (Ctrl + wheel, Ctrl +/-/0).</summary>
    public event Action<double>? FontSizeChanged;

    public TerminalView(ITerminalBackend backend, TerminalOptions options)
    {
        _backend = backend;
        _options = options;
        _web = new WebView2 { DefaultBackgroundColor = ParseColor(options.Background) };
        Content = _web;

        _backend.Output += OnBackendOutput;
        _backend.Exited += OnBackendExited;
        Loaded += async (_, _) => await InitAsync();
    }

    public void FocusTerminal()
    {
        if (_disposed) return;
        _web.Focus();
        Post("f");
    }

    public bool SupportsTextInput => true;

    public void SetHighlighting(bool enabled) => Post(enabled ? "h1" : "h0");

    public void ApplyTheme(IReadOnlyDictionary<string, string> theme)
    {
        if (_disposed) return;
        if (theme.TryGetValue("background", out var bg)) _web.DefaultBackgroundColor = ParseColor(bg);
        Post("T" + JsonSerializer.Serialize(theme));
    }

    /// <summary>Changes the font of this terminal (font picker); the page refits to the new cell size.</summary>
    public void SetFont(string fontFamily, double fontSize, double defaultFontSize) =>
        Post("A" + JsonSerializer.Serialize(new { fontFamily, fontSize, defaultFontSize }));

    /// <summary>
    /// When set, keystrokes typed in this terminal go here instead of straight to the backend
    /// (MultiExec mirrors them). Use <see cref="SendInput"/> to deliver.
    /// </summary>
    public Action<string>? InputHandler { get; set; }

    public void SendInput(string data)
    {
        if (!_disposed) _backend.Write(data);
    }

    /// <summary>Pastes into this terminal only; the resulting input is never mirrored.</summary>
    public void PasteLocal(string text)
    {
        if (!string.IsNullOrEmpty(text)) Post("P" + text);
    }

    /// <summary>Pastes through xterm.js so bracketed-paste mode and newline handling apply.</summary>
    public void Paste(string text)
    {
        if (!string.IsNullOrEmpty(text)) Post("p" + text);
    }

    private async Task InitAsync()
    {
        if (_initStarted) return;
        _initStarted = true;
        try
        {
            s_environment ??= CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewDataDir);
            await _web.EnsureCoreWebView2Async(await s_environment);
        }
        catch (Exception ex)
        {
            if (!_disposed) Log.Error("Falha ao iniciar WebView2", ex);
            return;
        }
        if (_disposed) return;

        _core = _web.CoreWebView2;
        var s = _core.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsPinchZoomEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
#if DEBUG
        s.AreDevToolsEnabled = true;
#else
        s.AreDevToolsEnabled = false;
#endif
        _core.SetVirtualHostNameToFolderMapping(HostName, AppPaths.WebDir, CoreWebView2HostResourceAccessKind.Deny);
        _core.WebMessageReceived += OnWebMessage;
        _core.Navigate($"https://{HostName}/terminal.html");
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string msg;
        try { msg = e.TryGetWebMessageAsString(); }
        catch (ArgumentException) { return; }
        if (msg.Length == 0) return;

        var body = msg.AsSpan(1);
        switch (msg[0])
        {
            case 'H':
                Post("C" + JsonSerializer.Serialize(_options.ToPageConfig()));
                break;
            case 'S':
                if (_backendStarted || !TryParseSize(body, out var c0, out var r0)) break;
                _backendStarted = true;
                try
                {
                    _backend.Start(c0, r0);
                }
                catch (Exception ex)
                {
                    Log.Error("Falha ao iniciar sessão", ex);
                    Post($"o\x1b[31m{ex.Message}\x1b[0m\r\n");
                }
                break;
            case 'i':
                if (InputHandler is { } route) route(body.ToString());
                else _backend.Write(body.ToString());
                break;
            case 'I':
                _backend.Write(body.ToString());
                break;
            case 'r':
                if (TryParseSize(body, out var c1, out var r1)) _backend.Resize(c1, r1);
                break;
            case 'c':
                SetClipboard(body.ToString());
                break;
            case 'v':
                Paste(GetClipboard());
                break;
            case 't':
                TitleChanged?.Invoke(body.ToString());
                break;
            case 'k':
                ShortcutInvoked?.Invoke(body.ToString());
                break;
            case 'F':
                Focused?.Invoke();
                break;
            case 'z':
                if (double.TryParse(body, NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
                    FontSizeChanged?.Invoke(size);
                break;
        }
    }

    // Backend output arrives on a reader thread in small chunks. Coalesce whatever piles up
    // until the UI thread gets to it, then post it to the page in one message.
    private void OnBackendOutput(string text)
    {
        lock (_outputLock)
        {
            _pendingOutput.Append(text);
            if (_flushScheduled) return;
            _flushScheduled = true;
        }
        Dispatcher.BeginInvoke(FlushOutput, DispatcherPriority.Normal);
    }

    private void FlushOutput()
    {
        string data;
        lock (_outputLock)
        {
            data = _pendingOutput.ToString();
            _pendingOutput.Clear();
            _flushScheduled = false;
        }
        if (data.Length > 0) Post("o" + data);
    }

    private void OnBackendExited(int? code)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            FlushOutput();
            var ended = code is null ? L.T("[processo encerrado]") : L.F("[processo encerrado (código {0})]", code);
            Post($"o\r\n\x1b[90m{ended}\x1b[0m\r\n");
            Exited?.Invoke(code);
        });
    }

    private void Post(string message)
    {
        if (_disposed || _core is null) return;
        try { _core.PostWebMessageAsString(message); }
        catch (InvalidOperationException) { }
    }

    private static void SetClipboard(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        // The clipboard is a shared resource and can be briefly locked by another process.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Thread.Sleep(20);
            }
        }
    }

    private static string GetClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (System.Runtime.InteropServices.COMException) { return ""; }
    }

    private static bool TryParseSize(ReadOnlySpan<char> s, out int cols, out int rows)
    {
        cols = rows = 0;
        var comma = s.IndexOf(',');
        return comma > 0
               && int.TryParse(s[..comma], NumberStyles.None, CultureInfo.InvariantCulture, out cols)
               && int.TryParse(s[(comma + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out rows)
               && cols > 0 && rows > 0;
    }

    private static System.Drawing.Color ParseColor(string hex)
    {
        var v = Convert.ToInt32(hex.TrimStart('#'), 16);
        return System.Drawing.Color.FromArgb(255, (v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
    }

    public void Dispose() => _ = CloseAsync();

    /// <summary>Closes the page and ends the session properly; the task completes when the backend is done.</summary>
    public Task CloseAsync()
    {
        if (_disposed) return Task.CompletedTask;
        _disposed = true;
        _backend.Output -= OnBackendOutput;
        _backend.Exited -= OnBackendExited;
        var closing = _backend.CloseAsync();
        _web.Dispose();
        return closing;
    }
}
