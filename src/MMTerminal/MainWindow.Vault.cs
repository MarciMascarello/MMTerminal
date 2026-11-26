using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MMTerminal.Core;
using MMTerminal.Ui;
using MMTerminal.Vault;

namespace MMTerminal;

/// <summary>The vault panel: create / unlock / lock, credentials in folders, search, editing, copy to clipboard.</summary>
public partial class MainWindow
{
    private static readonly TimeSpan AutoLockAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ClipboardClearAfter = TimeSpan.FromSeconds(30);
    private const int MinMasterPasswordLength = 6;

    private readonly VaultStore _vault = VaultStore.Instance;
    private readonly DispatcherTimer _autoLock = new() { Interval = AutoLockAfter };
    private VaultSessionCredentials _sessionCredentials = null!;

    public ObservableCollection<CredentialRow> Credentials { get; } = new();

    /// <summary>Folders the user closed in the vault panel (open is the default).</summary>
    private readonly HashSet<string> _vaultCollapsed = new(StringComparer.CurrentCultureIgnoreCase);

    private void InitVault()
    {
        _sessionCredentials = new VaultSessionCredentials(_vault, _store, Dispatcher);
        _vault.Changed += () => Dispatcher.BeginInvoke(RefreshVaultPanel);
        _store.Changed += RefreshVaultPanel; // usage counts
        _autoLock.Tick += (_, _) =>
        {
            _autoLock.Stop();
            _vault.Lock();
        };
        RefreshVaultPanel();
    }

    /// <summary>Restarts the auto-lock countdown after any vault activity.</summary>
    private void TouchVault()
    {
        _autoLock.Stop();
        if (_vault.IsUnlocked) _autoLock.Start();
    }

    private void RefreshVaultPanel()
    {
        var unlocked = _vault.IsUnlocked;
        var all = _vault.List();

        VaultHeader.Text = all.Count > 0 ? L.F("COFRE ({0})", all.Count) : L.T("COFRE");
        VaultToolbar.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;
        VaultLockedView.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
        VaultListView.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;
        VaultError.Visibility = Visibility.Collapsed;

        if (!unlocked)
        {
            _autoLock.Stop();
            Credentials.Clear();
            if (_vault.IsKeyMissing)
            {
                VaultLockedTitle.Text = L.T("Chave do cofre ausente");
                VaultLockedText.Text = L.T("O arquivo vault.key não foi encontrado, então as senhas salvas não podem ser lidas. Se tiver um backup, coloque-o de volta na pasta de dados; senão, redefina o cofre.");
                VaultForm.Visibility = Visibility.Collapsed;
                VaultForgotButton.Content = L.T("Redefinir o cofre");
                VaultForgotButton.Visibility = Visibility.Visible;
            }
            else if (!_vault.HasMasterPassword)
            {
                VaultLockedTitle.Text = L.T("Criar o cofre");
                VaultLockedText.Text = L.T("Defina uma senha mestra. Ela protege ver, editar e excluir as credenciais salvas.");
                VaultForm.Visibility = Visibility.Visible;
                VaultConfirmPanel.Visibility = Visibility.Visible;
                VaultUnlockButton.Content = L.T("Criar cofre");
                VaultForgotButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                VaultLockedTitle.Text = L.T("Cofre bloqueado");
                VaultLockedText.Text = all.Count == 1 ? L.T("1 credencial salva.") : L.F("{0} credenciais salvas.", all.Count);
                VaultForm.Visibility = Visibility.Visible;
                VaultConfirmPanel.Visibility = Visibility.Collapsed;
                VaultUnlockButton.Content = L.T("Desbloquear");
                VaultForgotButton.Content = L.T("Esqueci a senha mestra");
                VaultForgotButton.Visibility = Visibility.Visible;
            }
            return;
        }

        string Detail(Credential c)
        {
            var uses = _store.Sessions.Count(s => s.CredentialId == c.Id);
            var usage = uses switch { 0 => L.T("sem sessões"), 1 => L.T("1 sessão"), _ => L.F("{0} sessões", uses) };
            return c.Username is null ? usage : $"{c.Username} · {usage}";
        }

        Credentials.Clear();
        foreach (var row in CredentialTree.Build(all, Detail, _vaultCollapsed, VaultSearchBox.Text, _vault.Folders())) Credentials.Add(row);
        VaultSearchBox.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        VaultEmptyHint.Text = all.Count == 0 && Credentials.Count == 0
            ? L.T("Nenhuma credencial ainda.\n\nCrie com + ou responda \"s\" quando o terminal perguntar se quer salvar a senha.")
            : L.T("Nada encontrado.");
        VaultEmptyHint.Visibility = Credentials.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void VaultSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshVaultPanel();

    // ---- Create / unlock / lock ----

    private void VaultPasswordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        VaultUnlock_Click(sender, e);
    }

