using System.IO;
using System.Text.Json;
using MMTerminal.Core;

namespace MMTerminal.Sessions;

public enum HostKeyStatus
{
    Trusted,
    Unknown,
    Changed,
}

/// <summary>Remembered SSH host keys (SHA256 fingerprints), keyed by host, port and key type.</summary>
public sealed class KnownHosts
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _entries;

    public static KnownHosts Instance { get; } = new(Path.Combine(AppPaths.DataDir, "known_hosts.json"));

    private KnownHosts(string path)
    {
        _path = path;
        _entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(path))
                foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new())
                    _entries[k] = v;
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ler known_hosts.json", ex);
        }
    }

    public HostKeyStatus Check(string host, int port, string keyType, string fingerprint)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(Key(host, port, keyType), out var saved)) return HostKeyStatus.Unknown;
            return saved == fingerprint ? HostKeyStatus.Trusted : HostKeyStatus.Changed;
        }
    }

    public void Trust(string host, int port, string keyType, string fingerprint)
    {
        lock (_gate)
        {
            _entries[Key(host, port, keyType)] = fingerprint;
            try
            {
                File.WriteAllText(_path, JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                Log.Error("Falha ao salvar known_hosts.json", ex);
            }
        }
    }

    private static string Key(string host, int port, string keyType) => $"{host}:{port} {keyType}";
}
