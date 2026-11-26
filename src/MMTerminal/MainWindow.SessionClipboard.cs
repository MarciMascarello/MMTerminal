using System.Windows;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Sessions;

namespace MMTerminal;

/// <summary>
/// Ctrl+C / Ctrl+V in the sessions tree: copy sessions (the multi-selection, one session or a whole folder)
/// and paste them as duplicates into the selected folder. The copy is a snapshot, so it can be pasted
/// several times and anywhere, even inside the folder it came from.
/// </summary>
public partial class MainWindow
{
    /// <summary>Copied sessions with their folder relative to the paste target, plus folders to recreate.</summary>
    private sealed record SessionClip(List<(string Folder, SessionInfo Session)> Sessions, List<string> Folders, bool IsFolder);

    private SessionClip? _sessionClip;

    private bool CanPasteSessions => _sessionClip is not null;

    private void CopySessions(SidebarNode? node)
    {
        SessionClip? clip = null;
        if (MarkedCount > 0)
        {
            clip = new SessionClip(MarkedSessions().Select(s => ("", s.Clone())).ToList(), new(), false);
        }
        else if (node?.Session is { } session)
        {
            clip = new SessionClip([("", session.Clone())], new(), false);
        }
        else if (node is not null)
        {
            // A folder: it comes along with its subfolders and everything inside.
            var root = node.FolderPath;
            var leaf = SessionStore.LeafOf(root);
            string Relative(string folder) => leaf + folder[root.Length..];
            var sessions = _store.Sessions
                .Where(s => SessionStore.IsSameOrInside(s.Folder, root))
                .OrderBy(s => s.Folder, SessionStore.FolderComparer).ThenBy(s => s.Order)
                .Select(s => (Relative(s.Folder), s.Clone())).ToList();
            var folders = _store.AllFolders().Where(f => SessionStore.IsSameOrInside(f, root))
                .OrderBy(f => f.Length).Select(Relative).ToList();
            clip = new SessionClip(sessions, folders, true);
        }
        if (clip is null || (clip.Sessions.Count == 0 && clip.Folders.Count == 0)) return;
        _sessionClip = clip;

        // Also as text, handy to paste the targets somewhere else (one per line).
        try
        {
            var text = string.Join(Environment.NewLine, clip.Sessions.Select(c => $"{c.Session.Name}\t{c.Session.Target}"));
            if (text.Length > 0) Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    private void PasteSessions(SidebarNode? node)
    {
        if (_sessionClip is not { } clip) return;
        var target = TargetFolder(node);

        // A pasted folder gets a free name next to its siblings: "Prod", "Prod (cópia)", "Prod (cópia 2)"…
        var rename = "";
        if (clip.IsFolder && clip.Folders.Count > 0)
        {
            var leaf = clip.Folders[0];
            var existing = _store.AllFolders().ToHashSet(SessionStore.FolderComparer);
            string Full(string name) => target.Length == 0 ? name : target + "/" + name;
            rename = leaf;
            for (var n = 1; existing.Contains(Full(rename)); n++)
                rename = n == 1 ? L.F("{0} (cópia)", leaf) : L.F("{0} (cópia {1})", leaf, n);
            rename = rename == leaf ? "" : rename;
        }
        string Place(string relative)
        {
            if (rename.Length > 0) relative = rename + relative[clip.Folders[0].Length..];
            if (relative.Length == 0) return target;
            return target.Length == 0 ? relative : target + "/" + relative;
        }

        var copies = new List<SessionInfo>();
        foreach (var (relative, original) in clip.Sessions)
        {
            var copy = original.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Folder = Place(relative);
            // Loose sessions pasted next to a namesake get the same suffix as "Duplicar".
            if (!clip.IsFolder && _store.Sessions.Concat(copies).Any(s =>
                    SessionStore.FolderComparer.Equals(s.Folder, copy.Folder) && string.Equals(s.Name, copy.Name, StringComparison.CurrentCultureIgnoreCase)))
                copy.Name = L.F("{0} (cópia)", copy.Name);
            copies.Add(copy);
        }
        var folders = clip.Folders.Select(Place).ToList();

        if (target.Length > 0) ExpandPath(target);
        foreach (var f in folders) _expandedFolders.Add(f);
        _reselectKey = clip.IsFolder && folders.Count > 0 ? "f:" + folders[0].ToLowerInvariant()
            : copies.Count > 0 ? "s:" + copies[0].Id : null;
        ClearMarks();
        _store.AddCopies(copies, folders);
    }
}
