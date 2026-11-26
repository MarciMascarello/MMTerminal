using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Sessions;
using MMTerminal.Ui;

namespace MMTerminal;

/// <summary>
/// Several sessions selected at once (Ctrl+click, Shift+click, Ctrl+A) and opened together —
/// optionally straight into MultiExec, which is what the multi-selection is mostly for.
/// </summary>
public partial class MainWindow
{
    private const int ConfirmOpenAbove = 15;

    /// <summary>Ids of the marked sessions; kept across tree rebuilds and searches.</summary>
    private readonly HashSet<string> _marked = new();
    private string? _markAnchor;

    private int MarkedCount => _marked.Count;

    /// <summary>Called from the tree's PreviewMouseLeftButtonDown. Returns true when the click was a selection gesture.</summary>
    private bool HandleMarkClick(SidebarNode? node)
    {
        var mods = Keyboard.Modifiers;
        if (node is null) return false;

        if (mods == ModifierKeys.Control)
        {
            // Like Explorer: the item that was already selected joins the selection.
            if (_marked.Count == 0 && SelectedNode is { Session: { } current } && !ReferenceEquals(SelectedNode, node))
                _marked.Add(current.Id);
            if (node.Session is { } session)
            {
                if (!_marked.Remove(session.Id)) _marked.Add(session.Id);
                _markAnchor = session.Id;
            }
            else
            {
                // A folder toggles every session inside it.
                var inside = SessionsUnder(node).Select(s => s.Id).ToList();
                if (inside.All(_marked.Contains)) _marked.ExceptWith(inside);
                else _marked.UnionWith(inside);
            }
            RefreshMarks();
            return true;
        }

        if (mods == ModifierKeys.Shift && node.Session is { } end)
        {
            var visible = VisibleSessionNodes().Select(n => n.Session!.Id).ToList();
            var anchor = _markAnchor ?? (SelectedNode?.Session?.Id);
            var from = anchor is null ? -1 : visible.IndexOf(anchor);
            var to = visible.IndexOf(end.Id);
            if (from < 0) from = to;
            _marked.Clear();
            for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++) _marked.Add(visible[i]);
            RefreshMarks();
            return true;
        }

