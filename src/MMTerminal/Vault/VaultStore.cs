using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using MMTerminal.Core;

namespace MMTerminal.Vault;

public sealed class Credential
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string? Username { get; set; }

    /// <summary>Folder path with '/' separators, e.g. "Clientes/ACME" — the same convention as sessions. Empty = root.</summary>
    public string Folder { get; set; } = "";

    /// <summary>Position among the credentials of its folder (manual order); ties sort by name.</summary>
    public double Order { get; set; }

    /// <summary>AES-GCM blob (nonce | tag | ciphertext), base64.</summary>
    public string? Secret { get; set; }

    public DateTime Updated { get; set; } = DateTime.UtcNow;

    public Credential Clone() => (Credential)MemberwiseClone();
}

/// <summary>
/// Saved credentials. Secrets are encrypted with a random data key kept in vault.key next to
/// vault.json. The master password does not derive that key: by the user's choice it only gates
/// viewing, editing and deleting in the UI, so saved passwords keep working while the vault is locked.
/// Thread-safe: SSH sessions read passwords from background threads.
/// </summary>
public sealed class VaultStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _jsonPath;
    private readonly string _keyPath;
    private VaultFile _file;
    private byte[]? _key;
    private bool _unlocked;

    public static VaultStore Instance { get; } = new(AppPaths.DataDir);

    private VaultStore(string dataDir)
    {
        _jsonPath = Path.Combine(dataDir, "vault.json");
        _keyPath = Path.Combine(dataDir, "vault.key");
        _file = new VaultFile();
        try
        {
            if (File.Exists(_jsonPath))
                _file = JsonSerializer.Deserialize<VaultFile>(File.ReadAllText(_jsonPath), JsonOptions) ?? new VaultFile();
            if (File.Exists(_keyPath))
            {
                var key = File.ReadAllBytes(_keyPath);
                if (key.Length == VaultCrypto.KeySize) _key = key;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ler o cofre", ex);
        }
    }

    /// <summary>Raised after any change, including lock/unlock. May come from any thread.</summary>
    public event Action? Changed;

    public bool HasMasterPassword { get { lock (_gate) return _file.Master is not null; } }
    public bool IsUnlocked { get { lock (_gate) return _unlocked; } }

    /// <summary>Credentials exist but vault.key is gone: their secrets can no longer be decrypted.</summary>
    public bool IsKeyMissing { get { lock (_gate) return _key is null && _file.Credentials.Any(c => c.Secret is not null); } }

    /// <summary>Names and usernames only; they are not secret and are listed even while locked.</summary>
    public IReadOnlyList<Credential> List()
    {
        lock (_gate)
            return _file.Credentials.Select(c => c.Clone()).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Credential? Find(string? id)
    {
        if (id is null) return null;
        lock (_gate) return _file.Credentials.FirstOrDefault(c => c.Id == id)?.Clone();
    }

    // ---- Master password ----

    public bool Unlock(string password)
    {
        MasterPasswordHash? master;
        lock (_gate) master = _file.Master;
        if (master is null || !VaultCrypto.Verify(password, master)) return false;
        lock (_gate) _unlocked = true;
        Changed?.Invoke();
        return true;
    }

    public void Lock()
    {
        lock (_gate) _unlocked = false;
        Changed?.Invoke();
    }

    /// <summary>Creates the master password, or changes it while unlocked. The data key is unaffected.</summary>
    public void SetMasterPassword(string password)
    {
        var hash = VaultCrypto.HashPassword(password);
        lock (_gate)
        {
            if (_file.Master is not null && !_unlocked)
                throw new InvalidOperationException(L.T("Desbloqueie o cofre para alterar a senha mestra."));
            _file.Master = hash;
            _unlocked = true;
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>"Forgot the master password": wipes every credential and the key, then starts over.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _file = new VaultFile();
            _key = null;
            _unlocked = false;
            try { File.Delete(_keyPath); } catch (IOException) { }
            SaveLocked();
        }
        Changed?.Invoke();
    }

    // ---- Reading secrets ----

    /// <summary>For connecting: no unlock needed (that is the agreed trade-off). Null when missing or undecryptable.</summary>
    public string? GetPasswordForConnection(string credentialId)
    {
        lock (_gate) return DecryptLocked(credentialId);
    }

    /// <summary>For showing/copying in the UI: requires the vault to be unlocked.</summary>
    public string? Reveal(string credentialId)
    {
        lock (_gate)
        {
            RequireUnlockedLocked();
            return DecryptLocked(credentialId);
        }
    }

    // ---- Changes ----

    public Credential Create(string name, string? username, string? password, string folder = "") =>
        Put(null, name, username, password, folder, requireUnlock: true);

    public Credential Update(string id, string name, string? username, string? password, string folder) =>
        Put(id, name, username, password, folder, requireUnlock: true);

    /// <summary>Every folder: created ones (even empty) and those in use, parents included ("A/B" also gives "A"), sorted.</summary>
    public IReadOnlyList<string> Folders()
    {
        lock (_gate) return FoldersLocked();
    }

    private List<string> FoldersLocked()
    {
        var all = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var path in _file.Credentials.Select(c => c.Folder).Concat(_file.Folders))
            for (var f = Normalize(path); f.Length > 0; f = Sessions.SessionStore.ParentOf(f))
                all.Add(f);
        return all.ToList();
    }

    // ---- Manual order (same model as the sessions list: folders among folders, credentials among credentials) ----

    private const double OrderStep = 10;
    private static readonly StringComparer NameComparer = StringComparer.CurrentCultureIgnoreCase;

    private static string LeafOf(string folder) => folder[(folder.LastIndexOf('/') + 1)..];

    public double FolderOrder(string folder)
    {
        lock (_gate) return FolderOrderLocked(Normalize(folder));
    }

    private double FolderOrderLocked(string folder) =>
        _file.FolderOrders.FirstOrDefault(kv => SameFolder(Normalize(kv.Key), folder)).Value;

    private void SetFolderOrderLocked(string folder, double order)
    {
        foreach (var key in _file.FolderOrders.Keys.Where(k => SameFolder(Normalize(k), folder)).ToList())
            _file.FolderOrders.Remove(key);
        _file.FolderOrders[folder] = order;
    }

    private List<Credential> CredentialsInLocked(string folder) => _file.Credentials
        .Where(c => SameFolder(Normalize(c.Folder), folder))
        .OrderBy(c => c.Order).ThenBy(c => c.Name, NameComparer).ToList();

    private List<string> ChildFoldersLocked(string parent) => FoldersLocked()
        .Where(f => SameFolder(Sessions.SessionStore.ParentOf(f), parent))
        .OrderBy(FolderOrderLocked).ThenBy(LeafOf, NameComparer).ToList();

    private double NextCredentialOrderLocked(string folder) =>
        CredentialsInLocked(folder).Select(c => c.Order).DefaultIfEmpty(0).Max() + OrderStep;

    /// <summary>Puts a credential at <paramref name="index"/> among the credentials of <paramref name="folder"/>.</summary>
    public void PlaceCredential(string id, string folder, int index)
    {
        folder = Normalize(folder);
        lock (_gate)
        {
            RequireUnlockedLocked();
            if (_file.Credentials.FirstOrDefault(c => c.Id == id) is not { } credential) return;
            var siblings = CredentialsInLocked(folder).Where(c => c.Id != id).ToList();
            siblings.Insert(Math.Clamp(index, 0, siblings.Count), credential);
            credential.Folder = folder;
            for (var i = 0; i < siblings.Count; i++) siblings[i].Order = (i + 1) * OrderStep;
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Puts a folder at <paramref name="index"/> among its siblings (it stays in the same parent).</summary>
    public void PlaceFolder(string folder, int index)
    {
        folder = Normalize(folder);
        if (folder.Length == 0) return;
        lock (_gate)
        {
            RequireUnlockedLocked();
            var siblings = ChildFoldersLocked(Sessions.SessionStore.ParentOf(folder)).Where(f => !SameFolder(f, folder)).ToList();
            siblings.Insert(Math.Clamp(index, 0, siblings.Count), folder);
            for (var i = 0; i < siblings.Count; i++) SetFolderOrderLocked(siblings[i], (i + 1) * OrderStep);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Drag and drop: the credential goes right before (or after) another one, into that one's folder.</summary>
    public void PlaceCredentialNear(string id, string targetId, bool after)
    {
        string folder;
        int index;
        lock (_gate)
        {
            if (_file.Credentials.FirstOrDefault(c => c.Id == targetId) is not { } target) return;
            folder = Normalize(target.Folder);
            // Counted without the dragged one, which PlaceCredential takes out before inserting.
            var siblings = CredentialsInLocked(folder).Where(c => c.Id != id).ToList();
            index = siblings.FindIndex(c => c.Id == targetId) + (after ? 1 : 0);
        }
        PlaceCredential(id, folder, index);
    }

    /// <summary>Drag and drop: the folder goes right before (or after) a sibling folder.</summary>
    public void PlaceFolderNear(string folder, string target, bool after)
    {
        folder = Normalize(folder);
        target = Normalize(target);
        int index;
        lock (_gate)
        {
            var siblings = ChildFoldersLocked(Sessions.SessionStore.ParentOf(folder)).Where(f => !SameFolder(f, folder)).ToList();
            index = siblings.FindIndex(f => SameFolder(f, target)) + (after ? 1 : 0);
        }
        PlaceFolder(folder, index);
    }

    /// <summary>Current position of a credential among its folder's credentials, and how many there are.</summary>
    public (int Index, int Count) CredentialPosition(string id)
    {
        lock (_gate)
        {
            if (_file.Credentials.FirstOrDefault(c => c.Id == id) is not { } credential) return (-1, 0);
            var siblings = CredentialsInLocked(Normalize(credential.Folder));
            return (siblings.FindIndex(c => c.Id == id), siblings.Count);
        }
    }

    /// <summary>Current position of a folder among its siblings, and how many there are.</summary>
    public (int Index, int Count) FolderPosition(string folder)
    {
        folder = Normalize(folder);
        lock (_gate)
        {
            var siblings = ChildFoldersLocked(Sessions.SessionStore.ParentOf(folder));
            return (siblings.FindIndex(f => SameFolder(f, folder)), siblings.Count);
        }
    }

    /// <summary>Alphabetical order for a folder's subfolders and credentials, and everything below. Null/empty = everything.</summary>
    public void SortAlphabetically(string? folder)
    {
        var root = Normalize(folder);
        lock (_gate)
        {
            RequireUnlockedLocked();
            var scope = new List<string> { root };
            scope.AddRange(FoldersLocked().Where(f => root.Length == 0 || SameFolder(f, root)
                || f.StartsWith(root + "/", StringComparison.CurrentCultureIgnoreCase)));
            foreach (var f in scope.Distinct(NameComparer))
            {
                var credentials = _file.Credentials.Where(c => SameFolder(Normalize(c.Folder), f))
                    .OrderBy(c => c.Name, NameComparer).ToList();
                for (var i = 0; i < credentials.Count; i++) credentials[i].Order = (i + 1) * OrderStep;
                var children = FoldersLocked().Where(c => SameFolder(Sessions.SessionStore.ParentOf(c), f))
                    .OrderBy(LeafOf, NameComparer).ToList();
                for (var i = 0; i < children.Count; i++) SetFolderOrderLocked(children[i], (i + 1) * OrderStep);
            }
            SaveLocked();
        }
        Changed?.Invoke();
    }

    private static string Normalize(string? folder) => Sessions.SessionStore.NormalizeFolder(folder);

    private static bool SameFolder(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>"from" itself or anything under it, moved under "to": ("A/B", "A/B/x", "C") gives "C/x".</summary>
    private static string? Rebase(string folder, string from, string to)
    {
        folder = Normalize(folder);
        if (SameFolder(folder, from)) return to;
        return folder.StartsWith(from + "/", StringComparison.CurrentCultureIgnoreCase) ? Normalize(to + folder[from.Length..]) : null;
    }

    private static Dictionary<string, double> RebaseOrders(IEnumerable<KeyValuePair<string, double>> orders, string from, string to)
    {
        var result = new Dictionary<string, double>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var (key, order) in orders)
            if ((Rebase(key, from, to) ?? Normalize(key)) is { Length: > 0 } path) result[path] = order;
        return result;
    }

    public void CreateFolder(string folder)
    {
        folder = Normalize(folder);
        if (folder.Length == 0) return;
        lock (_gate)
        {
            RequireUnlockedLocked();
            if (_file.Folders.Any(f => SameFolder(Normalize(f), folder))) return;
            var parent = Sessions.SessionStore.ParentOf(folder);
            var last = ChildFoldersLocked(parent).Select(FolderOrderLocked).DefaultIfEmpty(0).Max();
            _file.Folders.Add(folder);
            SetFolderOrderLocked(folder, last + OrderStep);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Removes a folder; what was inside (credentials and subfolders) moves up to its parent.</summary>
    public void DeleteFolder(string folder)
    {
        folder = Normalize(folder);
        if (folder.Length == 0) return;
        var parent = Sessions.SessionStore.ParentOf(folder);
        lock (_gate)
        {
            RequireUnlockedLocked();
            foreach (var c in _file.Credentials)
                if (Rebase(c.Folder, folder, parent) is { } moved) c.Folder = moved;
            _file.Folders = _file.Folders
                .Where(f => !SameFolder(Normalize(f), folder))
                .Select(f => Rebase(f, folder, parent) ?? Normalize(f))
                .Where(f => f.Length > 0)
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _file.FolderOrders = RebaseOrders(_file.FolderOrders.Where(kv => !SameFolder(Normalize(kv.Key), folder)), folder, parent);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    public void Move(string id, string folder)
    {
        lock (_gate)
        {
            RequireUnlockedLocked();
            if (_file.Credentials.FirstOrDefault(c => c.Id == id) is not { } credential) return;
            folder = Normalize(folder);
            if (SameFolder(Normalize(credential.Folder), folder)) return;
            credential.Order = NextCredentialOrderLocked(folder);
            credential.Folder = folder;
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Renames a folder, its subfolders along with it ("A" → "B" also turns "A/x" into "B/x").</summary>
    public void RenameFolder(string from, string to)
    {
        from = Normalize(from);
        to = Normalize(to);
        if (from.Length == 0) return;
        lock (_gate)
        {
            RequireUnlockedLocked();
            foreach (var c in _file.Credentials)
                if (Rebase(c.Folder, from, to) is { } moved) c.Folder = moved;
            _file.Folders = _file.Folders
                .Select(f => Rebase(f, from, to) ?? Normalize(f))
                .Where(f => f.Length > 0)
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _file.FolderOrders = RebaseOrders(_file.FolderOrders, from, to);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Saves a password the user just typed successfully in a terminal. Adding does not reveal anything,
    /// so it is allowed while locked.
    /// </summary>
    public Credential SaveFromConnection(string? existingId, string name, string username, string password) =>
        Put(existingId, name, username, password, folder: null, requireUnlock: false);

    public void Delete(string id)
    {
        lock (_gate)
        {
            RequireUnlockedLocked();
            _file.Credentials.RemoveAll(c => c.Id == id);
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <param name="folder">Null keeps the current one (a new credential goes to the root).</param>
    private Credential Put(string? id, string name, string? username, string? password, string? folder, bool requireUnlock)
    {
        Credential result;
        lock (_gate)
        {
            if (requireUnlock) RequireUnlockedLocked();
            var existing = id is null ? null : _file.Credentials.FirstOrDefault(c => c.Id == id);
            var credential = existing ?? new Credential();
            credential.Name = name;
            credential.Username = string.IsNullOrWhiteSpace(username) ? null : username;
            var newFolder = folder is null ? Normalize(credential.Folder) : Normalize(folder);
            if (existing is null || !SameFolder(Normalize(existing.Folder), newFolder))
                credential.Order = NextCredentialOrderLocked(newFolder);
            credential.Folder = newFolder;
            // Null password on update = keep the current one.
            if (password is not null)
                credential.Secret = password.Length == 0 ? null : VaultCrypto.Encrypt(EnsureKeyLocked(), password, credential.Id);
            credential.Updated = DateTime.UtcNow;
            if (existing is null) _file.Credentials.Add(credential);
            SaveLocked();
            result = credential.Clone();
        }
        Changed?.Invoke();
        return result;
    }

    private string? DecryptLocked(string id)
    {
        var credential = _file.Credentials.FirstOrDefault(c => c.Id == id);
        if (credential?.Secret is null || _key is null) return null;
        try
        {
            return VaultCrypto.Decrypt(_key, credential.Secret, credential.Id);
        }
        catch (CryptographicException ex)
        {
            Log.Error($"Falha ao decifrar a credencial {credential.Name}", ex);
            return null;
        }
    }

    private void RequireUnlockedLocked()
    {
        if (!_unlocked) throw new InvalidOperationException(L.T("O cofre está bloqueado."));
    }

    private byte[] EnsureKeyLocked()
    {
        if (_key is not null) return _key;
        var key = VaultCrypto.NewKey();
        var tmp = _keyPath + ".tmp";
        File.WriteAllBytes(tmp, key);
        AtomicFile.Replace(tmp, _keyPath);
        _key = key;
        return key;
    }

    private void SaveLocked()
    {
        try
        {
            var tmp = _jsonPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_file, JsonOptions));
            AtomicFile.Replace(tmp, _jsonPath);
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao salvar o cofre", ex);
            throw;
        }
    }

    private sealed class VaultFile
    {
        public int Version { get; set; } = 1;
        public MasterPasswordHash? Master { get; set; }
        public List<Credential> Credentials { get; set; } = new();

        /// <summary>Folders created by the user, so they exist (and show) even while empty.</summary>
        public List<string> Folders { get; set; } = new();

        /// <summary>Position of each folder among its siblings (manual order); missing = 0, ties sort by name.</summary>
        public Dictionary<string, double> FolderOrders { get; set; } = new();
    }
}
