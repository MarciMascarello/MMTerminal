using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MMTerminal.Core;

namespace MMTerminal.Sessions;

/// <summary>
/// All saved sessions plus explicitly created (possibly empty) folders, persisted to sessions.json.
/// Sessions and folders keep a user-arranged position inside their parent folder; ties fall back to the name.
/// Every mutation saves immediately and raises <see cref="Changed"/>.
/// </summary>
public sealed class SessionStore
{
    public static readonly StringComparer FolderComparer = StringComparer.OrdinalIgnoreCase;
    private const double OrderStep = 10;

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly List<SessionInfo> _sessions;
    private readonly HashSet<string> _folders;
    private readonly Dictionary<string, double> _folderOrders;

    private SessionStore(string path, SessionFile file)
    {
        _path = path;
        _sessions = file.Sessions;
        foreach (var s in _sessions) s.Folder = NormalizeFolder(s.Folder);
        _folders = new HashSet<string>(file.Folders.Select(NormalizeFolder).Where(f => f.Length > 0), FolderComparer);
        _folderOrders = new Dictionary<string, double>(FolderComparer);
        foreach (var (folder, order) in file.FolderOrders) _folderOrders[NormalizeFolder(folder)] = order;
    }

    public event Action? Changed;

    public IReadOnlyList<SessionInfo> Sessions => _sessions;

