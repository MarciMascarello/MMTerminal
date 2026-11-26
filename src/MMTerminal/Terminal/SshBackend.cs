using System.Net.Sockets;
using System.Text;
using MMTerminal.Core;
using MMTerminal.Sessions;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace MMTerminal.Terminal;

/// <summary>
/// An interactive SSH shell. Everything the user has to answer (login, password, key passphrase,
/// unknown host key) is asked inside the terminal itself, the way PuTTY and MobaXterm do it.
/// When the session ends the tab stays open and R reconnects.
/// </summary>
public sealed class SshBackend : ITerminalBackend
{
    private const int MaxPasswordAttempts = 3;
    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan InteractiveTimeout = TimeSpan.FromMinutes(3);

    /// <summary>Typed something and nothing came back for this long: check that the server is still there.</summary>
    private static readonly TimeSpan SilenceBeforeProbe = TimeSpan.FromSeconds(5);

    /// <summary>How long the server has to answer that check before the connection counts as lost.</summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    private enum State { Idle, Connecting, Connected, Ended, Disposed }

    private readonly SessionInfo _session;
    private readonly KnownHosts _knownHosts;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _disposeCts = new();

    private State _state = State.Idle;
    private LinePrompt? _prompt;
    private SshClient? _client;
    private ShellStream? _stream;
    private int _cols = 80;
    private int _rows = 24;

    /// <summary>Counts connections; a stale one (its pump or error handler finishing late) cannot end a newer one.</summary>
    private int _generation;

    /// <summary>When input was sent with no output since (0 = none pending), and whether a liveness check is running.</summary>
    private long _inputPendingSince;
    private bool _probing;

    public event Action<string>? Output;

    /// <summary>
    /// The tab outlives the connection (R reconnects), so this fires only when the user asks to close
    /// an ended session with Ctrl+D.
    /// </summary>
    public event Action<int?>? Exited;

    private readonly ISessionCredentials? _credentials;

    /// <summary>What authenticated the shell, so side channels (SFTP) can log in the same way without asking.</summary>
    private sealed record Login(string User, IPrivateKeySource? Key, string? Password);

    private Login? _login;

    /// <summary>The shell is up (raised on a background thread).</summary>
    public event Action? Connected;

    public SessionInfo Session => _session;

