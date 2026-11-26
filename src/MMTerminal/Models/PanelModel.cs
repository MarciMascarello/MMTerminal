using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using MMTerminal.Ui;

namespace MMTerminal.Models;

/// <summary>What a panel holds: each kind of connection has panels of its own ("SHELL 1", "SSH 1", "RDP 1").</summary>
public enum PanelKind
{
    /// <summary>Local shells (PowerShell, cmd, WSL…); can take part in MultiExec typing.</summary>
    Shell,

    /// <summary>SSH sessions; can take part in MultiExec typing.</summary>
    Ssh,

    /// <summary>Remote desktops only; never receives mirrored typing.</summary>
    Rdp,
}

/// <summary>
/// A panel: a group of tabs shown together — one at a time, or all as an equal-cell grid in MultiExec.
/// It lives in the main window or detached in its own window (another monitor, full screen).
/// </summary>
public sealed class PanelModel : INotifyPropertyChanged
{
    /// <summary>More than this per panel gets unreadable; the next session opens in a new panel.</summary>
    public const int MaxTabs = 12;

    private string _name;
    private TabModel? _selectedTab;
    private bool _synced = true;
    private bool _isActive;
    private PanelWindow? _window;

    public PanelModel(PanelKind kind, string name)
    {
        Kind = kind;
        _name = name;
        Tabs.CollectionChanged += (_, _) =>
        {
            OnChanged(nameof(Count));
            OnChanged(nameof(IsFull));
        };
    }

    public PanelKind Kind { get; }
    public ObservableCollection<TabModel> Tabs { get; } = new();

    /// <summary>The panel's own view (tab strip + terminals); created once and moved between windows.</summary>
    public PanelView View { get; set; } = null!;

    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    public TabModel? SelectedTab
    {
        get => _selectedTab;
        set => Set(ref _selectedTab, value);
    }

    /// <summary>In MultiExec: typing here goes to every synced panel. Off = this panel is a group of its own.</summary>
    public bool Synced
    {
        get => _synced;
        set => Set(ref _synced, value);
    }

    /// <summary>The panel the user is working in (keyboard, new sessions, SFTP).</summary>
    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }

    /// <summary>Its own window when detached; null while it is in the main window.</summary>
    public PanelWindow? Window
    {
        get => _window;
        set
        {
            if (!Set(ref _window, value)) return;
            OnChanged(nameof(IsDetached));
            OnChanged(nameof(DetachedVisibility));
        }
    }

    public bool IsDetached => _window is not null;
    public int Count => Tabs.Count;
    public bool IsFull => Tabs.Count >= MaxTabs;

    /// <summary>Order of last use, so new sessions go to the panel used most recently.</summary>
    public long LastUsed { get; set; }

    /// <summary>Terminals (shells and SSH) take part in MultiExec; remote desktops never do.</summary>
    public bool IsText => Kind != PanelKind.Rdp;

    public string KindGlyph => Kind switch
    {
        PanelKind.Rdp => "",   // monitor
        PanelKind.Ssh => "",   // globe, like the sessions list
        _ => "",               // command prompt
    };
    public Visibility DetachedVisibility => IsDetached ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnChanged(name!);
        return true;
    }
}
