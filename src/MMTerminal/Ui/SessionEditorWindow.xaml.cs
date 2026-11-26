using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using MMTerminal.Core;
using MMTerminal.Native;
using MMTerminal.Sessions;
using MMTerminal.Vault;

namespace MMTerminal.Ui;

public partial class SessionEditorWindow : Window
{

    private readonly SessionInfo _session;
    private readonly VaultStore _vault;
    private readonly Func<Credential?> _createCredential;
    private string? _credentialId;
    private bool _ready;

    /// <summary>Edits a copy; read <see cref="Result"/> after ShowDialog() returns true.</summary>
    /// <param name="createCredential">Opens the "new credential" flow (unlocking the vault if needed).</param>
    public SessionEditorWindow(SessionInfo session, bool isNew, VaultStore vault, Func<Credential?> createCredential)
    {
        InitializeComponent();
        _session = session.Clone();
        _vault = vault;
        _createCredential = createCredential;
        _credentialId = _vault.Find(session.CredentialId)?.Id;
        UpdateCredentialButton();
        Title = isNew ? L.T("Nova sessão") : L.F("Editar sessão — {0}", session.Name);
        SourceInitialized += (_, _) => ThemeManager.ApplyChrome(this);

        (_session.Kind == SessionKind.Rdp ? KindRdp : KindSsh).IsChecked = true;
        NameBox.Text = isNew && _session.Name == _session.Host ? "" : _session.Name;
        FolderBox.Text = _session.Folder;
        HostBox.Text = _session.Host;
        PortBox.Text = _session.Port.ToString();
        UserBox.Text = _session.Username ?? "";
        KeyBox.Text = _session.PrivateKeyPath ?? "";
        NlaBox.IsChecked = _session.RdpNla;
        PasswordByWindowsBox.IsChecked = _session.RdpPasswordByWindows;
        LoadDrives(_session.RdpDrives);
        UpdateKindFields();
        _ready = true;

        Loaded += (_, _) => (string.IsNullOrEmpty(HostBox.Text) ? HostBox : NameBox).Focus();
    }

    public SessionInfo? Result { get; private set; }

    private SessionKind SelectedKind => KindRdp.IsChecked == true ? SessionKind.Rdp : SessionKind.Ssh;

