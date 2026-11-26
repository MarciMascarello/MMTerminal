using System.Globalization;

namespace MMTerminal.Sftp;

/// <summary>One line of the SFTP panel.</summary>
public sealed class SftpRow
{
    public SftpRow(RemoteEntry entry) => Entry = entry;

    public RemoteEntry Entry { get; }
    public string Name => Entry.Name;
    public string Glyph => Entry.IsDirectory ? "" : Entry.IsLink ? "" : "";
    public bool IsDirectory => Entry.IsDirectory;
    public string Detail => Entry.IsDirectory ? "" : FormatSize(Entry.Size);
    public string ToolTip => $"{Entry.Permissions}   {Entry.Modified:g}\n{Entry.FullName}";

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : value.ToString(value < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
