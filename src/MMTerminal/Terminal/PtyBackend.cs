using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MMTerminal.Core;
using static MMTerminal.Native.ConPtyNative;

namespace MMTerminal.Terminal;

/// <summary>Runs a local command line inside a Windows Pseudo Console.</summary>
public sealed class PtyBackend : ITerminalBackend
{
    private readonly string _commandLine;
    private readonly string? _workingDirectory;
    private readonly IDictionary<string, string> _environment;
    private readonly object _writeLock = new();

    private IntPtr _pseudoConsole;
    private IntPtr _process;
    private FileStream? _input;
    private FileStream? _output;
    private ManualResetEvent? _processEvent;
    private RegisteredWaitHandle? _exitWait;
    private int? _exitCode;
    private int _consoleClosed;
    private int _disposed;

    public event Action<string>? Output;
    public event Action<int?>? Exited;

    public PtyBackend(string commandLine, string? workingDirectory, IDictionary<string, string> environment)
    {
        _commandLine = commandLine;
        _workingDirectory = workingDirectory;
        _environment = environment;
    }

    public void Start(int cols, int rows)
    {
        if (!CreatePipe(out var inRead, out var inWrite, IntPtr.Zero, 0))
            throw new Win32Exception();
        if (!CreatePipe(out var outRead, out var outWrite, IntPtr.Zero, 0))
            throw new Win32Exception();

        var attrList = IntPtr.Zero;
        var envBlock = IntPtr.Zero;
        try
        {
            var hr = CreatePseudoConsole(ToCoord(cols, rows), inRead, outWrite, 0, out _pseudoConsole);
            if (hr != 0) throw Marshal.GetExceptionForHR(hr)!;

            var attrSize = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
            attrList = Marshal.AllocHGlobal(attrSize);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
                throw new Win32Exception();
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, _pseudoConsole,
                    IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception();

            var si = new STARTUPINFOEX { lpAttributeList = attrList };
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            // Keeps the child from inheriting our own (possibly redirected) std handles.
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;

            envBlock = Marshal.StringToHGlobalUni(BuildEnvironmentBlock(_environment));
            var cwd = Directory.Exists(_workingDirectory) ? _workingDirectory : null;

            if (!CreateProcessW(null, _commandLine, IntPtr.Zero, IntPtr.Zero, false,
                    EXTENDED_STARTUPINFO_PRESENT | CREATE_UNICODE_ENVIRONMENT, envBlock, cwd, ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), L.F("Não foi possível iniciar: {0}", _commandLine));

            CloseHandle(pi.hThread);
            _process = pi.hProcess;
        }
        catch
        {
            if (_pseudoConsole != IntPtr.Zero) ClosePseudoConsole(_pseudoConsole);
            _pseudoConsole = IntPtr.Zero;
            inWrite.Dispose();
            outRead.Dispose();
            throw;
        }
        finally
        {
            if (attrList != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attrList);
                Marshal.FreeHGlobal(attrList);
            }
            if (envBlock != IntPtr.Zero) Marshal.FreeHGlobal(envBlock);
            // The pseudo console holds its own references to these ends.
            inRead.Dispose();
            outWrite.Dispose();
        }

        _input = new FileStream(inWrite, FileAccess.Write, 1);
        _output = new FileStream(outRead, FileAccess.Read, 1);

        new Thread(ReadLoop) { IsBackground = true, Name = "pty-read" }.Start();

        _processEvent = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(_process, ownsHandle: false) };
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_processEvent, (_, _) => OnProcessExited(), null,
            Timeout.Infinite, executeOnlyOnce: true);
    }

    public void Write(string data)
    {
        var input = _input;
        if (input is null || _disposed != 0) return;
        var bytes = Encoding.UTF8.GetBytes(data);
        lock (_writeLock)
        {
            try
            {
                input.Write(bytes, 0, bytes.Length);
                input.Flush();
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }
    }

    public void Resize(int cols, int rows)
    {
        if (_pseudoConsole == IntPtr.Zero || _consoleClosed != 0 || cols <= 0 || rows <= 0) return;
        ResizePseudoConsole(_pseudoConsole, ToCoord(cols, rows));
    }

    private void ReadLoop()
    {
        var buffer = new byte[64 * 1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        var decoder = Encoding.UTF8.GetDecoder();
        try
        {
            while (true)
            {
                var n = _output!.Read(buffer, 0, buffer.Length);
                if (n <= 0) break;
                var count = decoder.GetChars(buffer, 0, n, chars, 0, flush: false);
                if (count > 0) Output?.Invoke(new string(chars, 0, count));
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }

        if (_disposed == 0) Exited?.Invoke(_exitCode);
    }

    private void OnProcessExited()
    {
        if (GetExitCodeProcess(_process, out var code)) _exitCode = unchecked((int)code);
        // ConPTY keeps the output pipe open until the console is closed; closing it lets ReadLoop drain and finish.
        CloseConsoleOnce();
    }

    private void CloseConsoleOnce()
    {
        if (Interlocked.Exchange(ref _consoleClosed, 1) == 0 && _pseudoConsole != IntPtr.Zero)
            ClosePseudoConsole(_pseudoConsole);
    }

    public void Dispose() => _ = CloseAsync();

    public Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return Task.CompletedTask;
        // ClosePseudoConsole can block while output drains; keep it off the UI thread.
        return Task.Run(() =>
        {
            _exitWait?.Unregister(null);
            if (_process != IntPtr.Zero && _exitCode is null) TerminateProcess(_process, 1);
            CloseConsoleOnce();
            lock (_writeLock) _input?.Dispose();
            _output?.Dispose();
            _processEvent?.Dispose();
            if (_process != IntPtr.Zero) CloseHandle(_process);
        });
    }

    private static COORD ToCoord(int cols, int rows) =>
        new() { X = (short)Math.Clamp(cols, 1, short.MaxValue), Y = (short)Math.Clamp(rows, 1, short.MaxValue) };

    private static string BuildEnvironmentBlock(IDictionary<string, string> env)
    {
        var sb = new StringBuilder();
        foreach (var (key, value) in env.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            sb.Append(key).Append('=').Append(value).Append('\0');
        sb.Append('\0');
        return sb.ToString();
    }
}
