using System.Collections.Concurrent;
using System.Windows.Threading;
using MMTerminal.Sessions;

namespace MMTerminal.Vault;

/// <summary>
/// Connects SSH sessions to the vault. Called from session threads; anything touching the
/// session store is marshalled to the UI thread, which owns it.
/// </summary>
public sealed class VaultSessionCredentials : ISessionCredentials
{
    private readonly VaultStore _vault;
    private readonly SessionStore _sessions;
    private readonly Dispatcher _ui;
    private readonly ConcurrentDictionary<string, byte> _declined = new();

    public VaultSessionCredentials(VaultStore vault, SessionStore sessions, Dispatcher ui)
    {
        _vault = vault;
        _sessions = sessions;
        _ui = ui;
    }

    public (string? Username, string? Password) Resolve(SessionInfo session)
    {
        var credential = _vault.Find(session.CredentialId);
        return credential is null ? (null, null) : (credential.Username, _vault.GetPasswordForConnection(credential.Id));
    }

    public bool CanSave(SessionInfo session) => !_vault.IsKeyMissing && SavedCopy(session) is not null;

    public bool ShouldOfferSave(SessionInfo session, string password)
    {
        if (_declined.ContainsKey(session.Id) || _vault.IsKeyMissing) return false;
        var saved = SavedCopy(session);
        if (saved is null) return false; // quick connect: nothing to attach the credential to
        return saved.CredentialId is not { } id || _vault.GetPasswordForConnection(id) != password;
    }

    public void Save(SessionInfo session, string username, string password) => _ui.Invoke(() =>
    {
        var saved = _sessions.Sessions.FirstOrDefault(s => s.Id == session.Id);
        if (saved is null) return;
        var existing = _vault.Find(saved.CredentialId);
        var credential = _vault.SaveFromConnection(existing?.Id, existing?.Name ?? $"{username}@{saved.Host}", username, password);
        if (saved.CredentialId != credential.Id)
        {
            var updated = saved.Clone();
            updated.CredentialId = credential.Id;
            _sessions.Upsert(updated);
        }
    });

    public void Decline(SessionInfo session) => _declined[session.Id] = 0;

    private SessionInfo? SavedCopy(SessionInfo session) =>
        _ui.Invoke(() => _sessions.Sessions.FirstOrDefault(s => s.Id == session.Id)?.Clone());
}
