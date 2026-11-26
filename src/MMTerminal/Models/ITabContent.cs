namespace MMTerminal.Models;

/// <summary>
/// What a tab shows: a terminal (<see cref="Terminal.TerminalView"/>) or a remote desktop (<see cref="Rdp.RdpView"/>).
/// Implementations are WPF elements. Text-only members are no-ops where they make no sense.
/// </summary>
public interface ITabContent : IDisposable
{
    event Action<string>? TitleChanged;
    event Action<int?>? Exited;
    event Action<string>? ShortcutInvoked;
    event Action<double>? FontSizeChanged;
    event Action? Focused;

    /// <summary>Whether typed text can be mirrored to this tab in MultiExec.</summary>
    bool SupportsTextInput { get; }

    Action<string>? InputHandler { get; set; }

    void FocusTerminal();
    void SendInput(string data);
    void PasteLocal(string text);
    void SetHighlighting(bool enabled);

    /// <summary>New terminal colors after a theme/accent change (xterm.js theme keys).</summary>
    void ApplyTheme(IReadOnlyDictionary<string, string> theme);

    /// <summary>Ends the session properly; completes when done.</summary>
    Task CloseAsync();
}