    private void Kind_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        // Follow the protocol's default port unless the user typed a custom one.
        var other = SelectedKind == SessionKind.Rdp ? SessionKind.Ssh : SessionKind.Rdp;
        if (PortBox.Text.Trim() == SessionInfo.DefaultPortFor(other).ToString())
            PortBox.Text = SessionInfo.DefaultPortFor(SelectedKind).ToString();
        UpdateKindFields();
    }

    private void UpdateKindFields()
    {
        KeyPanel.Visibility = SelectedKind == SessionKind.Ssh ? Visibility.Visible : Visibility.Collapsed;
        RdpPanel.Visibility = SelectedKind == SessionKind.Rdp ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- Shared drives (RDP) ----

    private readonly List<CheckBox> _driveBoxes = new();

    /// <summary>One box per drive of this PC, plus drives saved earlier that are not plugged in now.</summary>
    private void LoadDrives(string? setting)
    {
        var all = setting == "*";
        var saved = all || string.IsNullOrWhiteSpace(setting)
            ? []
            : setting.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(l => l.Length > 0).Select(l => char.ToUpperInvariant(l[0])).ToList();
        var letters = new SortedDictionary<char, string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            var letter = char.ToUpperInvariant(drive.Name[0]);
            var label = "";
            // Only local disks are asked for their label: a disconnected network drive can hang IsReady.
            if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                label = drive.VolumeLabel;
            letters[letter] = label.Length > 0 ? $"{letter}:  ({label})" : $"{letter}:";
        }
        foreach (var letter in saved) letters.TryAdd(letter, $"{letter}:");

        foreach (var (letter, text) in letters)
        {
            var box = new CheckBox
            {
                Content = text,
                Tag = letter,
                Margin = new Thickness(0, 4, 16, 0),
                IsChecked = saved.Contains(letter),
            };
            box.SetResourceReference(ForegroundProperty, "Text");
            _driveBoxes.Add(box);
            DriveList.Children.Add(box);
        }
        DrivesBox.IsChecked = all || saved.Count > 0;
        AllDrivesBox.IsChecked = all;
        UpdateDrivesPanel();
    }

    private void DrivesBox_Changed(object sender, RoutedEventArgs e)
    {
        // Turning sharing on starts with every drive, like most people want.
        if (_ready && DrivesBox.IsChecked == true && _driveBoxes.All(b => b.IsChecked != true)) AllDrivesBox.IsChecked = true;
        UpdateDrivesPanel();
    }

    private void AllDrivesBox_Changed(object sender, RoutedEventArgs e) => UpdateDrivesPanel();

    private void UpdateDrivesPanel()
    {
        DrivesPanel.Visibility = DrivesBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var all = AllDrivesBox.IsChecked == true;
        foreach (var box in _driveBoxes) box.IsEnabled = !all;
        DriveList.Opacity = all ? 0.5 : 1;
    }

    /// <summary>The value for <see cref="SessionInfo.RdpDrives"/>: null, "*" or letters like "C,D".</summary>
    private string? SelectedDrives()
    {
        if (DrivesBox.IsChecked != true) return null;
        if (AllDrivesBox.IsChecked == true) return "*";
        var letters = _driveBoxes.Where(b => b.IsChecked == true).Select(b => b.Tag.ToString()).ToList();
        return letters.Count > 0 ? string.Join(",", letters) : null;
    }

    private void UpdateCredentialButton()
    {
        var credential = _vault.Find(_credentialId);
        CredentialButton.Content = credential is null
            ? L.T("Nenhuma — pedir senha ao conectar")
            : credential.Name + (credential.Username is null ? "" : $"  ({credential.Username})");
    }

    private void CredentialButton_Click(object sender, RoutedEventArgs e)
    {
        // A window with search and folders, not a menu: with many credentials a menu runs off the screen.
        var picker = new CredentialPickerWindow(_vault.List(), _credentialId, _vault.FolderOrder) { Owner = this };
        if (picker.ShowDialog() != true) return;
        if (picker.CreateRequested)
        {
            if (_createCredential() is { } created) SelectCredential(created.Id);
        }
        else if (picker.NoneChosen) SelectCredential(null);
        else if (picker.ChosenId is { } id) SelectCredential(id);
    }

    private void SelectCredential(string? id)
    {
        _credentialId = id;
        UpdateCredentialButton();
    }

    private void BrowseKey_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("Chave privada"),
            Filter = L.T("Chaves (id_*, *.pem, *.key, *.ppk)|id_*;*.pem;*.key;*.ppk|Todos os arquivos|*.*"),
            InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh"),
        };
        if (dialog.ShowDialog(this) == true) KeyBox.Text = dialog.FileName;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var host = HostBox.Text.Trim();
        if (host.Length == 0)
        {
            ShowError(L.T("Informe o host."));
            HostBox.Focus();
            return;
        }
        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is <= 0 or > 65535)
        {
            ShowError(L.T("Porta inválida (1–65535)."));
            PortBox.Focus();
            return;
        }

        _session.Kind = SelectedKind;
        _session.Host = host;
        _session.Port = port;
        _session.Name = NameBox.Text.Trim().Length > 0 ? NameBox.Text.Trim() : host;
        _session.Folder = SessionStore.NormalizeFolder(FolderBox.Text);
        _session.Username = UserBox.Text.Trim().Length > 0 ? UserBox.Text.Trim() : null;
        _session.PrivateKeyPath = SelectedKind == SessionKind.Ssh && KeyBox.Text.Trim().Length > 0 ? KeyBox.Text.Trim() : null;
        _session.CredentialId = _credentialId;
        _session.RdpNla = NlaBox.IsChecked == true;
        _session.RdpPasswordByWindows = SelectedKind == SessionKind.Rdp && PasswordByWindowsBox.IsChecked == true;
        _session.RdpDrives = SelectedKind == SessionKind.Rdp ? SelectedDrives() : null;

        Result = _session;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
