using System.Collections;
using System.IO;
using MMTerminal.Core;

namespace MMTerminal.Terminal;

/// <param name="Badge">Short label drawn in a colored chip (tabs, lists), e.g. "PS".</param>
public sealed record ShellProfile(
    string Id,
    string Name,
    string Badge,
    string BadgeColor,
    string CommandLine,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string>? Environment = null);

public static class ShellDetector
{
    public static IReadOnlyList<ShellProfile> Detect()
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        var system = System.Environment.GetFolderPath(System.Environment.SpecialFolder.System);
        var list = new List<ShellProfile>();

        var powershell = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
        if (File.Exists(powershell))
            list.Add(new("powershell", "Windows PowerShell", "PS", "#2D6DB5", $"\"{powershell}\" -NoLogo", home));

        var pwsh = FindOnPath("pwsh.exe") ?? FirstExisting(@"C:\Program Files\PowerShell\7\pwsh.exe");
        if (pwsh is not null)
            list.Add(new("pwsh", "PowerShell 7", "PS7", "#6B4FBB", $"\"{pwsh}\" -NoLogo", home));

        var cmd = System.Environment.GetEnvironmentVariable("ComSpec") ?? Path.Combine(system, "cmd.exe");
        list.Add(new("cmd", L.T("Prompt de Comando"), "CMD", "#4B5563", $"\"{cmd}\"", home));

        var busybox = Path.Combine(AppPaths.ToolsDir, "busybox.exe");
        if (File.Exists(busybox))
            list.Add(new("busybox", L.T("Linux local (BusyBox)"), "SH", "#2E8B57", $"\"{busybox}\" sh -l", home,
                new Dictionary<string, string>
                {
                    // Prompt, aliases and drive helpers live in this file; see the note at its top.
                    ["ENV"] = Path.Combine(AppPaths.ToolsDir, "busybox-rc.sh"),
                }));

        list.AddRange(DetectWsl(system));

        var gitBash = FindGitBash();
        if (gitBash is not null)
            list.Add(new("gitbash", "Git Bash", "GIT", "#C8532C", $"\"{gitBash}\" --login -i", home,
                new Dictionary<string, string>
                {
                    ["CHERE_INVOKING"] = "1",
                    ["MSYSTEM"] = "MINGW64",
                }));

        return list;
    }

    /// <summary>
    /// Environment for a new local shell: our own variables, but with PATH re-read from the registry
    /// so tools installed after MMTerminal started are visible.
    /// </summary>
    public static IDictionary<string, string> BuildEnvironment(IReadOnlyDictionary<string, string>? overrides)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in System.Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";

        var machinePath = System.Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine);
        var userPath = System.Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);
        if (!string.IsNullOrEmpty(machinePath))
            env["Path"] = string.IsNullOrEmpty(userPath) ? machinePath : machinePath + ";" + userPath;

        env["TERM_PROGRAM"] = "MMTerminal";
        env["COLORTERM"] = "truecolor";

        if (overrides is not null)
            foreach (var (key, value) in overrides)
                env[key] = value;
        return env;
    }

    /// <summary>One profile per installed WSL distribution (Docker Desktop's internal ones excluded).</summary>
    private static IEnumerable<ShellProfile> DetectWsl(string system)
    {
        var wsl = Path.Combine(system, "wsl.exe");
        if (!File.Exists(wsl)) return [];
        try
        {
            using var process = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo(wsl, "--list --quiet")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    // wsl.exe writes UTF-16LE without a BOM.
                    StandardOutputEncoding = System.Text.Encoding.Unicode,
                },
            };
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(3000) || !output.Wait(1000)) return [];
            if (process.ExitCode != 0) return [];

            // Lines may carry stray \r and \0 in any order; strip every control char, keep the name.
            return output.Result
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => new string(line.Where(c => !char.IsControl(c)).ToArray()).Trim())
                .Where(name => name.Length > 0 && !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase))
                // No quotes around the name: wsl.exe then fails with DISTRO_NOT_FOUND (names cannot contain spaces anyway).
                .Select(name => new ShellProfile($"wsl:{name}", $"{name} (WSL)", "WSL", "#E95420",
                    $"\"{wsl}\" -d {name} --cd ~"))
                .ToList();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return [];
        }
    }

    private static string? FindGitBash()
    {
        var fixedPaths = new[]
        {
            @"C:\Program Files\Git\bin\bash.exe",
            Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), @"Programs\Git\bin\bash.exe"),
        };
        if (FirstExisting(fixedPaths) is { } found) return found;

        // git.exe usually lives in <Git>\cmd; bash.exe in <Git>\bin.
        var git = FindOnPath("git.exe");
        if (git is null) return null;
        var root = Path.GetDirectoryName(Path.GetDirectoryName(git));
        return root is null ? null : FirstExisting(Path.Combine(root, @"bin\bash.exe"));
    }

    private static string? FindOnPath(string exe)
    {
        var path = System.Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) + ";" +
                   System.Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);
}
