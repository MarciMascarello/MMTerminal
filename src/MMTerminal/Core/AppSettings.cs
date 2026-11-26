using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MMTerminal.Core;

/// <param name="Kind">"shell" (profile id), "session" (saved session id) or "ssh" (quick-connect target).</param>
/// <param name="Panel">Index of the panel it was in (see <see cref="AppSettings.RestorePanels"/>), -1 = any.</param>
public sealed record RestoreItem(string Kind, string Value, int Panel = -1);

/// <summary>A panel to recreate at the next start: name, kind, MultiExec sync and, if detached, its window.</summary>
/// <param name="Placement">Detached window position (<see cref="Native.WindowPlacement"/>), per monitor.</param>
public sealed record PanelState(string Name, string Kind, bool Synced, bool Detached, string? Placement, bool FullScreen);

public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Window position starts as NaN ("let Windows decide").
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public double Opacity { get; set; } = 1.0;

    /// <summary>"dark", "light" or "system" (follow Windows).</summary>
    /// <summary>UI language: "auto" (installer choice, else Windows), "pt", "it" or "en". Applied at startup.</summary>
    public string Language { get; set; } = "auto";

    public string ThemeMode { get; set; } = "dark";

    /// <summary>"preset" (use <see cref="AccentColor"/>) or "system" (the Windows accent color).</summary>
    public string AccentMode { get; set; } = "preset";

    /// <summary>"#RRGGBB", or "neutral" (white on dark / near-black on light).</summary>
    public string AccentColor { get; set; } = "#3FD1A8";
    public double SidebarWidth { get; set; } = 250;
    public bool SidebarVisible { get; set; } = true;
    /// <summary>Which side panel is shown: "sessions" or "shells".</summary>
    public string SidebarPanel { get; set; } = "shells";
    public List<string> ExpandedFolders { get; set; } = new();

    /// <summary>The SFTP panel follows the terminal's current folder after each command.</summary>
    public bool SftpFollowTerminal { get; set; } = true;

    /// <summary>Tabs to reopen at the next start (the user chose "keep" when closing).</summary>
    public List<RestoreItem> RestoreTabs { get; set; } = new();
    public bool RestoreMultiExec { get; set; }
    public List<PanelState> RestorePanels { get; set; } = new();
    public string DefaultShellId { get; set; } = "powershell";

    public string FontFamily { get; set; } = "'Cascadia Mono', 'Cascadia Code', Consolas, monospace";
    public double FontSize { get; set; } = 14;

    /// <summary>Size chosen in the font picker: what Ctrl+0 returns to (Ctrl+wheel zoom changes FontSize only).</summary>
    public double BaseFontSize { get; set; } = 14;
    public int Scrollback { get; set; } = 10000;
    /// <summary>Client-side syntax highlighting of command lines and output keywords.</summary>
    public bool Highlighting { get; set; } = true;

    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1200;
    public double WindowHeight { get; set; } = 760;
    public bool WindowMaximized { get; set; }

    /// <summary>Main window position as Windows records it (right monitor, right scale); preferred over Left/Top.</summary>
    public string? MainPlacement { get; set; }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile), JsonOptions) ?? new();
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ler settings.json; usando padrões", ex);
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            // Write-then-rename so a crash mid-write never leaves a truncated file.
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            AtomicFile.Replace(tmp, AppPaths.SettingsFile);
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar settings.json", ex);
        }
    }
}
