using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Sessions;
using MMTerminal.Sftp;
using MMTerminal.Ui;

namespace MMTerminal;

/// <summary>SFTP side panel: follows the active SSH tab and browses that server with the same login.</summary>
public partial class MainWindow
{
    private static readonly TimeSpan FollowDelay = TimeSpan.FromMilliseconds(600);
    private const long DragOutLimit = 200L * 1024 * 1024;

    private TabModel? _sftpTab;
    private int _sftpLoadVersion;
    private DispatcherTimer? _followTimer;
    private TabModel? _followTab;
    private Point _sftpDragStart;
    private bool _sftpDragArmed;
    private bool _sftpDraggingOut;

    public ObservableCollection<SftpRow> SftpRows { get; } = new();

    private bool SftpPanelShown => _settings.SidebarVisible && SftpPanel.Visibility == Visibility.Visible;

    private void OnSshConnected(TabModel tab)
    {
        // The panel never opens by itself: the user clicks the SFTP icon, and it always shows the selected tab.
        if (ReferenceEquals(tab, _sftpTab) || (ReferenceEquals(ActiveTab, tab) && SftpPanelShown))
        {
            _sftpTab = null; // force a reload for this tab
            RefreshSftpPanel();
        }
    }

    // ---- Follow the terminal's folder ----

    /// <summary>Called for keystrokes typed in an SSH tab: after Enter, check where the shell is now.</summary>
    private void NoteSshInput(TabModel tab, string data)
    {
        if (!_settings.SftpFollowTerminal || tab.Ssh is null || !data.Contains('\r')) return;
        _followTab = tab;
        if (_followTimer is null)
        {
            _followTimer = new DispatcherTimer { Interval = FollowDelay };
            _followTimer.Tick += async (_, _) =>
            {
                _followTimer.Stop();
                await FollowTerminalFolderAsync(_followTab);
            };
        }
        _followTimer.Stop();
        _followTimer.Start();
    }

    private async Task FollowTerminalFolderAsync(TabModel? tab)
    {
        if (tab?.Ssh is null || !ReferenceEquals(tab, _sftpTab) || !SftpPanelShown || tab.Sftp is null) return;
        var folder = await tab.Ssh.QueryShellDirectoryAsync();
        if (folder is null || !ReferenceEquals(tab, _sftpTab) || folder == tab.Sftp.CurrentPath) return;
        await LoadSftpAsync(folder);
    }

    private void SftpFollow_Click(object sender, RoutedEventArgs e)
    {
        _settings.SftpFollowTerminal = !_settings.SftpFollowTerminal;
        UpdateFollowButton();
        if (_settings.SftpFollowTerminal) _ = FollowTerminalFolderAsync(_sftpTab);
    }

    private void UpdateFollowButton()
    {
        SftpFollowButton.SetResourceReference(ForegroundProperty, _settings.SftpFollowTerminal ? "Accent" : "Muted");
        SftpFollowButton.ToolTip = _settings.SftpFollowTerminal
            ? L.T("Seguindo a pasta do terminal (clique para desligar)")
            : L.T("Seguir a pasta do terminal (desligado)");
    }

    /// <summary>Shows the file browser of the selected tab, or a hint when it is not an SSH tab.</summary>
    private void RefreshSftpPanel()
    {
        var tab = ActiveTab;
        if (tab?.Ssh is null)
        {
            _sftpTab = null;
            SftpRows.Clear();
            SftpHeader.Text = "SFTP";
            SftpToolbar.Visibility = SftpPathBox.Visibility = Visibility.Collapsed;
            SftpStatus.Text = "";
            ShowSftpHint(L.T("Selecione uma aba SSH para navegar nos arquivos do servidor.\n\nArraste arquivos do Explorer para cá para enviá-los; duplo clique abre um arquivo."));
            return;
        }
        SftpHeader.Text = $"SFTP · {tab.Title}";
        UpdateFollowButton();
        if (ReferenceEquals(tab, _sftpTab)) return;
        _sftpTab = tab;
        _ = LoadThenFollowAsync(tab);
    }

    private async Task LoadThenFollowAsync(TabModel tab)
    {
        await LoadSftpAsync(tab.Sftp?.CurrentPath);
        if (_settings.SftpFollowTerminal) await FollowTerminalFolderAsync(tab);
    }

    private void ShowSftpHint(string text)
    {
        SftpHint.Text = text;
        SftpHint.Visibility = Visibility.Visible;
    }

