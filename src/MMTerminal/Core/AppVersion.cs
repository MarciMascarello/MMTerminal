using System.Reflection;

namespace MMTerminal.Core;

/// <summary>
/// Version as stamped by build.ps1: Version = major.minor.patch (from the project file), and
/// InformationalVersion = that + "+yyyyMMdd[.commit]" identifying the exact build.
/// </summary>
public static class AppVersion
{
    private static readonly Assembly Entry = Assembly.GetEntryAssembly() ?? typeof(AppVersion).Assembly;

    /// <summary>"1.1.9" (numeric, as Windows and the installer need it)</summary>
    public static string Short { get; } = Entry.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    /// <summary>"v1.1.09" — how the version is shown: patch always with two digits.</summary>
    public static string Display { get; } = Entry.GetName().Version is { } d ? Format(d.Major, d.Minor, d.Build) : "v0.0.00";

    public static string Format(int major, int minor, int patch) => $"v{major}.{minor}.{patch:00}";

    /// <summary>"0.9.1+20260924.abc1234", or just <see cref="Short"/> for a plain dev build.</summary>
    public static string Full { get; } =
        Entry.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Short;

    public const string Author = "Marciel Mascarello";

    /// <summary>The part after '+': build date and commit, when present.</summary>
    public static string? BuildInfo => Full.Contains('+') ? Full[(Full.IndexOf('+') + 1)..] : null;
}
