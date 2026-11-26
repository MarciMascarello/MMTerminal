using System.IO;
using MMTerminal.Core;
using MMTerminal.Sessions;
using Renci.SshNet;
using Renci.SshNet.Sftp;

namespace MMTerminal.Sftp;

public sealed record RemoteEntry(string Name, string FullName, bool IsDirectory, bool IsLink, long Size, DateTime Modified, string Permissions);

/// <summary>
/// File access to the server of one SSH tab, over its own SFTP connection that reuses the shell's login.
/// Operations are serialized (one SFTP request stream per session).
/// </summary>
public sealed class SftpSession : IDisposable
{
    private readonly Func<ConnectionInfo?> _connectionFactory;
    private readonly string _host;
    private readonly int _port;
    private readonly KnownHosts _knownHosts;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SftpClient? _client;
    private bool _disposed;

    public SftpSession(Func<ConnectionInfo?> connectionFactory, string host, int port, KnownHosts knownHosts)
    {
        _connectionFactory = connectionFactory;
        _host = host;
        _port = port;
        _knownHosts = knownHosts;
    }

    /// <summary>Folder being shown; starts at the login folder (usually the home directory).</summary>
    public string CurrentPath { get; private set; } = "";

    /// <summary>The login folder, for the "home" button.</summary>
    public string HomePath { get; private set; } = "";

    public async Task<List<RemoteEntry>> ListAsync(string? path, CancellationToken ct = default) =>
        await Locked(async client =>
        {
            var target = string.IsNullOrWhiteSpace(path) ? CurrentPath : path;
            var list = new List<RemoteEntry>();
            await foreach (var f in client.ListDirectoryAsync(target, ct))
            {
                if (f.Name is "." or "..") continue;
                list.Add(ToEntry(f));
            }
            CurrentPath = target;
            return list
                .OrderBy(e => e.IsDirectory ? 0 : 1)
                .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }, ct);

    public Task UploadAsync(string localPath, string remoteDirectory, IProgress<long>? progress, CancellationToken ct = default) =>
        Locked(client => UploadCoreAsync(client, localPath, remoteDirectory, progress, ct), ct);

    public Task DownloadAsync(RemoteEntry entry, string localPath, IProgress<long>? progress, CancellationToken ct = default) =>
        Locked(client => DownloadCoreAsync(client, entry, localPath, progress, ct), ct);

    public Task CreateDirectoryAsync(string path, CancellationToken ct = default) =>
        Locked(client => client.CreateDirectoryAsync(path, ct), ct);

    public Task RenameAsync(string from, string to, CancellationToken ct = default) =>
        Locked(client => client.RenameFileAsync(from, to, ct), ct);

    public Task DeleteAsync(RemoteEntry entry, CancellationToken ct = default) =>
        Locked(client => DeleteCoreAsync(client, entry, ct), ct);

    /// <summary>Joins a remote folder and a name with '/' (the server's separator, whatever the client OS).</summary>
    public static string Combine(string directory, string name) =>
        directory.EndsWith('/') ? directory + name : directory + "/" + name;

    public static string ParentOf(string path)
    {
        var trimmed = path.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash <= 0 ? "/" : trimmed[..slash];
    }

    // ---- Internals ----

    private async Task<T> Locked<T>(Func<SftpClient, Task<T>> action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await action(await EnsureConnectedAsync(ct));
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task Locked(Func<SftpClient, Task> action, CancellationToken ct) =>
        Locked<bool>(async client =>
        {
            await action(client);
            return true;
        }, ct);

    private async Task<SftpClient> EnsureConnectedAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_client is { IsConnected: true }) return _client;

        _client?.Dispose();
        var info = _connectionFactory() ?? throw new InvalidOperationException(L.T("A sessão SSH ainda não fez login."));
        var client = new SftpClient(info);
        // The shell already verified this server; accept only that exact key.
        client.HostKeyReceived += (_, e) =>
            e.CanTrust = _knownHosts.Check(_host, _port, e.HostKeyName, e.FingerPrintSHA256) == HostKeyStatus.Trusted;
        await client.ConnectAsync(ct);
        _client = client;
        if (HomePath.Length == 0) HomePath = client.WorkingDirectory;
        if (CurrentPath.Length == 0) CurrentPath = HomePath;
        return client;
    }

    private static async Task UploadCoreAsync(SftpClient client, string localPath, string remoteDirectory, IProgress<long>? progress, CancellationToken ct)
    {
        var name = Path.GetFileName(localPath.TrimEnd('\\', '/'));
        var target = Combine(remoteDirectory, name);

        if (Directory.Exists(localPath))
        {
            if (!await client.ExistsAsync(target, ct)) await client.CreateDirectoryAsync(target, ct);
            foreach (var child in Directory.EnumerateFileSystemEntries(localPath))
                await UploadCoreAsync(client, child, target, progress, ct);
            return;
        }

        await using var stream = File.OpenRead(localPath);
        var reporter = progress is null ? null : new Progress<UploadFileProgressReport>(r => progress.Report((long)r.TotalBytesUploaded));
        await client.UploadFileAsync(stream, target, reporter, ct);
    }

    private static async Task DownloadCoreAsync(SftpClient client, RemoteEntry entry, string localPath, IProgress<long>? progress, CancellationToken ct)
    {
        if (entry.IsDirectory)
        {
            Directory.CreateDirectory(localPath);
            await foreach (var f in client.ListDirectoryAsync(entry.FullName, ct))
            {
                if (f.Name is "." or "..") continue;
                await DownloadCoreAsync(client, ToEntry(f), Path.Combine(localPath, f.Name), progress, ct);
            }
            return;
        }

        await using var stream = File.Create(localPath);
        var reporter = progress is null ? null : new Progress<DownloadFileProgressReport>(r => progress.Report((long)r.TotalBytesDownloaded));
        await client.DownloadFileAsync(entry.FullName, stream, reporter, ct);
    }

    private static async Task DeleteCoreAsync(SftpClient client, RemoteEntry entry, CancellationToken ct)
    {
        if (entry.IsDirectory && !entry.IsLink)
        {
            await foreach (var f in client.ListDirectoryAsync(entry.FullName, ct))
            {
                if (f.Name is "." or "..") continue;
                await DeleteCoreAsync(client, ToEntry(f), ct);
            }
            await client.DeleteDirectoryAsync(entry.FullName, ct);
        }
        else
        {
            await client.DeleteFileAsync(entry.FullName, ct);
        }
    }

    private static RemoteEntry ToEntry(ISftpFile f) =>
        new(f.Name, f.FullName, f.IsDirectory, f.IsSymbolicLink, f.Length, f.LastWriteTime, Permissions(f));

    private static string Permissions(ISftpFile f)
    {
        char Bit(bool on, char c) => on ? c : '-';
        return string.Concat(
            f.IsDirectory ? 'd' : f.IsSymbolicLink ? 'l' : '-',
            Bit(f.OwnerCanRead, 'r'), Bit(f.OwnerCanWrite, 'w'), Bit(f.OwnerCanExecute, 'x'),
            Bit(f.GroupCanRead, 'r'), Bit(f.GroupCanWrite, 'w'), Bit(f.GroupCanExecute, 'x'),
            Bit(f.OthersCanRead, 'r'), Bit(f.OthersCanWrite, 'w'), Bit(f.OthersCanExecute, 'x'));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var client = _client;
        _client = null;
        Task.Run(() =>
        {
            try
            {
                if (client?.IsConnected == true) client.Disconnect();
                client?.Dispose();
            }
            catch { }
        });
    }
}
