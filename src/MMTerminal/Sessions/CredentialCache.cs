using System.Collections.Concurrent;

namespace MMTerminal.Sessions;

/// <summary>
/// Passwords typed during this run, so reconnecting or duplicating a tab does not ask again.
/// Memory only; cleared when the app closes. Persistent storage is the vault's job.
/// </summary>
public static class CredentialCache
{
    private static readonly ConcurrentDictionary<string, string> Passwords = new(StringComparer.OrdinalIgnoreCase);

    public static string? Get(string user, string host, int port) =>
        Passwords.TryGetValue(Key(user, host, port), out var p) ? p : null;

    public static void Set(string user, string host, int port, string password) =>
        Passwords[Key(user, host, port)] = password;

    public static void Forget(string user, string host, int port) =>
        Passwords.TryRemove(Key(user, host, port), out _);

    private static string Key(string user, string host, int port) => $"{user}@{host}:{port}";
}