        // Plain click: back to a single selection.
        if (mods == ModifierKeys.None)
        {
            _markAnchor = node.Session?.Id;
            if (_marked.Count > 0)
            {
                _marked.Clear();
                RefreshMarks();
            }
        }
        return false;
    }

    /// <summary>
    /// Shift+↑/↓ grows or shrinks the selection from the anchor, like Explorer; plain ↑/↓ goes back to
    /// a single selection. Runs in Preview because the TreeView consumes arrow keys itself.
    /// </summary>
    private void SessionTree_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down)) return;
        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            _markAnchor = null;
            ClearMarks();
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Shift) return;
        e.Handled = true;
        ExtendMarks(down: e.Key == Key.Down);
    }

    private void ExtendMarks(bool down)
    {
        var visible = VisibleSessionNodes().ToList();
        if (visible.Count == 0) return;
        var ids = visible.Select(n => n.Session!.Id).ToList();

        // The cursor is the focused row; on a folder, start from the first session below/above it.
        var current = SelectedNode;
        var cursor = current?.Session is { } s ? ids.IndexOf(s.Id) : -1;
        int next;
        if (cursor < 0)
        {
            next = down ? 0 : ids.Count - 1;
            if (current is not null)
            {
                var order = AllVisibleNodes().ToList();
                var at = order.IndexOf(current);
                var after = order.Skip(at + 1).FirstOrDefault(n => n.Session is not null);
                var before = order.Take(at).LastOrDefault(n => n.Session is not null);
                var pick = down ? after : before;
                if (pick is not null) next = ids.IndexOf(pick.Session!.Id);
            }
        }
        else
        {
            next = Math.Clamp(cursor + (down ? 1 : -1), 0, ids.Count - 1);
        }

        _markAnchor ??= cursor >= 0 ? ids[cursor] : ids[next];
        var from = ids.IndexOf(_markAnchor);
        if (from < 0) from = next;
        _marked.Clear();
        for (var i = Math.Min(from, next); i <= Math.Max(from, next); i++) _marked.Add(ids[i]);
        RefreshMarks();
        FocusNode(visible[next]);
    }

    /// <summary>Moves keyboard focus (and the tree's own selection) to a node, scrolling it into view.</summary>
    private void FocusNode(SidebarNode node)
    {
        var chain = new List<SidebarNode>();
        bool Find(IEnumerable<SidebarNode> nodes)
        {
            foreach (var n in nodes)
            {
                chain.Add(n);
                if (ReferenceEquals(n, node) || Find(n.Children)) return true;
                chain.RemoveAt(chain.Count - 1);
            }
            return false;
        }
        if (!Find(SidebarRoots)) return;

        ItemsControl parent = SessionTree;
        foreach (var n in chain)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(n) is not TreeViewItem item)
            {
                // Virtualized away: realize it and try again.
                parent.UpdateLayout();
                if (parent is TreeViewItem p) p.BringIntoView();
                if (parent.ItemContainerGenerator.ContainerFromItem(n) is not TreeViewItem again) return;
                item = again;
            }
            parent = item;
        }
        var target = (TreeViewItem)parent;
        target.BringIntoView();
        target.Focus();
    }

    /// <summary>Every row the user can see (folders and sessions), top to bottom.</summary>
    private IEnumerable<SidebarNode> AllVisibleNodes()
    {
        IEnumerable<SidebarNode> Walk(IEnumerable<SidebarNode> nodes)
        {
            foreach (var node in nodes)
            {
                yield return node;
                if (node.IsExpanded)
                    foreach (var child in Walk(node.Children)) yield return child;
            }
        }
        return Walk(SidebarRoots);
    }

    private void MarkAllVisible()
    {
        _marked.UnionWith(VisibleSessionNodes().Select(n => n.Session!.Id));
        RefreshMarks();
    }

    private void ClearMarks()
    {
        if (_marked.Count == 0) return;
        _marked.Clear();
        RefreshMarks();
    }

    /// <summary>Applies <see cref="_marked"/> to the nodes and updates the header count.</summary>
    private void RefreshMarks()
    {
        _marked.IntersectWith(_store.Sessions.Select(s => s.Id));
        foreach (var node in AllNodes(SidebarRoots))
            node.IsMarked = node.Session is { } s && _marked.Contains(s.Id);
        UpdateSessionsHeader();
    }

    private void UpdateSessionsHeader()
    {
        var text = _store.Sessions.Count > 0 ? L.F("SESSÕES ({0})", _store.Sessions.Count) : L.T("SESSÕES");
        if (_marked.Count > 0) text += " · " + L.F("{0} SELECIONADAS", _marked.Count);
        SessionsHeader.Text = text;
    }

    /// <summary>The marked sessions in tree order (marked ones hidden by the search come last).</summary>
    private List<SessionInfo> MarkedSessions()
    {
        var shown = VisibleOrderSessions().Where(s => _marked.Contains(s.Id)).ToList();
        var ids = shown.Select(s => s.Id).ToHashSet();
        shown.AddRange(_store.Sessions.Where(s => _marked.Contains(s.Id) && !ids.Contains(s.Id)));
        return shown;
    }

    /// <summary>Opens several sessions, each in its own tab; optionally switches to MultiExec.</summary>
    private void OpenSessions(IReadOnlyList<SessionInfo> sessions, bool multiExec)
    {
        if (sessions.Count == 0) return;
        if (sessions.Count > ConfirmOpenAbove
            && !Dialogs.Confirm(this, L.T("Abrir sessões"), L.F("Abrir {0} sessões de uma vez?", sessions.Count), L.T("Abrir")))
            return;
        var first = Tabs.Count;
        foreach (var session in sessions) OpenSession(session);
        // Past 12 they spill into new panels by themselves; show where the first one landed.
        if (Tabs.Count > first && Tabs[first].Panel is { } panel)
        {
            panel.SelectedTab = Tabs[first];
            ActivatePanel(panel);
        }
        if (multiExec) SetMultiExec(true);
        ClearMarks();
    }

    private void AddMultiMenuItems(ItemsControl menu)
    {
        var sessions = MarkedSessions();
        menu.Items.Add(MenuEntry(L.F("Conectar {0} sessões", sessions.Count), () => OpenSessions(sessions, false), "", "Enter", bold: true));
        menu.Items.Add(MenuEntry(L.F("Conectar {0} em MultiExec", sessions.Count), () => OpenSessions(sessions, true), "", "Ctrl+Enter"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.F("Copiar {0} sessões", sessions.Count), () => CopySessions(null), "", "Ctrl+C"));
        menu.Items.Add(MenuEntry(L.T("Limpar seleção"), ClearMarks, "", "Esc"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.F("Excluir {0} sessões", sessions.Count), () => DeleteSessions(sessions), "", "Del"));
    }

    private void AddFolderOpenItems(ItemsControl menu, SidebarNode folder)
    {
        var sessions = SessionsUnder(folder).ToList();
        if (sessions.Count == 0) return;
        menu.Items.Add(MenuEntry(L.F("Conectar todas ({0})", sessions.Count), () => OpenSessions(sessions, false), "", bold: true));
        menu.Items.Add(MenuEntry(L.T("Conectar todas em MultiExec"), () => OpenSessions(sessions, true), ""));
        menu.Items.Add(new Separator());
    }

    // ---- Tree walking ----

    private static IEnumerable<SidebarNode> AllNodes(IEnumerable<SidebarNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in AllNodes(node.Children)) yield return child;
        }
    }

    /// <summary>Sessions in the order they appear, as if every folder were expanded.</summary>
    private IEnumerable<SessionInfo> VisibleOrderSessions() =>
        AllNodes(SidebarRoots).Where(n => n.Session is not null).Select(n => n.Session!);

    /// <summary>Session rows the user can actually see (inside expanded folders), top to bottom.</summary>
    private IEnumerable<SidebarNode> VisibleSessionNodes()
    {
        IEnumerable<SidebarNode> Walk(IEnumerable<SidebarNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Session is not null) yield return node;
                else if (node.IsExpanded)
                    foreach (var child in Walk(node.Children)) yield return child;
            }
        }
        return Walk(SidebarRoots);
    }

    private static IEnumerable<SessionInfo> SessionsUnder(SidebarNode folder) =>
        AllNodes(folder.Children).Where(n => n.Session is not null).Select(n => n.Session!);
}
