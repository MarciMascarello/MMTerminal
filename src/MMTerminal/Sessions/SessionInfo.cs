using System.Text.Json.Serialization;

namespace MMTerminal.Sessions;

public enum SessionKind
{
    Ssh,
    Rdp,
}

/// <summary>A saved connection. Passwords are never stored here; sessions point at a vault credential instead.</summary>
public sealed class SessionInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";

    /// <summary>Folder path with '/' separators, e.g. "Clientes/ACME". Empty = root.</summary>
    public string Folder { get; set; } = "";

    public SessionKind Kind { get; set; } = SessionKind.Ssh;

    /// <summary>Position inside its folder (user-arranged). Ties, e.g. old data where all are 0, fall back to the name.</summary>
    public double Order { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string? Username { get; set; }
    public string? PrivateKeyPath { get; set; }

    /// <summary>Vault credential used to log in (password, or the key's passphrase). Null = ask.</summary>
    public string? CredentialId { get; set; }

    /// <summary>
    /// RDP: authenticate with NLA (CredSSP) before the session starts. Windows servers usually require it;
    /// Linux xrdp servers usually work better without it (login happens on their own screen).
    /// </summary>
    public bool RdpNla { get; set; } = true;

    /// <summary>
    /// RDP: send no password and let Windows ask for it when connecting. For servers with the policy
    /// "Always prompt for password upon connection", which reject any password the client supplies itself.
    /// </summary>
    public bool RdpPasswordByWindows { get; set; }

    /// <summary>
    /// RDP: local drives shared with the server (its File Explorer shows them as "C on &lt;this PC&gt;").
    /// Null = none; "*" = all, including drives plugged in later; otherwise drive letters, e.g. "C,D".
    /// </summary>
    public string? RdpDrives { get; set; }

    [JsonIgnore] public string Badge => Kind == SessionKind.Rdp ? "RDP" : "SSH";
    [JsonIgnore] public string BadgeColor => Kind == SessionKind.Rdp ? "#B7791F" : "#1F8F7A";

    [JsonIgnore] public int DefaultPort => DefaultPortFor(Kind);

    /// <summary>"user@host:port", leaving out what is empty or default.</summary>
    [JsonIgnore]
    public string Target =>
        (string.IsNullOrEmpty(Username) ? "" : Username + "@") + Host + (Port == DefaultPort ? "" : ":" + Port);

    public static int DefaultPortFor(SessionKind kind) => kind == SessionKind.Rdp ? 3389 : 22;

    public SessionInfo Clone() => (SessionInfo)MemberwiseClone();

    /// <summary>
    /// Parses a quick-connect string: "[user@]host[:port]" for SSH, or with an "rdp:" / "rdp://" prefix
    /// for remote desktop. Returns null when there is no host.
    /// </summary>
    public static SessionInfo? ParseQuick(string text)
    {
        text = text.Trim();
        var kind = SessionKind.Ssh;
        foreach (var prefix in new[] { "rdp://", "rdp:" })
        {
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            kind = SessionKind.Rdp;
            text = text[prefix.Length..].Trim();
            break;
        }
        if (text.Length == 0) return null;

        string? user = null;
        var at = text.LastIndexOf('@');
        if (at >= 0)
        {
            user = text[..at];
            text = text[(at + 1)..];
        }

        var port = DefaultPortFor(kind);
        // Bracketed IPv6 "[::1]:22", or a single colon for "host:port".
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            if (close < 0) return null;
            var rest = text[(close + 1)..];
            text = text[1..close];
            if (rest.StartsWith(':') && !int.TryParse(rest[1..], out port)) return null;
        }
        else if (text.Count(c => c == ':') == 1)
        {
            var colon = text.IndexOf(':');
            if (!int.TryParse(text[(colon + 1)..], out port)) return null;
            text = text[..colon];
        }

        if (text.Length == 0 || port is <= 0 or > 65535) return null;
        return new SessionInfo
        {
            Name = (string.IsNullOrEmpty(user) ? "" : user + "@") + text,
            Kind = kind,
            Host = text,
            Port = port,
            Username = string.IsNullOrEmpty(user) ? null : user,
        };
    }
}