    private async void VaultUnlock_Click(object sender, RoutedEventArgs e)
    {
        var password = VaultPasswordBox.Password;
        if (!_vault.HasMasterPassword)
        {
            if (password.Length < MinMasterPasswordLength)
            {
                ShowVaultError(L.F("Use pelo menos {0} caracteres.", MinMasterPasswordLength));
                return;
            }
            if (password != VaultConfirmBox.Password)
            {
                ShowVaultError(L.T("As senhas não conferem."));
                return;
            }
        }

        VaultUnlockButton.IsEnabled = false;
        try
        {
            // PBKDF2 with 600k iterations takes a moment; keep the UI responsive.
            var ok = _vault.HasMasterPassword
                ? await Task.Run(() => _vault.Unlock(password))
                : await Task.Run(() => { _vault.SetMasterPassword(password); return true; });
            if (!ok)
            {
                ShowVaultError(L.T("Senha incorreta."));
                VaultPasswordBox.SelectAll();
                VaultPasswordBox.Focus();
                return;
            }
            VaultPasswordBox.Clear();
            VaultConfirmBox.Clear();
            TouchVault();
        }
        catch (Exception ex)
        {
            Log.Error("Falha no cofre", ex);
            ShowVaultError(ex.Message);
        }
        finally
        {
            VaultUnlockButton.IsEnabled = true;
        }
    }

    private void ShowVaultError(string message)
    {
        VaultError.Text = message;
        VaultError.Visibility = Visibility.Visible;
    }

    private void LockVault_Click(object sender, RoutedEventArgs e) => _vault.Lock();

    private void VaultForgot_Click(object sender, RoutedEventArgs e) => ResetVault();

    private void ResetVault()
    {
        var message = L.T("Isso apaga TODAS as credenciais salvas e a senha mestra.\nAs sessões continuam, mas voltam a pedir a senha ao conectar.\n\nNão há como recuperar as senhas depois.");
        if (!Dialogs.Confirm(this, L.T("Redefinir o cofre"), message, L.T("Apagar e redefinir"), danger: true)) return;
        _store.UnlinkCredential(null);
        _vault.Reset();
    }

