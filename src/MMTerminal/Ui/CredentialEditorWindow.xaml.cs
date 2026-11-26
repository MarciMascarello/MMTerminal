using System.Windows;
using MMTerminal.Core;
using MMTerminal.Native;

namespace MMTerminal.Ui;

public partial class CredentialEditorWindow : Window
{

    /// <param name="currentPassword">Shown (masked) when editing; the vault must be unlocked to pass it.</param>
    /// <param name="folders">Folders already in use, listed under the field as a reminder.</param>
    public CredentialEditorWindow(string title, string name, string? username, string? currentPassword,
        string folder = "", IReadOnlyList<string>? folders = null)
    {
        InitializeComponent();
        Title = title;
        SourceInitialized += (_, _) => ThemeManager.ApplyChrome(this);
        NameBox.Text = name;
        FolderBox.Text = folder;
        var existing = folders?.Where(f => !f.Contains('/')).ToList() ?? [];
        FolderHint.Text = existing.Count > 0 ? L.F("Pastas: {0}", string.Join(" · ", existing)) : "";
        FolderHint.Visibility = existing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UserBox.Text = username ?? "";
        PasswordInput.Password = currentPassword ?? "";
        Loaded += (_, _) =>
        {
            if (NameBox.Text.Length == 0) NameBox.Focus();
            else PasswordInput.Focus();
        };
    }

    public string ResultName { get; private set; } = "";
    public string? ResultUsername { get; private set; }
    public string ResultPassword { get; private set; } = "";
    public string ResultFolder { get; private set; } = "";

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var user = UserBox.Text.Trim();
        if (name.Length == 0) name = user;
        if (name.Length == 0)
        {
            ErrorText.Text = L.T("Dê um nome à credencial (ou informe o usuário).");
            ErrorText.Visibility = Visibility.Visible;
            NameBox.Focus();
            return;
        }

        ResultName = name;
        ResultUsername = user.Length > 0 ? user : null;
        ResultPassword = PasswordInput.Password;
        ResultFolder = FolderBox.Text.Trim();
        DialogResult = true;
    }
}