    public static SessionStore Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return new SessionStore(path, ReadFile(path));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ler sessions.json", ex);
            // Keep the unreadable file instead of overwriting it on the next save.
            TryBackup(path);
        }
        return new SessionStore(path, new SessionFile());
    }

    /// <summary>Every folder that exists: explicit ones, the ones sessions live in, and all their ancestors.</summary>
    public IReadOnlyCollection<string> AllFolders()
    {
        var all = new HashSet<string>(FolderComparer);
        foreach (var f in _folders.Concat(_sessions.Select(s => s.Folder)))
            for (var p = f; p.Length > 0; p = ParentOf(p))
                all.Add(p);
        return all;
    }

    // ---- Ordering ----

    public double FolderOrder(string path) => _folderOrders.GetValueOrDefault(NormalizeFolder(path));

    /// <summary>Sessions of one folder in display order.</summary>
    public List<SessionInfo> OrderedSessions(string folder)
    {
        folder = NormalizeFolder(folder);
        return _sessions.Where(s => FolderComparer.Equals(s.Folder, folder))
            .OrderBy(s => s.Order).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Direct subfolders of one folder in display order.</summary>
    public List<string> OrderedChildFolders(string parent)
    {
        parent = NormalizeFolder(parent);
        return AllFolders().Where(f => FolderComparer.Equals(ParentOf(f), parent))
            .OrderBy(FolderOrder).ThenBy(LeafOf, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Puts a session into <paramref name="folder"/> at <paramref name="index"/> among its sessions.</summary>
    public void PlaceSession(SessionInfo session, string folder, int index)
    {
        PlaceSessionCore(session, folder, index);
        Save();
    }

    /// <summary>Puts a session right before or after another one (in that one's folder).</summary>
    public void PlaceSessionNear(SessionInfo session, SessionInfo target, bool after)
    {
        var siblings = OrderedSessions(target.Folder).Where(s => s.Id != session.Id).ToList();
        var index = siblings.FindIndex(s => s.Id == target.Id);
        PlaceSession(session, target.Folder, index < 0 ? siblings.Count : after ? index + 1 : index);
    }

    /// <summary>Moves/reorders a folder: into <paramref name="parent"/>, at <paramref name="index"/> among its subfolders.</summary>
    public void PlaceFolder(string path, string parent, int index)
    {
        path = NormalizeFolder(path);
        parent = NormalizeFolder(parent);
        if (path.Length == 0 || IsSameOrInside(parent, path)) return; // not into itself

        var newPath = parent.Length == 0 ? LeafOf(path) : parent + "/" + LeafOf(path);
        if (!FolderComparer.Equals(newPath, path))
        {
            if (AllFolders().Contains(newPath)) return; // a folder with that name is already there
            RenameFolderCore(path, newPath);
        }

        var siblings = OrderedChildFolders(parent).Where(f => !FolderComparer.Equals(f, newPath)).ToList();
        siblings.Insert(Math.Clamp(index, 0, siblings.Count), newPath);
        for (var i = 0; i < siblings.Count; i++) _folderOrders[siblings[i]] = (i + 1) * OrderStep;
        Save();
    }

    public void PlaceFolderNear(string path, string target, bool after)
    {
        path = NormalizeFolder(path);
        target = NormalizeFolder(target);
        var parent = ParentOf(target);
        // Same exclusion as PlaceFolder: the folder being moved does not count among the siblings.
        var movedPath = parent.Length == 0 ? LeafOf(path) : parent + "/" + LeafOf(path);
        var siblings = OrderedChildFolders(parent).Where(f => !FolderComparer.Equals(f, movedPath)).ToList();
        var index = siblings.FindIndex(f => FolderComparer.Equals(f, target));
        PlaceFolder(path, parent, index < 0 ? siblings.Count : after ? index + 1 : index);
    }

    /// <summary>Alphabetical order for a folder's subfolders and sessions â€” and everything below it. Null = everything.</summary>
    public void SortAlphabetically(string? folder)
    {
        var root = NormalizeFolder(folder);
        var scope = new List<string> { root };
        scope.AddRange(AllFolders().Where(f => root.Length == 0 || SessionStore.IsSameOrInside(f, root)));
        foreach (var f in scope.Distinct(FolderComparer))
        {
            var sessions = _sessions.Where(s => FolderComparer.Equals(s.Folder, f))
                .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            for (var i = 0; i < sessions.Count; i++) sessions[i].Order = (i + 1) * OrderStep;
            var children = AllFolders().Where(c => FolderComparer.Equals(ParentOf(c), f))
                .OrderBy(LeafOf, StringComparer.CurrentCultureIgnoreCase).ToList();
            for (var i = 0; i < children.Count; i++) _folderOrders[children[i]] = (i + 1) * OrderStep;
        }
        Save();
    }

    private void PlaceSessionCore(SessionInfo session, string folder, int index)
    {
        folder = NormalizeFolder(folder);
        var siblings = OrderedSessions(folder).Where(s => s.Id != session.Id).ToList();
        siblings.Insert(Math.Clamp(index, 0, siblings.Count), session);
        session.Folder = folder;
        for (var i = 0; i < siblings.Count; i++) siblings[i].Order = (i + 1) * OrderStep;
    }

    private double NextSessionOrder(string folder) =>
        _sessions.Where(s => FolderComparer.Equals(s.Folder, folder)).Select(s => s.Order).DefaultIfEmpty(0).Max() + OrderStep;

    private double NextFolderOrder(string parent) =>
        OrderedChildFolders(parent).Select(FolderOrder).DefaultIfEmpty(0).Max() + OrderStep;

    // ---- Changes ----

    public void Upsert(SessionInfo session)
    {
        session.Folder = NormalizeFolder(session.Folder);
        var index = _sessions.FindIndex(s => s.Id == session.Id);
        if (index >= 0)
        {
            // Changing folder in the editor puts it at the end of the new folder.
            if (!FolderComparer.Equals(_sessions[index].Folder, session.Folder)) session.Order = NextSessionOrder(session.Folder);
            _sessions[index] = session;
        }
        else
        {
            session.Order = NextSessionOrder(session.Folder);
            _sessions.Add(session);
        }
        Save();
    }

    /// <summary>Adds pasted copies (new ids already set) and their folders, placed at the end, in one save.</summary>
    public void AddCopies(IEnumerable<SessionInfo> sessions, IEnumerable<string> folders)
    {
        foreach (var f in folders)
        {
            var path = NormalizeFolder(f);
            if (path.Length == 0 || AllFolders().Contains(path)) continue;
            _folderOrders[path] = NextFolderOrder(ParentOf(path));
            _folders.Add(path);
        }
        foreach (var s in sessions)
        {
            s.Folder = NormalizeFolder(s.Folder);
            s.Order = NextSessionOrder(s.Folder);
            _sessions.Add(s);
        }
        Save();
    }

    public void RemoveMany(IEnumerable<SessionInfo> sessions)
    {
        var ids = sessions.Select(s => s.Id).ToHashSet();
        _sessions.RemoveAll(s => ids.Contains(s.Id));
        Save();
    }

    public void Remove(SessionInfo session)
    {
        _sessions.RemoveAll(s => s.Id == session.Id);
        Save();
    }

    /// <summary>Moves a session into a folder, at the end.</summary>
    public void Move(SessionInfo session, string folder)
    {
        PlaceSessionCore(session, folder, int.MaxValue);
        Save();
    }

    public void AddFolder(string path)
    {
        path = NormalizeFolder(path);
        if (path.Length == 0 || AllFolders().Contains(path)) return;
        _folderOrders[path] = NextFolderOrder(ParentOf(path));
        _folders.Add(path);
        Save();
    }

    /// <summary>Renames or moves a folder, carrying its subfolders and sessions along.</summary>
    public void RenameFolder(string oldPath, string newPath)
    {
        oldPath = NormalizeFolder(oldPath);
        newPath = NormalizeFolder(newPath);
        if (oldPath.Length == 0 || newPath.Length == 0 || FolderComparer.Equals(oldPath, newPath)) return;
        if (IsSameOrInside(newPath, oldPath)) return; // cannot move a folder into itself
        RenameFolderCore(oldPath, newPath);
        Save();
    }

    private void RenameFolderCore(string oldPath, string newPath)
    {
        string Remap(string f) => newPath + f[oldPath.Length..];

        foreach (var f in _folders.Where(f => IsSameOrInside(f, oldPath)).ToList())
        {
            _folders.Remove(f);
            _folders.Add(Remap(f));
        }
        _folders.Add(newPath);
        foreach (var s in _sessions.Where(s => IsSameOrInside(s.Folder, oldPath)))
            s.Folder = Remap(s.Folder);
        foreach (var key in _folderOrders.Keys.Where(k => IsSameOrInside(k, oldPath)).ToList())
        {
            _folderOrders[Remap(key)] = _folderOrders[key];
            _folderOrders.Remove(key);
        }
    }

    public void DeleteFolder(string path)
    {
        path = NormalizeFolder(path);
        _folders.RemoveWhere(f => IsSameOrInside(f, path));
        _sessions.RemoveAll(s => IsSameOrInside(s.Folder, path));
        foreach (var key in _folderOrders.Keys.Where(k => IsSameOrInside(k, path)).ToList()) _folderOrders.Remove(key);
        Save();
    }

    public int CountInside(string path) => _sessions.Count(s => IsSameOrInside(s.Folder, path));

    /// <summary>Detaches a deleted credential (or all, when <paramref name="credentialId"/> is null) in one save.</summary>
    public void UnlinkCredential(string? credentialId)
    {
        var changed = false;
        foreach (var s in _sessions.Where(s => s.CredentialId is not null && (credentialId is null || s.CredentialId == credentialId)))
        {
            s.CredentialId = null;
            changed = true;
        }
        if (changed) Save();
    }

    /// <summary>Adds sessions from an import, skipping ones that already exist with the same target.</summary>
    public (int added, int duplicates) Merge(IEnumerable<SessionInfo> incoming, IEnumerable<string>? folders = null)
    {
        int added = 0, duplicates = 0;
        foreach (var s in incoming)
        {
            s.Folder = NormalizeFolder(s.Folder);
            var exists = _sessions.Any(e =>
                e.Kind == s.Kind && e.Port == s.Port
                && string.Equals(e.Host, s.Host, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Username ?? "", s.Username ?? "", StringComparison.Ordinal)
                && string.Equals(e.Name, s.Name, StringComparison.OrdinalIgnoreCase)
                && FolderComparer.Equals(e.Folder, s.Folder));
            if (exists)
            {
                duplicates++;
                continue;
            }
            if (_sessions.Any(e => e.Id == s.Id)) s.Id = Guid.NewGuid().ToString("N");
            // Imported sessions keep their file order, after what is already there.
            s.Order = NextSessionOrder(s.Folder);
            _sessions.Add(s);
            added++;
        }
        foreach (var f in folders ?? [])
        {
            var n = NormalizeFolder(f);
            if (n.Length > 0) _folders.Add(n);
        }
        Save();
        return (added, duplicates);
    }

    public void ExportTo(string file) => File.WriteAllText(file, JsonSerializer.Serialize(ToFile(), JsonOptions));

    /// <summary>
    /// Exports one folder with its subfolders and sessions. The folder itself stays as the top level
    /// ("Clientes/ACME/web" is written as "ACME/web"), so importing it recreates the folder. Returns the count.
    /// </summary>
    public int ExportFolderTo(string file, string folder)
    {
        var root = NormalizeFolder(folder);
        var leaf = LeafOf(root);
        string Rebase(string f) => leaf + f[root.Length..];
        var sessions = _sessions.Where(s => IsSameOrInside(s.Folder, root)).Select(s =>
        {
            var copy = s.Clone();
            copy.Folder = Rebase(s.Folder);
            return copy;
        }).ToList();
        var export = new SessionFile
        {
            Folders = AllFolders().Where(f => IsSameOrInside(f, root)).Select(Rebase).Order(FolderComparer).ToList(),
            FolderOrders = _folderOrders.Where(kv => IsSameOrInside(kv.Key, root)).ToDictionary(kv => Rebase(kv.Key), kv => kv.Value),
            Sessions = sessions,
        };
        File.WriteAllText(file, JsonSerializer.Serialize(export, JsonOptions));
        return sessions.Count;
    }

    public static SessionFile ReadFile(string file) =>
        JsonSerializer.Deserialize<SessionFile>(File.ReadAllText(file), JsonOptions) ?? new SessionFile();

    private SessionFile ToFile() => new()
    {
        Folders = _folders.Order(FolderComparer).ToList(),
        FolderOrders = new Dictionary<string, double>(_folderOrders),
        Sessions = _sessions,
    };

    private void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(ToFile(), JsonOptions));
            AtomicFile.Replace(tmp, _path);
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar sessions.json", ex);
        }
        Changed?.Invoke();
    }

    public static string NormalizeFolder(string? folder) =>
        string.Join('/', (folder ?? "").Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static string ParentOf(string folder)
    {
        var slash = folder.LastIndexOf('/');
        return slash < 0 ? "" : folder[..slash];
    }

    public static string LeafOf(string folder) => folder[(folder.LastIndexOf('/') + 1)..];

    public static bool IsSameOrInside(string folder, string ancestor) =>
        FolderComparer.Equals(folder, ancestor)
        || folder.StartsWith(ancestor + "/", StringComparison.OrdinalIgnoreCase);

    private static void TryBackup(string path)
    {
        try { File.Copy(path, path + $".corrompido-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: false); }
        catch { }
    }
}

public sealed class SessionFile
{
    public int Version { get; set; } = 1;
    public List<string> Folders { get; set; } = new();

    /// <summary>User-arranged position of each folder among its siblings.</summary>
    public Dictionary<string, double> FolderOrders { get; set; } = new();

    public List<SessionInfo> Sessions { get; set; } = new();
}
