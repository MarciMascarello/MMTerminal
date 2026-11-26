namespace MMTerminal.Core;

/// <summary>
/// Command line:
///   --shell &lt;id&gt;      open a local shell (powershell, pwsh, cmd, busybox, gitbash); repeatable
///   --session &lt;name&gt;  open a saved session by name or id; repeatable
///   --ssh [user@]host[:port]  quick-connect; repeatable
///   --rdp [user@]host[:port]  remote desktop quick-connect; repeatable
///   --multiexec        start with MultiExec on
/// With nothing to open, the default shell opens as usual.
/// </summary>
public sealed record StartupOptions(IReadOnlyList<(string Kind, string Value)> Open, bool MultiExec)
{
    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        var open = new List<(string, string)>();
        var multiExec = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i].ToLowerInvariant();
            if (arg == "--multiexec")
            {
                multiExec = true;
            }
            else if (arg is "--shell" or "--session" or "--ssh" or "--rdp" && i + 1 < args.Count)
            {
                open.Add((arg[2..], args[++i]));
            }
            else
            {
                Log.Info($"Argumento ignorado: {args[i]}");
            }
        }
        return new StartupOptions(open, multiExec);
    }
}
