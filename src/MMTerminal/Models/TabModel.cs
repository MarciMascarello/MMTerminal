using System.ComponentModel;
using System.Runtime.CompilerServices;
using MMTerminal.Terminal;
using MMTerminal.Ui;

namespace MMTerminal.Models;

public sealed class TabModel : INotifyPropertyChanged
{
    private string _title;
    private string? _toolTip;

    /// <param name="source">What was opened (a ShellProfile or SessionInfo), so the tab can be duplicated.</param>
    public TabModel(string title, string badge, string badgeColor, ITabContent view, object source)
    {
        _title = title;
        Badge = badge;
        BadgeColor = badgeColor;
        View = view;
        Source = source;
        Frame = new TileFrame(this);
    }

    public string Badge { get; }
    public string BadgeColor { get; }
    public ITabContent View { get; }
    public object Source { get; }

    /// <summary>Holds <see cref="View"/> for the tab's whole life; laid out as a tile in MultiExec.</summary>
    public TileFrame Frame { get; }

    /// <summary>The panel the tab is in (it can move to another one).</summary>
    public PanelModel? Panel { get; set; }

    /// <summary>The SSH connection behind this tab, when it is one (feeds the SFTP panel).</summary>
    public SshBackend? Ssh { get; init; }

    /// <summary>File browser for <see cref="Ssh"/>, opened the first time the SFTP panel shows this tab.</summary>
    public Sftp.SftpSession? Sftp { get; set; }

    private bool _synced = true;

    /// <summary>In MultiExec, whether this terminal receives what is typed in the others.</summary>
    public bool Synced
    {
        get => _synced;
        set => Set(ref _synced, value);
    }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    /// <summary>Title reported by the shell itself (OSC 0/2), shown on hover.</summary>
    public string? ToolTip
    {
        get => _toolTip;
        set => Set(ref _toolTip, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
