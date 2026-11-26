namespace MMTerminal.Sessions;

/// <summary>How a connection gets and stores saved credentials. Called from background threads.</summary>
public interface ISessionCredentials
{
    /// <summary>Username and password saved for this session, if any.</summary>
    (string? Username, string? Password) Resolve(SessionInfo session);

    /// <summary>True when the session is a saved one, so a password could be stored for it.</summary>
    bool CanSave(SessionInfo session);

    /// <summary>True when it makes sense to ask "save this password?" after a successful typed login.</summary>
    bool ShouldOfferSave(SessionInfo session, string password);

    /// <summary>Saves (or updates) the password in the vault and links it to the saved session.</summary>
    void Save(SessionInfo session, string username, string password);

    /// <summary>The user said no; do not ask again for this session while the app runs.</summary>
    void Decline(SessionInfo session);
}
