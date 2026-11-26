using System.IO;

namespace MMTerminal.Core;

public static class Log
{
    private static readonly object Gate = new();

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);
    public static void Info(string message) => Write("INFO", message, null);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var file = Path.Combine(AppPaths.LogsDir, $"mmterminal-{DateTime.Now:yyyyMMdd}.log");
            var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{(ex is null ? "" : Environment.NewLine + ex)}{Environment.NewLine}";
            lock (Gate) File.AppendAllText(file, line);
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
