using System.IO;

namespace MMTerminal.Core;

/// <summary>
/// Where things live. A file named "portable.flag" next to the executable switches every
/// writable path into a "Data" folder beside it, so the whole app can travel on a USB stick.
/// </summary>
public static class AppPaths
{
    public static string AppDir { get; } = AppContext.BaseDirectory;
    public static string WebDir { get; } = Path.Combine(AppDir, "Web");
    public static string ToolsDir { get; } = Path.Combine(AppDir, "Tools");

    public static bool IsPortable { get; } = File.Exists(Path.Combine(AppDir, "portable.flag"));

#if DEBUG
    // Development runs (dotnet run / Debug) keep their own profile, so test sessions and vaults
    // never show up in the installed app — and never touch the user's real data.
    private const string ProfileName = "MMTerminal-Dev";
#else
    private const string ProfileName = "MMTerminal";
#endif

    public static string DataDir { get; } = Ensure(IsPortable
        ? Path.Combine(AppDir, "Data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ProfileName));

    public static string CacheDir { get; } = Ensure(IsPortable
        ? Path.Combine(DataDir, "Cache")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProfileName));

    /// <summary>Running elevated ("Abrir como administrador" starts a separate elevated window).</summary>
    public static bool IsElevated { get; } =
        new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

    // WebView2 refuses to share a profile folder between elevated and normal processes.
    public static string WebViewDataDir { get; } = Ensure(Path.Combine(CacheDir, IsElevated ? "WebView2-admin" : "WebView2"));
    public static string LogsDir { get; } = Ensure(Path.Combine(CacheDir, "Logs"));
    public static string SettingsFile { get; } = Path.Combine(DataDir, "settings.json");

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
