using System.IO;

namespace MMTerminal.Core;

/// <summary>Saving data files by writing a temporary file and moving it over the real one.</summary>
public static class AtomicFile
{
    private const int Attempts = 6;

    /// <summary>
    /// Moves <paramref name="tmp"/> over <paramref name="path"/>. An antivirus or OneDrive often opens a file that was
    /// just written, so the replace can be refused for a moment ("access denied" / "in use"): try again a few times
    /// before giving up.
    /// </summary>
    public static void Replace(string tmp, string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                Thread.Sleep(40 * attempt);
            }
        }
    }
}
