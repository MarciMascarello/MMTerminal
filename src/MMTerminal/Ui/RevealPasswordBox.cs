using System.Windows;
using System.Windows.Controls;
using MMTerminal.Core;

namespace MMTerminal.Ui;

/// <summary>A password field with an eye button that shows/hides what was typed.</summary>
public sealed class RevealPasswordBox : UserControl
{
    private const string ShowGlyph = ""; // eye
    private const string HideGlyph = ""; // eye crossed out

    private readonly PasswordBox _hidden;
    private readonly TextBox _plain;
    private readonly Button _toggle;

    public RevealPasswordBox()
    {
        _hidden = new PasswordBox { Style = (Style)Application.Current.FindResource("PasswordField") };
        _plain = new TextBox { Style = (Style)Application.Current.FindResource("SearchBox"), Visibility = Visibility.Collapsed };
        _toggle = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButton"),
            Content = ShowGlyph,
            ToolTip = L.T("Mostrar senha"),
            Margin = new Thickness(6, 0, 0, 0),
        };
        _toggle.Click += (_, _) => SetRevealed(!IsRevealed);

        var fields = new Grid();
        fields.Children.Add(_hidden);
        fields.Children.Add(_plain);
        var layout = new DockPanel();
        DockPanel.SetDock(_toggle, Dock.Right);
        layout.Children.Add(_toggle);
        layout.Children.Add(fields);
        Content = layout;
    }

    public bool IsRevealed => _plain.Visibility == Visibility.Visible;

    public string Password
    {
        get => IsRevealed ? _plain.Text : _hidden.Password;
        set
        {
            _hidden.Password = value;
            _plain.Text = value;
        }
    }

    public void Clear() => Password = "";

    public void SelectAll()
    {
        if (IsRevealed) _plain.SelectAll();
        else _hidden.SelectAll();
    }

    /// <summary>Focuses whichever inner field is showing.</summary>
    public new bool Focus() => IsRevealed ? _plain.Focus() : _hidden.Focus();

    private void SetRevealed(bool reveal)
    {
        if (reveal == IsRevealed) return;
        if (reveal)
        {
            _plain.Text = _hidden.Password;
            _hidden.Visibility = Visibility.Collapsed;
            _plain.Visibility = Visibility.Visible;
            _plain.CaretIndex = _plain.Text.Length;
        }
        else
        {
            _hidden.Password = _plain.Text;
            _plain.Visibility = Visibility.Collapsed;
            _hidden.Visibility = Visibility.Visible;
        }
        _toggle.Content = reveal ? HideGlyph : ShowGlyph;
        _toggle.ToolTip = reveal ? L.T("Ocultar senha") : L.T("Mostrar senha");
        Focus();
    }
}
