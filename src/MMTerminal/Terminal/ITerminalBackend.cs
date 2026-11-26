namespace MMTerminal.Terminal;

/// <summary>
/// Anything that can feed a terminal view: a local ConPTY process today, an SSH channel later.
/// Events may be raised on background threads.
/// </summary>
public interface ITerminalBackend : IDisposable
{
    /// <summary>Decoded text coming from the remote/child side.</summary>
    event Action<string>? Output;

    /// <summary>The session ended. Carries the exit code when known.</summary>
    event Action<int?>? Exited;

    void Start(int cols, int rows);
    void Write(string data);
    void Resize(int cols, int rows);

    /// <summary>
    /// Ends the session properly (SSH disconnect message, console close) and completes when done.
    /// <see cref="IDisposable.Dispose"/> does the same without waiting.
    /// </summary>
    Task CloseAsync();
}