    private void VaultMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = VaultMenuButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(MenuEntry(L.T("Alterar senha mestra…"), ChangeMasterPassword, ""));
        menu.Items.Add(MenuEntry(L.T("Bloquear agora"), () => _vault.Lock(), ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("Redefinir o cofre…"), ResetVault, ""));
        menu.IsOpen = true;
    }

    private void ChangeMasterPassword()
    {
        var password = Dialogs.PromptPassword(this, L.T("Alterar senha mestra"), L.T("Nova senha mestra do cofre."),
            confirm: true, minLength: MinMasterPasswordLength, okText: L.T("Alterar"));
        if (password is null) return;
        _vault.SetMasterPassword(password);
        TouchVault();
        Dialogs.Info(this, L.T("Cofre"), L.T("Senha mestra alterada."));
    }

    /// <summary>Unlocks (or creates) the vault through dialogs. False if the user gave up.</summary>
    private bool EnsureVaultUnlocked(Window owner)
    {
        if (_vault.IsUnlocked) return true;
        if (!_vault.HasMasterPassword)
        {
            var created = Dialogs.PromptPassword(owner, L.T("Criar o cofre"),
                L.T("Defina a senha mestra do cofre. Ela protege ver, editar e excluir as credenciais."),
                confirm: true, minLength: MinMasterPasswordLength, okText: L.T("Criar cofre"));
            if (created is null) return false;
            _vault.SetMasterPassword(created);
            TouchVault();
            return true;
        }
        while (true)
        {
            var password = Dialogs.PromptPassword(owner, L.T("Cofre bloqueado"), L.T("Digite a senha mestra para continuar."), okText: L.T("Desbloquear"));
            if (password is null) return false;
            if (_vault.Unlock(password))
            {
                TouchVault();
                return true;
            }
            Dialogs.Info(owner, L.T("Cofre"), L.T("Senha incorreta."));
        }
    }

    // ---- Credentials ----

    private void NewCredential_Click(object sender, RoutedEventArgs e) => CreateCredentialInteractive(this);

    private void NewCredentialFolder_Click(object sender, RoutedEventArgs e) => CreateCredentialFolder("");

    /// <summary>A new folder (empty ones stay, so credentials can be moved or dragged into them later).</summary>
    private void CreateCredentialFolder(string parent)
    {
        if (!EnsureVaultUnlocked(this)) return;
        TouchVault();
        var prompt = parent.Length == 0 ? L.T("Nome da pasta (use / para subpastas, ex.: Clientes/ACME):") : L.F("Nova pasta dentro de \"{0}\":", parent);
        var name = Dialogs.Prompt(this, L.T("Nova pasta"), prompt, "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var folder = Sessions.SessionStore.NormalizeFolder(parent.Length == 0 ? name : parent + "/" + name);
        _vault.CreateFolder(folder);
        foreach (var f in CredentialTree.PathTo(folder)) _vaultCollapsed.Remove(f);
        RefreshVaultPanel();
    }

    private void DeleteCredentialFolder(string folder)
    {
        if (!_vault.IsUnlocked) return;
        TouchVault();
        var inside = _vault.List().Count(c => Sessions.SessionStore.NormalizeFolder(c.Folder) is var f
            && (f.Equals(folder, StringComparison.CurrentCultureIgnoreCase) || f.StartsWith(folder + "/", StringComparison.CurrentCultureIgnoreCase)));
        var parent = Sessions.SessionStore.ParentOf(folder);
        var where = parent.Length == 0 ? L.T("a raiz") : $"\"{parent}\"";
        var message = inside == 0
            ? L.F("Excluir a pasta \"{0}\"?", folder)
            : L.F("Excluir a pasta \"{0}\"?\nAs {1} credenciais dela (e as subpastas) vão para {2}; nenhuma senha é apagada.", folder, inside, where);
        if (!Dialogs.Confirm(this, L.T("Excluir pasta"), message, L.T("Excluir pasta"), danger: inside == 0)) return;
        _vault.DeleteFolder(folder);
        RefreshVaultPanel();
    }

    private Credential? CreateCredentialInteractive(Window owner, string folder = "")
    {
        if (!EnsureVaultUnlocked(owner)) return null;
        var editor = new CredentialEditorWindow(L.T("Nova credencial"), "", null, null, folder, _vault.Folders()) { Owner = owner };
        if (editor.ShowDialog() != true) return null;
        TouchVault();
        return _vault.Create(editor.ResultName, editor.ResultUsername, editor.ResultPassword, editor.ResultFolder);
    }

    private void CredentialItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CredentialRow row) return;
        if (!row.IsFolder)
        {
            EditCredential(row.Key);
            return;
        }
        // Folders open and close (while searching every folder with a match stays open).
        if (!_vaultCollapsed.Add(row.Key)) _vaultCollapsed.Remove(row.Key);
        RefreshVaultPanel();
    }

    private void CredentialItem_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not CredentialRow row) return;
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        if (row.IsFolder)
        {
            menu.Items.Add(MenuEntry(L.T("Renomear pasta…"), () => RenameCredentialFolder(row.Key), ""));
            menu.Items.Add(MenuEntry(L.T("Excluir pasta…"), () => DeleteCredentialFolder(row.Key), ""));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(L.T("Mover para cima"), () => MoveVaultRow(row, -1), "\ue70e", "Alt+↑"));
            menu.Items.Add(MenuEntry(L.T("Mover para baixo"), () => MoveVaultRow(row, +1), "\ue70d", "Alt+↓"));
            menu.Items.Add(MenuEntry(L.T("Ordenar esta pasta A→Z"), () => SortVault(row.Key), "\ue8cb"));
            menu.Items.Insert(0, MenuEntry(L.T("Nova credencial aqui…"), () => CreateCredentialInteractive(this, row.Key), ""));
            menu.Items.Insert(1, MenuEntry(L.T("Nova subpasta…"), () => CreateCredentialFolder(row.Key), ""));
            menu.Items.Insert(2, new Separator());
            menu.IsOpen = true;
            return;
        }
        menu.Items.Add(MenuEntry(L.T("Editar…"), () => EditCredential(row.Key), ""));
        menu.Items.Add(MenuEntry(L.T("Copiar senha"), () => CopyPassword(row.Key), ""));
        var username = _vault.Find(row.Key)?.Username;
        if (username is not null) menu.Items.Add(MenuEntry(L.T("Copiar usuário"), () => Clipboard.SetText(username), ""));
        menu.Items.Add(MenuEntry(L.T("Mover para pasta…"), () => MoveCredential(row.Key), ""));
        menu.Items.Add(MenuEntry(L.T("Mover para cima"), () => MoveVaultRow(row, -1), "\ue70e", "Alt+↑"));
        menu.Items.Add(MenuEntry(L.T("Mover para baixo"), () => MoveVaultRow(row, +1), "\ue70d", "Alt+↓"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("Excluir"), () => DeleteCredential(row.Key), ""));
        menu.IsOpen = true;
    }

    // ---- Manual order: dragging, Alt+Up/Down, A→Z (same behavior as the sessions list) ----

    private CredentialRow? _dragCredential;
    private Point _dragCredentialStart;
    private InsertionAdorner? _vaultDropHint;

    private bool VaultSearching => VaultSearchBox.Text.Trim().Length > 0;

    private void CredentialItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragCredential = (sender as FrameworkElement)?.DataContext as CredentialRow;
        _dragCredentialStart = e.GetPosition(this);
    }

    private void CredentialItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCredential is not { } row || e.LeftButton != MouseButtonState.Pressed || !_vault.IsUnlocked) return;
        var moved = e.GetPosition(this) - _dragCredentialStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragCredential = null;
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(CredentialRow), row), DragDropEffects.Move);
        }
        finally
        {
            ShowVaultDropHint(null, InsertionAdorner.Mode.Inside);
        }
    }

    private enum VaultDrop { None, Before, After, Inside, Root }

    /// <summary>
    /// What a drop does where the pointer is. A credential: before/after another credential (upper/lower half), into
    /// a folder, or to the root on the empty area. A folder: before/after a sibling folder. While searching, positions
    /// are hidden, so only "into a folder" is offered.
    /// </summary>
    private VaultDrop VaultDropAt(object sender, DragEventArgs e, CredentialRow source, out CredentialRow? target)
    {
        target = (sender as FrameworkElement)?.DataContext as CredentialRow;
        if (target is null) return source.IsFolder ? VaultDrop.None : VaultDrop.Root;
        if (ReferenceEquals(target, source) || target.Key == source.Key) return VaultDrop.None;
        var lower = e.GetPosition((IInputElement)sender).Y > ((FrameworkElement)sender).ActualHeight / 2;
        if (!source.IsFolder)
        {
            if (target.IsFolder) return VaultDrop.Inside;
            return VaultSearching ? VaultDrop.None : lower ? VaultDrop.After : VaultDrop.Before;
        }
        // Folders only change places with their siblings (renaming moves them elsewhere).
        var sameParent = target.IsFolder && string.Equals(Sessions.SessionStore.ParentOf(target.Key),
            Sessions.SessionStore.ParentOf(source.Key), StringComparison.CurrentCultureIgnoreCase);
        return sameParent && !VaultSearching ? lower ? VaultDrop.After : VaultDrop.Before : VaultDrop.None;
    }

    private void VaultList_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var drop = e.Data.GetData(typeof(CredentialRow)) is CredentialRow source ? VaultDropAt(sender, e, source, out _) : VaultDrop.None;
        e.Effects = drop == VaultDrop.None ? DragDropEffects.None : DragDropEffects.Move;
        ShowVaultDropHint(drop is VaultDrop.Before or VaultDrop.After or VaultDrop.Inside ? sender as UIElement : null, drop switch
        {
            VaultDrop.Before => InsertionAdorner.Mode.Before,
            VaultDrop.After => InsertionAdorner.Mode.After,
            _ => InsertionAdorner.Mode.Inside,
        });
    }

    private void VaultList_DragLeave(object sender, DragEventArgs e) => ShowVaultDropHint(null, InsertionAdorner.Mode.Inside);

    private void VaultList_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ShowVaultDropHint(null, InsertionAdorner.Mode.Inside);
        if (e.Data.GetData(typeof(CredentialRow)) is not CredentialRow source || !_vault.IsUnlocked) return;
        var drop = VaultDropAt(sender, e, source, out var target);
        switch (drop)
        {
            case VaultDrop.Before or VaultDrop.After when source.IsFolder:
                _vault.PlaceFolderNear(source.Key, target!.Key, after: drop == VaultDrop.After);
                break;
            case VaultDrop.Before or VaultDrop.After:
                _vault.PlaceCredentialNear(source.Key, target!.Key, after: drop == VaultDrop.After);
                break;
            case VaultDrop.Inside:
                _vault.Move(source.Key, target!.Key);
                foreach (var f in CredentialTree.PathTo(target.Key)) _vaultCollapsed.Remove(f);
                break;
            case VaultDrop.Root:
                _vault.Move(source.Key, "");
                break;
            default:
                return;
        }
        TouchVault();
        RefreshVaultPanel();
    }

    private void ShowVaultDropHint(UIElement? element, InsertionAdorner.Mode mode)
    {
        if (_vaultDropHint is not null && !ReferenceEquals(_vaultDropHint.AdornedElement, element))
        {
            AdornerLayer.GetAdornerLayer(_vaultDropHint.AdornedElement)?.Remove(_vaultDropHint);
            _vaultDropHint = null;
        }
        if (element is null) return;
        if (_vaultDropHint is null && AdornerLayer.GetAdornerLayer(element) is { } layer)
        {
            _vaultDropHint = new InsertionAdorner(element, (System.Windows.Media.Brush)FindResource("Accent"));
            layer.Add(_vaultDropHint);
        }
        _vaultDropHint?.SetMode(mode);
    }

    /// <summary>Alt+Up / Alt+Down on the focused row: one step among its siblings.</summary>
    private void VaultList_KeyDown(object sender, KeyEventArgs e)
    {
        if (!(e.Key == Key.System && e.SystemKey is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Alt)) return;
        if ((Keyboard.FocusedElement as FrameworkElement)?.DataContext is not CredentialRow row) return;
        e.Handled = true;
        MoveVaultRow(row, e.SystemKey == Key.Up ? -1 : +1);
    }

    private void MoveVaultRow(CredentialRow row, int step)
    {
        if (!_vault.IsUnlocked || VaultSearching) return;
        var (index, count) = row.IsFolder ? _vault.FolderPosition(row.Key) : _vault.CredentialPosition(row.Key);
        var target = index + step;
        if (index < 0 || target < 0 || target >= count) return;
        if (row.IsFolder) _vault.PlaceFolder(row.Key, target);
        else _vault.PlaceCredential(row.Key, row.Folder, target);
        TouchVault();
        RefreshVaultPanel();
        // Keep the keyboard on the moved row, so Alt+arrows can be pressed again.
        Dispatcher.BeginInvoke(() => FocusVaultRow(row.Key), DispatcherPriority.Loaded);
    }

    private void FocusVaultRow(string key)
    {
        var list = (ItemsControl)FindName("VaultItems");
        var row = Credentials.FirstOrDefault(r => r.Key == key);
        if (row is not null && list.ItemContainerGenerator.ContainerFromItem(row) is ContentPresenter presenter
            && VisualTreeHelper.GetChildrenCount(presenter) > 0 && VisualTreeHelper.GetChild(presenter, 0) is UIElement button)
            button.Focus();
    }

    private void SortVault_Click(object sender, RoutedEventArgs e) => SortVault(null);

    private void SortVault(string? folder)
    {
        if (!EnsureVaultUnlocked(this)) return;
        var message = folder is null
            ? L.T("Colocar todas as credenciais e pastas do cofre em ordem alfabética?\nA ordem que você arrumou manualmente será substituída.")
            : L.F("Colocar a pasta \"{0}\" e o que há dentro dela em ordem alfabética?\nA ordem que você arrumou manualmente será substituída.", folder);
        if (!Dialogs.Confirm(this, L.T("Ordenar A→Z"), message, L.T("Ordenar"))) return;
        _vault.SortAlphabetically(folder);
        TouchVault();
    }

    private void MoveCredential(string id)
    {
        if (!_vault.IsUnlocked || _vault.Find(id) is not { } credential) return;
        TouchVault();
        var folder = Dialogs.Prompt(this, L.F("Mover — {0}", credential.Name),
            L.T("Pasta (ex.: Clientes/ACME; vazio = raiz):"), credential.Folder);
        if (folder is null) return;
        _vault.Move(id, folder);
        // Show where it went.
        foreach (var f in CredentialTree.PathTo(folder)) _vaultCollapsed.Remove(f);
        RefreshVaultPanel();
    }

    private void RenameCredentialFolder(string folder)
    {
        if (!_vault.IsUnlocked) return;
        TouchVault();
        var name = Dialogs.Prompt(this, L.T("Renomear pasta"), L.T("Novo caminho da pasta (ex.: Clientes/ACME):"), folder);
        if (string.IsNullOrWhiteSpace(name)) return;
        var wasCollapsed = _vaultCollapsed.Remove(folder);
        _vault.RenameFolder(folder, name);
        if (wasCollapsed) _vaultCollapsed.Add(Sessions.SessionStore.NormalizeFolder(name));
        RefreshVaultPanel();
    }

    private void EditCredential(string id)
    {
        if (!_vault.IsUnlocked || _vault.Find(id) is not { } credential) return;
        TouchVault();
        var editor = new CredentialEditorWindow(L.F("Editar — {0}", credential.Name), credential.Name, credential.Username,
            _vault.Reveal(id), credential.Folder, _vault.Folders())
        {
            Owner = this,
        };
        if (editor.ShowDialog() != true) return;
        _vault.Update(id, editor.ResultName, editor.ResultUsername, editor.ResultPassword, editor.ResultFolder);
        TouchVault();
    }

    private void DeleteCredential(string id)
    {
        if (_vault.Find(id) is not { } credential) return;
        var uses = _store.Sessions.Count(s => s.CredentialId == id);
        var message = uses == 0
            ? L.F("Excluir a credencial \"{0}\"?", credential.Name)
            : L.F("Excluir a credencial \"{0}\"?\nEla é usada por {1} sessões, que voltarão a pedir a senha.", credential.Name, uses);
        if (!Dialogs.Confirm(this, L.T("Excluir credencial"), message, L.T("Excluir"), danger: true)) return;
        _store.UnlinkCredential(id);
        _vault.Delete(id);
        TouchVault();
    }

    /// <summary>Copies the password and wipes the clipboard after a while, unless something else was copied since.</summary>
    private void CopyPassword(string id)
    {
        var password = _vault.Reveal(id);
        if (string.IsNullOrEmpty(password)) return;
        TouchVault();
        try { Clipboard.SetText(password); }
        catch (System.Runtime.InteropServices.COMException) { return; }

        var timer = new DispatcherTimer { Interval = ClipboardClearAfter };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                if (Clipboard.ContainsText() && Clipboard.GetText() == password) Clipboard.Clear();
            }
            catch (System.Runtime.InteropServices.COMException) { }
        };
        timer.Start();
    }
}
