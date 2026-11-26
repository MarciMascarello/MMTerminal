using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MMTerminal.Core;
using MMTerminal.Native;

namespace MMTerminal.Ui;

/// <summary>Small dark dialogs (confirm / info / text and password prompts) matching the app theme, instead of MessageBox.</summary>
public static class Dialogs
{

    public static bool Confirm(Window owner, string title, string message, string okText = "OK", bool danger = false) =>
        Show(owner, title, message, okText, L.T("Cancelar"), danger, [], null, null);

    public static void Info(Window owner, string title, string message) =>
        Show(owner, title, message, "OK", cancelText: null, danger: false, [], null, null);

    /// <summary>
    /// Several answers. Returns the index of the chosen one; Esc or closing the window returns -1.
    /// The first button is the default (Enter).
    /// </summary>
    public static int Choose(Window owner, string title, string message, params string[] options)
    {
        var window = NewWindow(owner, title);
        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16), MinWidth = 380, MaxWidth = 560 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var chosen = -1;
        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = options[i],
                Style = Res<Style>(i == 0 ? "AccentButton" : "DialogButton"),
                IsDefault = i == 0,
            };
            button.Click += (_, _) =>
            {
                chosen = index;
                window.DialogResult = true;
            };
            buttons.Children.Add(button);
        }
        panel.Children.Add(buttons);
        window.Content = panel;
        window.Loaded += (_, _) => ((Button)buttons.Children[0]).Focus();
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) window.DialogResult = false;
        };
        window.ShowDialog();
        return chosen;
    }

    public static string? Prompt(Window owner, string title, string label, string initial = "")
    {
        var box = new TextBox { Text = initial, Style = Res<Style>("SearchBox"), Margin = new Thickness(0, 8, 0, 0) };
        return Show(owner, title, label, "OK", L.T("Cancelar"), danger: false, [box], box, null) ? box.Text.Trim() : null;
    }

    public sealed record LoginResult(string Username, string Password, bool Save);

    /// <summary>User + password (+ "save to vault") for connections that cannot ask in a terminal, like RDP.</summary>
    public static LoginResult? PromptLogin(Window owner, string title, string message, string? username, bool offerSave)
    {
        var userBox = new TextBox { Text = username ?? "", Style = Res<Style>("SearchBox"), Tag = L.T("usuário ou DOMÍNIO\\usuário") };
        var passwordBox = new RevealPasswordBox();
        var save = new CheckBox
        {
            Content = L.T("Salvar no cofre do Mᴹ Terminal"),
            Foreground = Res<System.Windows.Media.Brush>("Text"),
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = offerSave ? Visibility.Visible : Visibility.Collapsed,
        };
        var inputs = new List<UIElement>
        {
            new TextBlock { Text = L.T("Usuário"), Style = Res<Style>("FieldLabel") },
            userBox,
            new TextBlock { Text = L.T("Senha"), Style = Res<Style>("FieldLabel") },
            passwordBox,
            save,
        };
        string? Validate() => userBox.Text.Trim().Length == 0 ? L.T("Informe o usuário.") : null;

        Control focus = userBox.Text.Length == 0 ? userBox : passwordBox;
        return Show(owner, title, message, L.T("Conectar"), L.T("Cancelar"), danger: false, inputs, focus, Validate)
            ? new LoginResult(userBox.Text.Trim(), passwordBox.Password, save.IsChecked == true)
            : null;
    }

    /// <param name="confirm">Adds a second field that must match (for creating/changing a password).</param>
    public static string? PromptPassword(Window owner, string title, string message, bool confirm = false,
        int minLength = 0, string okText = "OK")
    {
        var first = new RevealPasswordBox();
        var second = new RevealPasswordBox();
        var inputs = new List<UIElement>
        {
            new TextBlock { Text = confirm ? L.T("Senha") : L.T("Senha mestra"), Style = Res<Style>("FieldLabel") },
            first,
        };
        if (confirm)
        {
            inputs.Add(new TextBlock { Text = L.T("Confirmar senha"), Style = Res<Style>("FieldLabel") });
            inputs.Add(second);
        }

        string? Validate()
        {
            if (first.Password.Length < Math.Max(1, minLength))
                return minLength > 1 ? L.F("Use pelo menos {0} caracteres.", minLength) : L.T("Digite a senha.");
            if (confirm && first.Password != second.Password) return L.T("As senhas não conferem.");
            return null;
        }

        return Show(owner, title, message, okText, L.T("Cancelar"), danger: false, inputs, first, Validate) ? first.Password : null;
    }

    private static Window NewWindow(Window owner, string title)
    {
        var window = new Window
        {
            Title = title,
            Owner = owner,
            Icon = owner.Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Res<System.Windows.Media.Brush>("Panel"),
            Foreground = Res<System.Windows.Media.Brush>("Text"),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 13,
        };
        window.SourceInitialized += (_, _) => ThemeManager.ApplyChrome(window);
        return window;
    }

    private static bool Show(Window owner, string title, string message, string okText, string? cancelText,
        bool danger, IList<UIElement> inputs, Control? focus, Func<string?>? validate)
    {
        var window = NewWindow(owner, title);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16), MinWidth = 340, MaxWidth = 520 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 20 });
        foreach (var input in inputs) panel.Children.Add(input);
        var error = new TextBlock
        {
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF0, 0x7A, 0x84)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        panel.Children.Add(error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        if (cancelText is not null)
            buttons.Children.Add(new Button { Content = cancelText, Style = Res<Style>("DialogButton"), IsCancel = true });
        var ok = new Button
        {
            Content = okText,
            Style = Res<Style>(danger ? "DangerButton" : "AccentButton"),
            IsDefault = true,
            IsCancel = cancelText is null,
        };
        ok.Click += (_, _) =>
        {
            var problem = validate?.Invoke();
            if (problem is null)
            {
                window.DialogResult = true;
                return;
            }
            error.Text = problem;
            error.Visibility = Visibility.Visible;
        };
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        window.Content = panel;

        window.Loaded += (_, _) =>
        {
            if (focus is null)
            {
                ok.Focus();
                return;
            }
            if (focus is RevealPasswordBox password) password.Focus();
            else focus.Focus();
            if (focus is TextBox box) box.SelectAll();
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) window.DialogResult = false;
        };

        return window.ShowDialog() == true;
    }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);
}