    private async Task LoadSftpAsync(string? path)
    {
        var tab = _sftpTab;
        if (tab?.Ssh is null) return;
        var version = ++_sftpLoadVersion;

        if (tab.Ssh.CreateSideConnectionInfo() is null)
        {
            SftpRows.Clear();
            SftpToolbar.Visibility = SftpPathBox.Visibility = Visibility.Collapsed;
            ShowSftpHint(L.T("Aguardando o login da sessão SSH…\nO painel abre sozinho quando a sessão conectar."));
            return;
        }

        tab.Sftp ??= new SftpSession(tab.Ssh.CreateSideConnectionInfo, tab.Ssh.Session.Host, tab.Ssh.Session.Port, KnownHosts.Instance);
        SftpToolbar.Visibility = SftpPathBox.Visibility = Visibility.Visible;
        SftpStatus.Text = L.T("Carregando…");
        try
        {
            var entries = await tab.Sftp.ListAsync(path);
            if (version != _sftpLoadVersion || !ReferenceEquals(tab, _sftpTab)) return; // user moved on meanwhile
            SftpRows.Clear();
            foreach (var entry in entries) SftpRows.Add(new SftpRow(entry));
            SftpPathBox.Text = tab.Sftp.CurrentPath;
            SftpHint.Visibility = Visibility.Collapsed;
            if (entries.Count == 0) ShowSftpHint(L.T("Pasta vazia. Arraste arquivos do Explorer para cá para enviá-los."));
            var folders = entries.Count(e => e.IsDirectory);
            SftpStatus.Text = L.F("{0} pastas · {1} arquivos", folders, entries.Count - folders);
        }
        catch (Exception ex)
        {
            if (version != _sftpLoadVersion) return;
            Log.Error("SFTP list", ex);
            SftpStatus.Text = L.F("Erro: {0}", ex.Message);
        }
    }

    private SftpSession? CurrentSftp => _sftpTab?.Sftp;
    private string CurrentSftpPath => CurrentSftp?.CurrentPath ?? "";
    private IEnumerable<RemoteEntry> SelectedSftpEntries => SftpList.SelectedItems.OfType<SftpRow>().Select(r => r.Entry).ToList();

    // ---- Navigation ----

    private void SftpUp_Click(object sender, RoutedEventArgs e) => _ = LoadSftpAsync(SftpSession.ParentOf(CurrentSftpPath));
    private void SftpHome_Click(object sender, RoutedEventArgs e) => _ = LoadSftpAsync(CurrentSftp?.HomePath);
    private void SftpRefresh_Click(object sender, RoutedEventArgs e) => _ = LoadSftpAsync(CurrentSftpPath);