    /// <summary>
    /// Connection settings for another channel to the same server (SFTP), reusing the credentials
    /// that worked for the shell. Null until the shell has logged in once.
    /// </summary>
    public ConnectionInfo? CreateSideConnectionInfo()
    {
        Login? login;
        lock (_gate) login = _login;
        if (login is null) return null;

        var methods = new List<AuthenticationMethod>();
        if (login.Key is not null) methods.Add(new PrivateKeyAuthenticationMethod(login.User, login.Key));
        if (login.Password is not null)
        {
            methods.Add(new PasswordAuthenticationMethod(login.User, login.Password));
            var kbd = new KeyboardInteractiveAuthenticationMethod(login.User);
            kbd.AuthenticationPrompt += (_, e) =>
            {
                foreach (var p in e.Prompts) p.Response = p.IsEchoed ? "" : login.Password;
            };
            methods.Add(kbd);
        }
        if (methods.Count == 0) methods.Add(new NoneAuthenticationMethod(login.User));
        return new ConnectionInfo(_session.Host, _session.Port, login.User, methods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
    }

    /// <summary>
    /// Runs in a separate exec channel of the same connection. OpenSSH starts every channel of a connection
    /// from the same sshd process, so the interactive shell is a sibling of this command: find it, descend to
    /// its deepest descendant (after "sudo su -" that is root's shell) and read its working folder. When the
    /// deepest one is not readable (another user's process), fall back to the login shell. Linux (/proc) only.
    /// </summary>
    private const string ShellDirectoryScript =
        "p=$PPID; for c in $(ps -o pid= --ppid \"$p\" 2>/dev/null); do " +
        "[ \"$c\" = \"$$\" ] && continue; d=$c; " +
        "while n=$(ps -o pid= --ppid \"$d\" 2>/dev/null | head -n1 | tr -d ' '); [ -n \"$n\" ]; do d=$n; done; " +
        "readlink \"/proc/$d/cwd\" 2>/dev/null || readlink \"/proc/$c/cwd\" 2>/dev/null; break; done";

    /// <summary>The folder the interactive shell is in right now, or null when it cannot be told.</summary>
    public Task<string?> QueryShellDirectoryAsync()
    {
        SshClient? client;
        lock (_gate) client = _state == State.Connected ? _client : null;
        if (client is null) return Task.FromResult<string?>(null);

        return Task.Run(() =>
        {
            try
            {
                using var command = client.CreateCommand(ShellDirectoryScript);
                command.CommandTimeout = TimeSpan.FromSeconds(5);
                var line = command.Execute().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                return line is not null && line.StartsWith('/') ? line : null;
            }
            catch (Exception ex) when (ex is SshException or SocketException or ObjectDisposedException or InvalidOperationException)
            {
                return null;
            }
        });
    }

    public SshBackend(SessionInfo session, KnownHosts knownHosts, ISessionCredentials? credentials = null)
    {
        _session = session;
        _knownHosts = knownHosts;
        _credentials = credentials;
    }

    public void Start(int cols, int rows)
    {
        _cols = cols;
        _rows = rows;
        BeginConnect();
    }

    public void Write(string data)
    {
        LinePrompt? prompt;
        ShellStream? stream;
        State state;
        lock (_gate)
        {
            prompt = _prompt;
            stream = _stream;
            state = _state;
        }

        if (prompt is not null)
        {
            FeedPrompt(prompt, data);
        }
        else if (state == State.Connected && stream is not null)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(data);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SshException or SocketException or InvalidOperationException) { }
            NoteInput();
        }
        else if (state == State.Ended && data is "r" or "R")
        {
            BeginConnect();
        }
        else if (state == State.Ended && data == "\x04") // Ctrl+D
        {
            Exited?.Invoke(0);
        }
    }

    public void Resize(int cols, int rows)
    {
        _cols = cols;
        _rows = rows;
        ShellStream? stream;
        lock (_gate) stream = _stream;
        try { stream?.ChangeWindowSize((uint)cols, (uint)rows, 0, 0); }
        catch (Exception ex) when (ex is ObjectDisposedException or SshException or InvalidOperationException) { }
    }

    private void BeginConnect()
    {
        lock (_gate)
        {
            if (_state is State.Connecting or State.Connected or State.Disposed) return;
            _state = State.Connecting;
        }
        Task.Run(RunSessionAsync);
    }

    private async Task RunSessionAsync()
    {
        int generation;
        lock (_gate) generation = ++_generation;
        var host = _session.Host;
        var port = _session.Port;
        try
        {
            Emit($"\x1b[90m{L.F("Conectando a {0}:{1}…", host, port)}\x1b[0m\r\n");

            var (savedUser, savedPassword) = _credentials?.Resolve(_session) ?? (null, null);

            var user = string.IsNullOrWhiteSpace(_session.Username) ? savedUser : _session.Username;
            if (string.IsNullOrWhiteSpace(user))
            {
                user = ReadLine("login as: ", echo: true)?.Trim();
                if (string.IsNullOrEmpty(user)) return;
            }

            var keySource = LoadPrivateKey(savedPassword);
            if (keySource is null && !string.IsNullOrEmpty(_session.PrivateKeyPath)) return; // passphrase cancelled

            var password = savedPassword ?? CredentialCache.Get(user, host, port);
            string? typedPassword = null; // answered through keyboard-interactive
            var promptedPassword = false; // answered through our own "password:" prompt

            for (var attempt = 0; ; attempt++)
            {
                var client = new SshClient(new ConnectionInfo(host, port, user,
                    BuildAuthMethods(user, keySource, password, p => typedPassword = p).ToArray())
                {
                    // Also bounds how long SSH.NET waits while the user answers prompts, so keep it generous;
                    // reaching the server is bounded separately below.
                    Timeout = InteractiveTimeout,
                });
                client.KeepAliveInterval = TimeSpan.FromSeconds(30);
                // A broken socket (reset, TCP gave up) ends the session instead of leaving the read blocked.
                client.ErrorOccurred += (_, e) =>
                {
                    if (e.Exception is SshConnectionException or SocketException or ObjectDisposedException)
                        LoseConnection(generation, L.F("[conexão perdida: {0}]", e.Exception.Message));
                };
                lock (_gate) _client = client;

                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
                connectCts.CancelAfter(ReachTimeout);
                client.HostKeyReceived += (_, e) =>
                {
                    connectCts.CancelAfter(Timeout.InfiniteTimeSpan); // server reached; the user may take their time now
                    VerifyHostKey(host, port, e);
                };

                try
                {
                    await client.ConnectAsync(connectCts.Token);
                    break;
                }
                catch (SshAuthenticationException) when (attempt < MaxPasswordAttempts)
                {
                    client.Dispose();
                    if (password is not null || typedPassword is not null)
                    {
                        CredentialCache.Forget(user, host, port);
                        Emit($"\x1b[31m{L.T("Acesso negado.")}\x1b[0m\r\n");
                    }
                    typedPassword = null;
                    password = ReadLine($"{user}@{host}'s password: ", echo: false);
                    if (password is null) return;
                    promptedPassword = true;
                }
            }

            var accepted = password ?? typedPassword;
            if (accepted is not null) CredentialCache.Set(user, host, port, accepted);

            var typed = promptedPassword ? password : typedPassword;
            if (typed is not null) OfferToSave(user, typed, replacing: savedPassword is not null);

            ShellStream stream;
            lock (_gate)
            {
                if (_state == State.Disposed || _client is null) return;
                stream = _client.CreateShellStream("xterm-256color", (uint)_cols, (uint)_rows, 0, 0, 64 * 1024);
                _stream = stream;
                _state = State.Connected;
                _login = new Login(user, keySource, accepted);
                _inputPendingSince = 0;
            }
            Connected?.Invoke();
            // The size may have changed while we were authenticating.
            stream.ChangeWindowSize((uint)_cols, (uint)_rows, 0, 0);
            PumpOutput(stream);
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!_disposeCts.IsCancellationRequested)
            {
                Log.Error($"SSH {host}:{port}", ex);
                Emit($"\r\n\x1b[31m{DescribeError(ex)}\x1b[0m\r\n");
            }
        }
        finally
        {
            EndSession(generation);
        }
    }

    private void PumpOutput(ShellStream stream)
    {
        var buffer = new byte[64 * 1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        var decoder = Encoding.UTF8.GetDecoder();
        try
        {
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                Interlocked.Exchange(ref _inputPendingSince, 0);
                var count = decoder.GetChars(buffer, 0, n, chars, 0, flush: false);
                if (count > 0) Emit(new string(chars, 0, count));
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SshException or SocketException) { }
    }

    /// <summary>Ends connection number <paramref name="generation"/>; does nothing if it already ended.</summary>
    private void EndSession(int generation, string? reason = null)
    {
        ShellStream? stream;
        SshClient? client;
        lock (_gate)
        {
            if (generation != _generation || _state is State.Ended or State.Idle) return;
            stream = _stream;
            client = _client;
            _stream = null;
            _client = null;
            _prompt = null;
            if (_state == State.Disposed) return;
            _state = State.Ended;
        }
        if (reason is not null) Emit($"\r\n\x1b[31m{reason}\x1b[0m");
        Emit($"\r\n\x1b[90m{L.T("[sessão encerrada] R reconecta · Ctrl+D fecha a aba")}\x1b[0m\r\n");
        // A dead connection can make a polite disconnect wait; never hold the caller for it.
        Task.Run(() => DisposeQuietly(stream, client));
    }

    // ---- Liveness ----
    // SSH.NET's keep-alive is an IGNORE message, which gets no answer: it only notices a dead server when TCP gives
    // up, which can take many minutes (or never, behind some firewalls). Meanwhile the tab looks connected and
    // swallows every key, Ctrl+D included. So when the user types and nothing comes back, ask for an answer.

    private void NoteInput()
    {
        var now = Environment.TickCount64;
        if (Interlocked.CompareExchange(ref _inputPendingSince, now, 0) != 0) return; // already waiting on earlier input
        int generation;
        lock (_gate) generation = _generation;
        _ = Task.Delay(SilenceBeforeProbe).ContinueWith(_ =>
        {
            if (Interlocked.Read(ref _inputPendingSince) == now) Probe(generation);
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// Opens a channel running ":" (a no-op): the server must answer. A reply of any kind, even a refusal, means
    /// it is alive; silence or a broken connection means it is gone.
    /// </summary>
    private void Probe(int generation)
    {
        SshClient? client;
        lock (_gate)
        {
            if (_probing || generation != _generation || _state != State.Connected || _client is null) return;
            client = _client;
            _probing = true;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var run = Task.Run(() =>
                {
                    using var command = client.CreateCommand(":");
                    command.CommandTimeout = ProbeTimeout;
                    command.Execute();
                });
                var finished = await Task.WhenAny(run, Task.Delay(ProbeTimeout)) == run;
                var lost = !finished || run.Exception?.InnerException is SshConnectionException or SocketException
                    or ObjectDisposedException or SshOperationTimeoutException;
                if (lost)
                {
                    Log.Info($"SSH {_session.Host}:{_session.Port}: sem resposta do servidor, conexão perdida");
                    LoseConnection(generation, L.T("[conexão perdida — o servidor não responde]"));
                }
                else
                {
                    // Alive: whatever was typed simply produced no output (a password prompt, a busy program).
                    Interlocked.Exchange(ref _inputPendingSince, 0);
                }
            }
            finally
            {
                lock (_gate) _probing = false;
            }
        });
    }

    private void LoseConnection(int generation, string reason)
    {
        lock (_gate)
            if (generation != _generation || _state != State.Connected) return;
        EndSession(generation, reason);
    }

    private IEnumerable<AuthenticationMethod> BuildAuthMethods(
        string user, IPrivateKeySource? key, string? password, Action<string> onPasswordTyped)
    {
        if (key is not null) yield return new PrivateKeyAuthenticationMethod(user, key);
        if (password is not null) yield return new PasswordAuthenticationMethod(user, password);

        // Many servers ask for the password through keyboard-interactive; answer it in the terminal.
        var kbd = new KeyboardInteractiveAuthenticationMethod(user);
        kbd.AuthenticationPrompt += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Instruction)) Emit(e.Instruction.TrimEnd() + "\r\n");
            foreach (var p in e.Prompts)
            {
                if (!p.IsEchoed && password is not null)
                {
                    p.Response = password;
                    continue;
                }
                var answer = ReadLine(p.Request, p.IsEchoed) ?? "";
                if (!p.IsEchoed) onPasswordTyped(answer);
                p.Response = answer;
            }
        };
        yield return kbd;
    }

    /// <summary>MobaXterm-style "save password?" after a login that needed a typed password.</summary>
    private void OfferToSave(string user, string password, bool replacing)
    {
        if (_credentials is null || !_credentials.ShouldOfferSave(_session, password)) return;
        var question = replacing
            ? L.T("A senha salva no cofre não funcionou. Atualizar com a que você digitou? (s/n) ")
            : L.T("Salvar esta senha no cofre do Mᴹ Terminal? (s/n) ");
        var answer = ReadLine($"\x1b[36m{question}\x1b[0m", echo: true)?.Trim().ToLowerInvariant();
        if (IsYes(answer))
        {
            try
            {
                _credentials.Save(_session, user, password);
                Emit($"\x1b[90m{L.T("Senha salva no cofre.")}\x1b[0m\r\n");
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao salvar a senha no cofre", ex);
                Emit($"\x1b[31m{L.F("Não foi possível salvar no cofre: {0}", ex.Message)}\x1b[0m\r\n");
            }
        }
        else
        {
            _credentials.Decline(_session);
        }
    }

    /// <summary>
    /// Loads the configured key, trying the saved password as passphrase before asking.
    /// Null when there is no key or the user cancelled.
    /// </summary>
    private IPrivateKeySource? LoadPrivateKey(string? savedPassphrase)
    {
        var path = _session.PrivateKeyPath;
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = Environment.ExpandEnvironmentVariables(path);

        try
        {
            return new PrivateKeyFile(path);
        }
        catch (SshPassPhraseNullOrEmptyException)
        {
        }

        if (savedPassphrase is not null)
        {
            try
            {
                return new PrivateKeyFile(path, savedPassphrase);
            }
            catch (SshException)
            {
            }
        }

        for (var attempt = 0; attempt < MaxPasswordAttempts; attempt++)
        {
            var passphrase = ReadLine(L.F("Passphrase da chave \"{0}\": ", System.IO.Path.GetFileName(path)), echo: false);
            if (passphrase is null) return null;
            try
            {
                return new PrivateKeyFile(path, passphrase);
            }
            catch (SshException)
            {
                Emit($"\x1b[31m{L.T("Passphrase incorreta.")}\x1b[0m\r\n");
            }
        }
        return null;
    }

    private void VerifyHostKey(string host, int port, HostKeyEventArgs e)
    {
        var type = e.HostKeyName;
        var fingerprint = e.FingerPrintSHA256;
        switch (_knownHosts.Check(host, port, type, fingerprint))
        {
            case HostKeyStatus.Trusted:
                e.CanTrust = true;
                return;

            case HostKeyStatus.Unknown:
                Emit($"\x1b[33m{L.F("Primeira conexão com {0}:{1}.", host, port)}\x1b[0m\r\n" +
                     L.F("Chave do servidor: {0}", $"{type} SHA256:{fingerprint}") + "\r\n");
                var answer = ReadLine(L.T("Confiar nesta chave e continuar? (s/n) "), echo: true)?.Trim().ToLowerInvariant();
                e.CanTrust = IsYes(answer);
                break;

            case HostKeyStatus.Changed:
                Emit($"\x1b[1;31m{L.T("@@@ ATENÇÃO: A CHAVE DO SERVIDOR MUDOU! @@@")}\x1b[0m\r\n" +
                     L.T("Isso pode ser uma reinstalação do servidor — ou alguém interceptando a conexão.") + "\r\n" +
                     L.F("Nova chave: {0}", $"{type} SHA256:{fingerprint}") + "\r\n");
                var confirm = ReadLine(L.T("Digite \"aceitar\" para substituir a chave salva (Enter cancela): "), echo: true)?.Trim();
                // The word the prompt asks for is translated too; the Portuguese one always works.
                e.CanTrust = string.Equals(confirm, "aceitar", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(confirm, L.T("aceitar"), StringComparison.OrdinalIgnoreCase);
                break;
        }

        if (e.CanTrust) _knownHosts.Trust(host, port, type, fingerprint);
        else Emit($"\x1b[31m{L.T("Conexão cancelada: chave do servidor não confiada.")}\x1b[0m\r\n");
    }

    /// <summary>(s/n) answers: Portuguese, Italian and English "yes" all count.</summary>
    private static bool IsYes(string? answer) => answer is "s" or "sim" or "si" or "sì" or "y" or "yes";

    // ---- In-terminal line prompts ----

    private sealed class LinePrompt(bool echo)
    {
        public readonly bool Echo = echo;
        public readonly StringBuilder Buffer = new();
        public readonly TaskCompletionSource<string?> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Blocks the (background) session thread until the user answers. Null = cancelled (Ctrl+C / closed).</summary>
    private string? ReadLine(string text, bool echo)
    {
        var prompt = new LinePrompt(echo);
        lock (_gate)
        {
            if (_state == State.Disposed) return null;
            _prompt = prompt;
        }
        Emit(text);
        try
        {
            prompt.Done.Task.Wait(_disposeCts.Token);
            return prompt.Done.Task.Result;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            lock (_gate)
                if (ReferenceEquals(_prompt, prompt)) _prompt = null;
        }
    }

    private void FeedPrompt(LinePrompt prompt, string data)
    {
        if (data.StartsWith('\x1b')) return; // arrows, function keys...
        foreach (var ch in data)
        {
            switch (ch)
            {
                case '\r':
                case '\n':
                    Emit("\r\n");
                    prompt.Done.TrySetResult(prompt.Buffer.ToString());
                    return;
                case '\x03': // Ctrl+C
                    Emit("^C\r\n");
                    prompt.Done.TrySetResult(null);
                    return;
                case '\x04' when prompt.Buffer.Length == 0: // Ctrl+D on an empty answer = EOF, like a shell
                    Emit("\r\n");
                    prompt.Done.TrySetResult(null);
                    return;
                case '\x7f':
                case '\b':
                    if (prompt.Buffer.Length > 0)
                    {
                        prompt.Buffer.Length--;
                        if (prompt.Echo) Emit("\b \b");
                    }
                    break;
                case '\x15': // Ctrl+U clears the line
                    if (prompt.Echo) Emit(string.Concat(Enumerable.Repeat("\b \b", prompt.Buffer.Length)));
                    prompt.Buffer.Clear();
                    break;
                default:
                    if (char.IsControl(ch)) break;
                    prompt.Buffer.Append(ch);
                    if (prompt.Echo) Emit(ch.ToString());
                    break;
            }
        }
    }

    private void Emit(string text) => Output?.Invoke(text);

    private static string DescribeError(Exception ex) => ex switch
    {
        SocketException se when se.SocketErrorCode == SocketError.HostNotFound => L.T("Host não encontrado (DNS)."),
        SocketException se when se.SocketErrorCode == SocketError.ConnectionRefused => L.T("Conexão recusada — a porta está fechada?"),
        SocketException se when se.SocketErrorCode == SocketError.TimedOut => L.T("Tempo esgotado ao conectar."),
        SshOperationTimeoutException or OperationCanceledException => L.T("Tempo esgotado ao conectar."),
        SshAuthenticationException => L.T("Falha na autenticação."),
        SshConnectionException sce => L.F("Conexão encerrada pelo servidor: {0}", sce.Message),
        _ => ex.Message,
    };

    private static void DisposeQuietly(ShellStream? stream, SshClient? client)
    {
        try { stream?.Dispose(); } catch { }
        try
        {
            if (client?.IsConnected == true) client.Disconnect();
            client?.Dispose();
        }
        catch { }
    }

    public void Dispose() => _ = CloseAsync();

    /// <summary>
    /// Sends SSH_MSG_DISCONNECT and closes the socket: the server ends the shell (SIGHUP) and records
    /// the logout, same as typing exit — but it also works when a program is running at the prompt.
    /// </summary>
    public Task CloseAsync()
    {
        ShellStream? stream;
        SshClient? client;
        lock (_gate)
        {
            if (_state == State.Disposed) return Task.CompletedTask;
            _state = State.Disposed;
            _prompt?.Done.TrySetResult(null);
            stream = _stream;
            client = _client;
            _stream = null;
            _client = null;
        }
        _disposeCts.Cancel();
        return Task.Run(() => DisposeQuietly(stream, client));
    }
}
