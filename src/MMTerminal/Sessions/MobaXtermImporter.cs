using System.IO;
using System.Text;

namespace MMTerminal.Sessions;

/// <summary>
/// Reads a MobaXterm session export (.mxtsessions). The format is an INI file:
/// <code>
/// [Bookmarks_3]
/// SubRep=Clientes\ACME
/// ImgNum=41
/// web01=#109#0%10.0.0.5%22%root%%-1%-1%...
/// </code>
/// Each value starts with "#type#" followed by '%'-separated fields: 1 = host, 2 = port, 3 = user,
/// and for SSH field 14 = private key path.
/// </summary>
public static class MobaXtermImporter
{
    private const int MobaSsh = 109;
    private const int MobaRdp = 91;
    private const int SshKeyField = 14;

    public sealed record Result(List<SessionInfo> Sessions, List<string> Folders, int Unsupported);

    public static Result Import(string file)
    {
        var sessions = new List<SessionInfo>();
        var folders = new List<string>();
        var unsupported = 0;
        var folder = "";
        var inBookmarks = false;

        foreach (var raw in ReadText(file).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';')) continue;

            if (line.StartsWith('['))
            {
                inBookmarks = line.StartsWith("[Bookmarks", StringComparison.OrdinalIgnoreCase);
                folder = "";
                continue;
            }
            if (!inBookmarks) continue;

            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq];
            var value = line[(eq + 1)..];

            if (key.Equals("SubRep", StringComparison.OrdinalIgnoreCase))
            {
                folder = SessionStore.NormalizeFolder(Unescape(value));
                if (folder.Length > 0) folders.Add(folder);
                continue;
            }
            if (key.Equals("ImgNum", StringComparison.OrdinalIgnoreCase) || !value.StartsWith('#')) continue;

            var session = ParseEntry(Unescape(key), value, folder);
            if (session is null) unsupported++;
            else sessions.Add(session);
        }
        return new Result(sessions, folders, unsupported);
    }

    private static SessionInfo? ParseEntry(string name, string value, string folder)
    {
        // "#109#0%host%22%user%..." -> ["", "109", "0%host%22%user%...", ...]
        var parts = value.Split('#');
        if (parts.Length < 3 || !int.TryParse(parts[1], out var type)) return null;

        var kind = type switch
        {
            MobaSsh => SessionKind.Ssh,
            MobaRdp => SessionKind.Rdp,
            _ => (SessionKind?)null,
        };
        if (kind is null) return null;

        var fields = parts[2].Split('%');
        string Field(int i) => i < fields.Length ? Unescape(fields[i]).Trim() : "";

        var host = Field(1);
        if (host.Length == 0) return null;
        var port = int.TryParse(Field(2), out var p) && p is > 0 and <= 65535 ? p : SessionInfo.DefaultPortFor(kind.Value);
        var user = Field(3);

        string? key = null;
        if (kind == SessionKind.Ssh)
        {
            var k = ExpandMobaPath(Field(SshKeyField));
            if (k.Length > 0 && (k.Contains('\\') || k.Contains('/'))) key = k;
        }

        return new SessionInfo
        {
            Name = name.Trim().Length > 0 ? name.Trim() : host,
            Folder = folder,
            Kind = kind.Value,
            Host = host,
            Port = port,
            Username = user.Length > 0 ? user : null,
            PrivateKeyPath = key,
        };
    }

    // MobaXterm escapes characters that clash with its own separators.
    private static string Unescape(string s) => s
        .Replace("__PIPE__", "|")
        .Replace("__DIEZE__", "#")
        .Replace("__PTVIRG__", ";")
        .Replace("__DBLQUO__", "\"")
        .Replace("__PERCENT__", "%")
        .Replace("__EGAL__", "=");

    private static string ExpandMobaPath(string path) => path
        .Replace("_ProfileDir_", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
        .Replace("_CurrentDrive_", Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:");

    /// <summary>Exports are usually ANSI (Windows-1252); newer ones may be UTF-8.</summary>
    private static string ReadText(string file)
    {
        var bytes = File.ReadAllBytes(file);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