    private void SftpPathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var path = SftpPathBox.Text.Trim();
        if (path.Length > 0) _ = LoadSftpAsync(path);
    }

    private void SftpList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SftpRow row) OpenSftpEntry(row.Entry);
    }

    private void SftpList_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when SftpList.SelectedItem is SftpRow row:
                OpenSftpEntry(row.Entry);
                break;
            case Key.Back:
                _ = LoadSftpAsync(SftpSession.ParentOf(CurrentSftpPath));
                break;
            case Key.F5:
                _ = LoadSftpAsync(CurrentSftpPath);
                break;
            case Key.F2 when SftpList.SelectedItem is SftpRow row:
                _ = RenameSftpAsync(row.Entry);
                break;
            case Key.Delete when SftpList.SelectedItems.Count > 0:
                _ = DeleteSftpAsync(SelectedSftpEntries);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OpenSftpEntry(RemoteEntry entry)
    {
        if (entry.IsDirectory) _ = LoadSftpAsync(entry.FullName);
        else _ = OpenRemoteFileAsync(entry);
    }

    // ---- Context menu ----

    private void SftpList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = SftpList.ContextMenu!;
        menu.Items.Clear();
        if (CurrentSftp is null)
        {
            e.Handled = true;
            return;
        }

        var selected = SelectedSftpEntries.ToList();
        if (selected.Count == 1)
        {
            var entry = selected[0];
            menu.Items.Add(MenuEntry(entry.IsDirectory ? L.T("Abrir pasta") : L.T("Abrir"), () => OpenSftpEntry(entry), "", "Enter", bold: true));
        }
        if (selected.Count > 0)
        {
            menu.Items.Add(MenuEntry(selected.Count == 1 ? L.T("Baixar para…") : L.F("Baixar {0} itens para…", selected.Count),
                () => _ = DownloadSftpAsync(selected), ""));
        }
        if (selected.Count == 1)
        {
            var entry = selected[0];
            menu.Items.Add(MenuEntry(L.T("Renomear…"), () => _ = RenameSftpAsync(entry), "", "F2"));
            menu.Items.Add(MenuEntry(L.T("Copiar caminho"), () => Clipboard.SetText(entry.FullName), ""));
        }
        if (selected.Count > 0)
        {
            menu.Items.Add(MenuEntry(L.T("Excluir"), () => _ = DeleteSftpAsync(selected), "", "Del"));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(MenuEntry(L.T("Nova pasta…"), () => _ = NewSftpFolderAsync(), ""));
        menu.Items.Add(MenuEntry(L.T("Enviar arquivos…"), PickAndUpload, ""));
        menu.Items.Add(MenuEntry(L.T("Atualizar"), () => _ = LoadSftpAsync(CurrentSftpPath), "", "F5"));
    }

    // ---- Operations ----

    private void SftpNewFolder_Click(object sender, RoutedEventArgs e) => _ = NewSftpFolderAsync();
    private void SftpUpload_Click(object sender, RoutedEventArgs e) => PickAndUpload();

    private void SftpDownload_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedSftpEntries.ToList();
        if (selected.Count == 0)
        {
            SftpStatus.Text = L.T("Selecione um ou mais itens para baixar (Ctrl+clique seleciona vários).");
            return;
        }
        _ = DownloadSftpAsync(selected);
    }

    private async Task NewSftpFolderAsync()
    {
        if (CurrentSftp is not { } sftp) return;
        var name = Dialogs.Prompt(this, L.T("Nova pasta"), L.F("Nova pasta em {0}:", sftp.CurrentPath));
        if (string.IsNullOrWhiteSpace(name)) return;
        await RunSftpAsync(L.F("Criando {0}…", name), () => sftp.CreateDirectoryAsync(SftpSession.Combine(sftp.CurrentPath, name)));
    }

    private async Task RenameSftpAsync(RemoteEntry entry)
    {
        if (CurrentSftp is not { } sftp) return;
        var name = Dialogs.Prompt(this, L.T("Renomear"), L.T("Novo nome:"), entry.Name);
        if (string.IsNullOrWhiteSpace(name) || name == entry.Name) return;
        var target = SftpSession.Combine(SftpSession.ParentOf(entry.FullName), name);
        await RunSftpAsync(L.F("Renomeando {0}…", entry.Name), () => sftp.RenameAsync(entry.FullName, target));
    }

    private async Task DeleteSftpAsync(IEnumerable<RemoteEntry> entries)
    {
        if (CurrentSftp is not { } sftp) return;
        var list = entries.ToList();
        if (list.Count == 0) return;
        var what = list.Count == 1 ? $"\"{list[0].Name}\"" : L.F("{0} itens", list.Count);
        var folders = list.Any(e => e.IsDirectory) ? "\n" + L.T("Pastas são excluídas com todo o conteúdo.") : "";
        var message = L.F("Excluir {0} de {1}?", what, sftp.CurrentPath) + folders + "\n" + L.T("Não há como desfazer.");
        if (!Dialogs.Confirm(this, L.T("Excluir no servidor"), message, L.T("Excluir"), danger: true))
            return;
        await RunSftpAsync(L.F("Excluindo {0}…", what), async () =>
        {
            foreach (var entry in list) await sftp.DeleteAsync(entry);
        });
    }

    private void PickAndUpload()
    {
        if (CurrentSftp is null) return;
        var dialog = new OpenFileDialog { Title = L.F("Enviar para {0}", CurrentSftpPath), Multiselect = true };
        if (dialog.ShowDialog(this) == true) _ = UploadSftpAsync(dialog.FileNames);
    }

    private void SftpList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = CurrentSftp is not null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void SftpList_Drop(object sender, DragEventArgs e)
    {
        // Our own drag-out landing back on the list would re-upload the temp copies.
        if (!_sftpDraggingOut && e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) _ = UploadSftpAsync(paths);
        e.Handled = true;
    }

    // ---- Drag to Explorer = download ----

    private void SftpList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _sftpDragStart = e.GetPosition(SftpList);
        _sftpDragArmed = (e.OriginalSource as FrameworkElement)?.DataContext is SftpRow;
    }

    private void SftpList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_sftpDragArmed || e.LeftButton != MouseButtonState.Pressed || CurrentSftp is null) return;
        var delta = e.GetPosition(SftpList) - _sftpDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _sftpDragArmed = false;
        StartSftpDragOut(SelectedSftpEntries.ToList());
    }

    /// <summary>
    /// Explorer needs real files at drop time, so the selection is downloaded to a temp folder first
    /// (the window keeps painting meanwhile), then handed over as an ordinary file drag.
    /// </summary>
    private void StartSftpDragOut(List<RemoteEntry> entries)
    {
        if (CurrentSftp is not { } sftp || entries.Count == 0) return;
        if (entries.Any(e => e.IsDirectory) || entries.Sum(e => e.Size) > DragOutLimit)
        {
            SftpStatus.Text = L.T("Para pastas ou arquivos grandes use o botão direito → Baixar para…");
            return;
        }

        var folder = Path.Combine(AppPaths.CacheDir, "sftp-drag", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var download = Task.Run(async () =>
        {
            foreach (var entry in entries) await sftp.DownloadAsync(entry, Path.Combine(folder, entry.Name), null);
        });

        SftpStatus.Text = entries.Count == 1 ? L.F("Preparando {0}…", entries[0].Name) : L.F("Preparando {0} arquivos…", entries.Count);
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            WaitPumping(download);
        }
        catch (Exception ex)
        {
            Log.Error("SFTP drag-out", ex);
            SftpStatus.Text = L.F("Erro: {0}", ex.Message);
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        SftpStatus.Text = L.T("Solte no Explorer para salvar.");
        var paths = entries.Select(e => Path.Combine(folder, e.Name)).ToArray();
        _sftpDraggingOut = true;
        try
        {
            var result = DragDrop.DoDragDrop(SftpList, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy);
            SftpStatus.Text = result == DragDropEffects.None ? "" : L.T("Arquivo copiado para o Windows.");
        }
        finally
        {
            _sftpDraggingOut = false;
        }
    }

    /// <summary>Waits for a task on the UI thread while still processing window messages.</summary>
    private static void WaitPumping(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private async Task UploadSftpAsync(IReadOnlyList<string> localPaths)
    {
        if (CurrentSftp is not { } sftp) return;
        var target = sftp.CurrentPath;
        await RunSftpAsync(L.T("Enviando…"), async () =>
        {
            for (var i = 0; i < localPaths.Count; i++)
            {
                var name = Path.GetFileName(localPaths[i].TrimEnd('\\'));
                var prefix = localPaths.Count > 1 ? $"({i + 1}/{localPaths.Count}) " : "";
                var progress = new Progress<long>(bytes => SftpStatus.Text = L.F("Enviando {0}{1} · {2}", prefix, name, SftpRow.FormatSize(bytes)));
                await sftp.UploadAsync(localPaths[i], target, progress);
            }
        });
    }

    private async Task DownloadSftpAsync(IReadOnlyList<RemoteEntry> entries)
    {
        if (CurrentSftp is not { } sftp || entries.Count == 0) return;

        string? folder;
        if (entries.Count == 1 && !entries[0].IsDirectory)
        {
            var save = new SaveFileDialog { Title = L.T("Baixar arquivo"), FileName = entries[0].Name };
            if (save.ShowDialog(this) != true) return;
            var file = save.FileName;
            await RunSftpAsync(L.F("Baixando {0}…", entries[0].Name), () =>
                sftp.DownloadAsync(entries[0], file, new Progress<long>(b => SftpStatus.Text = L.F("Baixando {0} · {1}", entries[0].Name, SftpRow.FormatSize(b)))),
                reload: false, done: L.F("Baixado: {0}", file));
            return;
        }

        var pick = new OpenFolderDialog { Title = L.T("Baixar para a pasta") };
        if (pick.ShowDialog(this) != true) return;
        folder = pick.FolderName;
        await RunSftpAsync(L.T("Baixando…"), async () =>
        {
            foreach (var entry in entries)
            {
                var progress = new Progress<long>(b => SftpStatus.Text = L.F("Baixando {0} · {1}", entry.Name, SftpRow.FormatSize(b)));
                await sftp.DownloadAsync(entry, Path.Combine(folder, entry.Name), progress);
            }
        }, reload: false, done: L.F("Baixado em {0}", folder));
    }

    /// <summary>Double-click on a file: download to a temp folder and open it with its Windows app.</summary>
    private async Task OpenRemoteFileAsync(RemoteEntry entry)
    {
        if (CurrentSftp is not { } sftp) return;
        var folder = Path.Combine(AppPaths.CacheDir, "sftp", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var local = Path.Combine(folder, entry.Name);
        await RunSftpAsync(L.F("Abrindo {0}…", entry.Name), () => sftp.DownloadAsync(entry, local, null), reload: false,
            done: L.T("Aberto a partir de uma cópia local (alterações não voltam ao servidor)."));
        if (File.Exists(local))
        {
            try { Process.Start(new ProcessStartInfo(local) { UseShellExecute = true }); }
            catch (Exception ex) { SftpStatus.Text = L.F("Não foi possível abrir: {0}", ex.Message); }
        }
    }

    /// <summary>Runs an operation with status text and error reporting, then reloads the folder.</summary>
    private async Task RunSftpAsync(string status, Func<Task> operation, bool reload = true, string? done = null)
    {
        SftpStatus.Text = status;
        try
        {
            await operation();
            if (reload) await LoadSftpAsync(CurrentSftpPath);
            if (done is not null) SftpStatus.Text = done;
        }
        catch (Exception ex)
        {
            Log.Error("SFTP", ex);
            SftpStatus.Text = L.F("Erro: {0}", ex.Message);
            if (reload) await LoadSftpAsync(CurrentSftpPath);
        }
    }
}
