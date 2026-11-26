using System.Windows;
using MMTerminal.Sessions;
using MMTerminal.Vault;

namespace MMTerminal.Ui;

/// <summary>One line of a credential tree: a folder (opens and closes) or a credential.</summary>
/// <param name="Key">Credential id, or the folder's full path.</param>
public sealed record CredentialRow(bool IsFolder, string Key, string Name, string Detail, int Depth, bool Expanded)
{
    /// <summary>Folders: how many credentials are inside (subfolders included).</summary>
    public string CountText { get; init; } = "";

    /// <summary>The folder the row lives in: a credential's folder, or the folder itself.</summary>
    public string Folder { get; init; } = "";

    public Thickness Indent => new(Depth * 14, 0, 0, 0);

    /// <summary>Chevron for folders (open / closed); empty for credentials.</summary>
    public string Chevron => !IsFolder ? "" : Expanded ? "" : "";

    /// <summary>Folder or key icon.</summary>
    public string Glyph => IsFolder ? "" : "";

    public Visibility DetailVisibility => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// Turns the vault's flat list into tree rows (folders first, then credentials, each in the vault's manual order,
/// ties by name), used by the vault panel and by the credential picker. With a search text, only matches show,
/// inside their folders.
/// </summary>
public static class CredentialTree
{
    /// <param name="folders">Folders to show even when empty (the user created them); ignored while searching.</param>
    /// <param name="folderOrder">Manual position of a folder among its siblings; null = alphabetical.</param>
    public static List<CredentialRow> Build(IEnumerable<Credential> credentials, Func<Credential, string> detail,
        ISet<string> collapsed, string? search, IEnumerable<string>? folders = null, Func<string, double>? folderOrder = null)
    {
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        var filter = (search ?? "").Trim();
        var list = credentials
            .Where(c => filter.Length == 0 || Matches(c, filter))
            .Select(c => (Credential: c, Folder: SessionStore.NormalizeFolder(c.Folder)))
            .ToList();

        // Every folder that holds something (parents included), with how many credentials are under it.
        var counts = new Dictionary<string, int>(comparer);
        foreach (var (_, folder) in list)
            for (var f = folder; f.Length > 0; f = SessionStore.ParentOf(f))
                counts[f] = counts.GetValueOrDefault(f) + 1;
        if (filter.Length == 0)
            foreach (var folder in folders ?? [])
                for (var f = SessionStore.NormalizeFolder(folder); f.Length > 0; f = SessionStore.ParentOf(f))
                    counts.TryAdd(f, 0);

        var rows = new List<CredentialRow>();
        void AddLevel(string parent, int depth)
        {
            var subfolders = counts.Keys
                .Where(f => comparer.Equals(SessionStore.ParentOf(f), parent))
                .OrderBy(f => folderOrder?.Invoke(f) ?? 0)
                .ThenBy(f => f[(f.LastIndexOf('/') + 1)..], comparer);
            foreach (var folder in subfolders)
            {
                // Searching opens every folder that has a match.
                var expanded = filter.Length > 0 || !collapsed.Contains(folder);
                var name = folder[(folder.LastIndexOf('/') + 1)..];
                rows.Add(new CredentialRow(true, folder, name, "", depth, expanded)
                {
                    CountText = counts[folder] > 0 ? counts[folder].ToString() : "",
                    Folder = folder,
                });
                if (expanded) AddLevel(folder, depth + 1);
            }
            foreach (var (credential, _) in list.Where(x => comparer.Equals(x.Folder, parent))
                         .OrderBy(x => x.Credential.Order).ThenBy(x => x.Credential.Name, comparer))
                rows.Add(new CredentialRow(false, credential.Id, credential.Name, detail(credential), depth, false) { Folder = parent });
        }
        AddLevel("", 0);
        return rows;
    }

    private static bool Matches(Credential c, string filter) =>
        c.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || (c.Username?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false)
        || c.Folder.Contains(filter, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The folder and its parents, so a credential's own folder can start open.</summary>
    public static IEnumerable<string> PathTo(string folder)
    {
        for (var f = SessionStore.NormalizeFolder(folder); f.Length > 0; f = SessionStore.ParentOf(f))
            yield return f;
    }
}
