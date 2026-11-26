using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using MMTerminal.Sessions;

namespace MMTerminal.Models;

/// <summary>A folder or a saved session in the sessions tree.</summary>
public sealed class SidebarNode : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _isMarked;

    public event PropertyChangedEventHandler? PropertyChanged;

    private SidebarNode(string name, string folderPath, SessionInfo? session)
    {
        Name = name;
        FolderPath = folderPath;
        Session = session;
    }

    public static SidebarNode ForFolder(string path) => new(SessionStore.LeafOf(path), path, null);
    public static SidebarNode ForSession(SessionInfo session) => new(session.Name, session.Folder, session);

    public string Name { get; }

    /// <summary>For a folder, its own full path; for a session, the folder it lives in.</summary>
    public string FolderPath { get; }

    public SessionInfo? Session { get; }
    public bool IsFolder => Session is null;
    public ObservableCollection<SidebarNode> Children { get; } = new();

    public string? Badge => Session?.Badge;
    public string? BadgeColor => Session?.BadgeColor;

    /// <summary>Muted text after the name: target for sessions, item count for folders.</summary>
    public string Detail { get; set; } = "";

    public Visibility FolderVisibility => IsFolder ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BadgeVisibility => IsFolder ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Bound two-way to the tree item, so a node can come back selected after the tree is rebuilt.</summary>
    public bool IsSelected { get; set; }

    /// <summary>Part of the multi-selection (Ctrl/Shift+click) of sessions to open together.</summary>
    public bool IsMarked
    {
        get => _isMarked;
        set
        {
            if (_isMarked == value) return;
            _isMarked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMarked)));
        }
    }

    /// <summary>Raised when the user expands/collapses the folder, so the state can be remembered.</summary>
    public Action<SidebarNode, bool>? ExpandedChanged { get; set; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            ExpandedChanged?.Invoke(this, value);
        }
    }
}
