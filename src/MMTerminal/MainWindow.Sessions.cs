using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MMTerminal.Core;
using MMTerminal.Models;
using MMTerminal.Sessions;
using MMTerminal.Ui;

namespace MMTerminal;

/// <summary>The saved-sessions panel: tree, search, context menus, drag and drop, import/export.</summary>
public partial class MainWindow
{
    private readonly SessionStore _store = SessionStore.Load(Path.Combine(AppPaths.DataDir, "sessions.json"));
    private HashSet<string> _expandedFolders = new(SessionStore.FolderComparer);
    private bool _filtering;
    private SidebarNode? _contextNode;
    private SidebarNode? _dragNode;
    private Point _dragStart;
    private InsertionAdorner? _dropAdorner;

    /// <summary>Node to keep selected across the next rebuild (after moving it).</summary>
    private string? _reselectKey;

    private static string NodeKey(SidebarNode node) => node.Session is { } s ? "s:" + s.Id : "f:" + node.FolderPath.ToLowerInvariant();

    private void InitSessions()
    {
        _expandedFolders = new HashSet<string>(_settings.ExpandedFolders, SessionStore.FolderComparer);
        _store.Changed += RebuildSessionTree;
        RebuildSessionTree();
    }

    // ---- Tree ----

    private void RebuildSessionTree()
    {
        var filter = SearchBox.Text.Trim();
        _filtering = filter.Length > 0;

        var folders = new Dictionary<string, SidebarNode>(SessionStore.FolderComparer);
        var roots = new List<SidebarNode>();

        SidebarNode FolderNode(string path)
        {
            if (folders.TryGetValue(path, out var node)) return node;
            node = SidebarNode.ForFolder(path);
            node.IsExpanded = _filtering || _expandedFolders.Contains(path);
            node.IsSelected = _reselectKey == NodeKey(node);
            node.ExpandedChanged = OnFolderExpandedChanged;
            folders[path] = node;
            var parent = SessionStore.ParentOf(path);
            if (parent.Length == 0) roots.Add(node);
            else FolderNode(parent).Children.Add(node);
            return node;
        }

        // While searching only folders holding matches are shown, all expanded.
        if (!_filtering)
            foreach (var f in _store.AllFolders()) FolderNode(f);

        var shown = 0;
        foreach (var s in _store.Sessions)
        {
            if (_filtering && !Matches(s, filter)) continue;
            shown++;
            var node = SidebarNode.ForSession(s);
            node.Detail = s.Target;
            node.IsSelected = _reselectKey == NodeKey(node);
            node.IsMarked = _marked.Contains(s.Id);
            if (s.Folder.Length == 0) roots.Add(node);
            else FolderNode(s.Folder).Children.Add(node);
        }

        foreach (var (path, node) in folders)
        {
            var count = _store.CountInside(path);
            node.Detail = count > 0 ? count.ToString() : "";
        }

        SidebarRoots.Clear();
        foreach (var node in Sorted(roots))
        {
            SortChildren(node);
            SidebarRoots.Add(node);
        }

        _marked.IntersectWith(_store.Sessions.Select(s => s.Id));
        UpdateSessionsHeader();
        if (_filtering && shown == 0)
            ShowSessionsHint(L.T("Nada encontrado."));
        else if (!_filtering && SidebarRoots.Count == 0)
            ShowSessionsHint(L.T("Nenhuma sessão salva ainda.\n\n+ cria uma sessão, ⋯ importa do MobaXterm, ou use a conexão rápida no topo (usuário@host)."));
        else
            SessionsEmptyHint.Visibility = Visibility.Collapsed;
    }

    private void ShowSessionsHint(string text)
    {
        SessionsEmptyHint.Text = text;
        SessionsEmptyHint.Visibility = Visibility.Visible;
    }

    /// <summary>Folders first, then sessions; each group in the user's arranged order (name breaks ties).</summary>
    private IEnumerable<SidebarNode> Sorted(IEnumerable<SidebarNode> nodes) =>
        nodes.OrderBy(n => n.IsFolder ? 0 : 1)
            .ThenBy(n => n.IsFolder ? _store.FolderOrder(n.FolderPath) : n.Session!.Order)
            .ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase);

    private void SortChildren(SidebarNode node)
    {
        if (node.Children.Count == 0) return;
        var ordered = Sorted(node.Children).ToList();
        node.Children.Clear();
        foreach (var child in ordered)
        {
            SortChildren(child);
            node.Children.Add(child);
        }
    }

    private static bool Matches(SessionInfo s, string text) =>
        s.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
        || s.Host.Contains(text, StringComparison.OrdinalIgnoreCase)
        || (s.Username?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
        || s.Folder.Contains(text, StringComparison.OrdinalIgnoreCase);

    private void OnFolderExpandedChanged(SidebarNode node, bool expanded)
    {
        if (_filtering) return;
        if (expanded) _expandedFolders.Add(node.FolderPath);
        else _expandedFolders.Remove(node.FolderPath);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RebuildSessionTree();

    private SidebarNode? SelectedNode => SessionTree.SelectedItem as SidebarNode;

    /// <summary>Folder that "new session/folder" should go into, given the node the user acted on.</summary>
    private static string TargetFolder(SidebarNode? node) => node?.FolderPath ?? "";

    // ---- Mouse / keyboard ----

    private void TreeItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // The event bubbles through every ancestor item; only the clicked leaf reacts.
        if (sender is TreeViewItem { IsSelected: true, DataContext: SidebarNode { Session: { } session } })
        {
            OpenSession(session);
            e.Handled = true;
        }
    }

    private void SessionTree_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.C when Keyboard.Modifiers == ModifierKeys.Control:
                CopySessions(SelectedNode);
                e.Handled = true;
                return;
            case Key.V when Keyboard.Modifiers == ModifierKeys.Control:
                PasteSessions(SelectedNode);
                e.Handled = true;
                return;
            case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                MarkAllVisible();
                e.Handled = true;
                return;
            case Key.Escape when MarkedCount > 0:
                ClearMarks();
                e.Handled = true;
                return;
            case Key.Delete when MarkedCount > 0:
                DeleteSessions(MarkedSessions());
                e.Handled = true;
                return;
            case Key.Enter when MarkedCount > 0:
                OpenSessions(MarkedSessions(), multiExec: Keyboard.Modifiers == ModifierKeys.Control);
                e.Handled = true;
                return;
        }
        var node = SelectedNode;
        if (node is null) return;
        // Alt+Up / Alt+Down arrive as system keys.
        if (e.Key == Key.System && e.SystemKey is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            MoveNode(node, e.SystemKey == Key.Up ? -1 : +1);
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Enter when node.Session is not null:
                OpenSession(node.Session);
                break;
            case Key.F2:
                if (node.Session is not null) EditSession(node.Session);
                else RenameFolder(node.FolderPath);
                break;
            case Key.Delete:
                if (node.Session is not null) DeleteSession(node.Session);
                else DeleteFolder(node.FolderPath);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void SessionTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var item = ItemFromElement(e.OriginalSource as DependencyObject);
        _contextNode = item?.DataContext as SidebarNode;
        // Right-click outside the multi-selection starts over with just that item.
        if (_contextNode is not { IsMarked: true }) ClearMarks();
        if (item is not null)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private void SessionTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = SessionTree.ContextMenu!;
        menu.Items.Clear();
        var node = _contextNode;

        if (node is { IsMarked: true } && MarkedCount > 1)
        {
            AddMultiMenuItems(menu);
        }
        else if (node?.Session is { } session)
        {
            menu.Items.Add(MenuEntry(L.T("Conectar"), () => OpenSession(session), "", "Enter", bold: true));
            menu.Items.Add(MenuEntry(L.T("Editar…"), () => EditSession(session), "", "F2"));
            menu.Items.Add(MenuEntry(L.T("Duplicar"), () => DuplicateSession(session), ""));
            menu.Items.Add(MenuEntry(L.T("Copiar"), () => CopySessions(node), "", "Ctrl+C"));
            AddPasteItem(menu, node);
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(L.T("Mover para cima"), () => MoveNode(node, -1), "", "Alt+↑"));
            menu.Items.Add(MenuEntry(L.T("Mover para baixo"), () => MoveNode(node, +1), "", "Alt+↓"));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(L.T("Excluir"), () => DeleteSession(session), "", "Del"));
        }
        else if (node is not null)
        {
            var path = node.FolderPath;
            AddFolderOpenItems(menu, node);
            menu.Items.Add(MenuEntry(L.T("Nova sessão aqui…"), () => NewSession(path), ""));
            menu.Items.Add(MenuEntry(L.T("Nova subpasta…"), () => NewFolder(path), ""));
            menu.Items.Add(MenuEntry(L.T("Renomear…"), () => RenameFolder(path), "", "F2"));
            menu.Items.Add(MenuEntry(L.T("Copiar pasta"), () => CopySessions(node), "", "Ctrl+C"));
            menu.Items.Add(MenuEntry(L.T("Exportar pasta…"), () => ExportFolder(path), ""));
            AddPasteItem(menu, node);
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(L.T("Mover para cima"), () => MoveNode(node, -1), "", "Alt+↑"));
            menu.Items.Add(MenuEntry(L.T("Mover para baixo"), () => MoveNode(node, +1), "", "Alt+↓"));
            menu.Items.Add(MenuEntry(L.T("Ordenar esta pasta A→Z"), () => SortAlphabetically(path), ""));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(L.T("Excluir pasta…"), () => DeleteFolder(path), "", "Del"));
        }
        else
        {
            AddRootMenuItems(menu);
        }
        _contextNode = null;
    }

    private void AddPasteItem(ItemsControl menu, SidebarNode? node)
    {
        if (CanPasteSessions) menu.Items.Add(MenuEntry(L.T("Colar"), () => PasteSessions(node), "", "Ctrl+V"));
    }

    private void AddRootMenuItems(ItemsControl menu)
    {
        if (CanPasteSessions)
        {
            AddPasteItem(menu, null);
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(MenuEntry(L.T("Nova sessão…"), () => NewSession(""), ""));
        menu.Items.Add(MenuEntry(L.T("Nova pasta…"), () => NewFolder(""), ""));
        menu.Items.Add(MenuEntry(L.T("Ordenar tudo A→Z"), () => SortAlphabetically(null), ""));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.T("Importar do MobaXterm (.mxtsessions)…"), ImportMoba, ""));
        menu.Items.Add(MenuEntry(L.T("Importar arquivo do Mᴹ Terminal (.json)…"), ImportJson, ""));
        menu.Items.Add(MenuEntry(L.T("Exportar sessões (.json)…"), ExportJson, ""));
    }

    private static MenuItem MenuEntry(string header, Action action, string? glyph = null, string? gesture = null, bool bold = false)
    {
        var item = new MenuItem
        {
            Header = header,
            InputGestureText = gesture ?? "",
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        };
        if (glyph is not null)
        {
            var icon = new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)Application.Current.FindResource("IconFont"),
                FontSize = 13,
            };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            item.Icon = icon;
        }
        item.Click += (_, _) => action();
        return item;
    }

    private void SessionsMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SessionsMenuButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddRootMenuItems(menu);
        menu.IsOpen = true;
    }

    private void NewSession_Click(object sender, RoutedEventArgs e) => NewSession(TargetFolder(SelectedNode));
    private void NewFolder_Click(object sender, RoutedEventArgs e) => NewFolder(TargetFolder(SelectedNode));

    // ---- Drag and drop: move sessions and folders between folders ----

    private void SessionTree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(SessionTree);
        var item = ItemFromElement(e.OriginalSource as DependencyObject);
        _dragNode = item?.DataContext as SidebarNode;
        if (HandleMarkClick(_dragNode))
        {
            // Ctrl/Shift+click only changes the multi-selection; no drag, no single selection change.
            _dragNode = null;
            item?.Focus();
            e.Handled = true;
        }
    }

    private void SessionTree_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragNode is null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(SessionTree) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var node = _dragNode;
        _dragNode = null;
        DragDrop.DoDragDrop(SessionTree, new DataObject(typeof(SidebarNode), node), DragDropEffects.Move);
    }

    private enum DropKind { Before, After, Inside, RootEnd }

    private sealed record DropTarget(DropKind Kind, SidebarNode? Node, FrameworkElement? Header);

    /// <summary>
    /// Where a drop lands. Over a session: upper half = before it, lower half = after it.
    /// Over a folder: top quarter = before, bottom quarter = after (when collapsed), middle = inside.
    /// Empty space = end of the root.
    /// </summary>
    private static DropTarget ResolveDrop(DragEventArgs e)
    {
        var item = ItemFromElement(e.OriginalSource as DependencyObject);
        if (item?.DataContext is not SidebarNode node) return new DropTarget(DropKind.RootEnd, null, null);

        var header = item.Template.FindName("PART_Header", item) as FrameworkElement ?? item;
        var y = e.GetPosition(header).Y;
        var h = Math.Max(1, header.ActualHeight);
        if (node.Session is not null)
            return new DropTarget(y < h / 2 ? DropKind.Before : DropKind.After, node, header);
        if (y < h * 0.25) return new DropTarget(DropKind.Before, node, header);
        if (y > h * 0.75 && !node.IsExpanded) return new DropTarget(DropKind.After, node, header);
        return new DropTarget(DropKind.Inside, node, header);
    }

    private void SessionTree_DragOver(object sender, DragEventArgs e)
    {
        var source = e.Data.GetData(typeof(SidebarNode)) as SidebarNode;
        var target = ResolveDrop(e);
        var ok = source is not null && CanDrop(source, target);
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        ShowDropAdorner(ok ? target : null);
        e.Handled = true;
    }

    private void SessionTree_DragLeave(object sender, DragEventArgs e) => ShowDropAdorner(null);

    private void SessionTree_Drop(object sender, DragEventArgs e)
    {
        ShowDropAdorner(null);
        if (e.Data.GetData(typeof(SidebarNode)) is not SidebarNode source) return;
        var target = ResolveDrop(e);
        if (!CanDrop(source, target)) return;
        e.Handled = true;
        _reselectKey = source.Session is not null ? NodeKey(source) : null;

        if (source.Session is { } session)
        {
            switch (target.Kind)
            {
                case DropKind.Inside:
                    _expandedFolders.Add(target.Node!.FolderPath);
                    _store.Move(session, target.Node.FolderPath);
                    break;
                case DropKind.Before or DropKind.After when target.Node!.Session is { } other:
                    _store.PlaceSessionNear(session, other, target.Kind == DropKind.After);
                    break;
                case DropKind.Before or DropKind.After:
                    // Next to a folder: sessions always come after folders, so it goes to the top of that level.
                    _store.PlaceSession(session, SessionStore.ParentOf(target.Node!.FolderPath), 0);
                    break;
                default:
                    _store.Move(session, "");
                    break;
            }
            return;
        }

        var path = source.FolderPath;
        string parent;
        switch (target.Kind)
        {
            case DropKind.Inside:
                parent = target.Node!.FolderPath;
                _expandedFolders.Add(parent);
                MoveFolderTo(path, parent, () => _store.PlaceFolder(path, parent, int.MaxValue));
                break;
            case DropKind.Before or DropKind.After when target.Node!.IsFolder:
                parent = SessionStore.ParentOf(target.Node.FolderPath);
                var near = target.Node.FolderPath;
                MoveFolderTo(path, parent, () => _store.PlaceFolderNear(path, near, target.Kind == DropKind.After));
                break;
            case DropKind.Before or DropKind.After:
                // Next to a session: folders come first, so it goes to the end of that level's folders.
                parent = target.Node!.FolderPath;
                MoveFolderTo(path, parent, () => _store.PlaceFolder(path, parent, int.MaxValue));
                break;
            default:
                MoveFolderTo(path, "", () => _store.PlaceFolder(path, "", int.MaxValue));
                break;
        }
    }

    /// <summary>Keeps the folder's expanded state (and selection) when its path changes with the move.</summary>
    private void MoveFolderTo(string path, string parent, Action move)
    {
        var newPath = parent.Length == 0 ? SessionStore.LeafOf(path) : parent + "/" + SessionStore.LeafOf(path);
        RememberRenamedExpansion(path, newPath);
        _reselectKey = "f:" + newPath.ToLowerInvariant();
        move();
    }

    private static bool CanDrop(SidebarNode source, DropTarget target)
    {
        if (target.Node is { } node && ReferenceEquals(node, source)) return false;
        if (source.Session is not null) return true;
        // A folder cannot go into itself or anywhere below it.
        var destination = target.Kind switch
        {
            DropKind.Inside => target.Node!.FolderPath,
            DropKind.Before or DropKind.After when target.Node!.IsFolder => SessionStore.ParentOf(target.Node.FolderPath),
            DropKind.Before or DropKind.After => target.Node!.FolderPath,
            _ => "",
        };
        return !SessionStore.IsSameOrInside(destination, source.FolderPath);
    }

    private void ShowDropAdorner(DropTarget? target)
    {
        if (_dropAdorner is not null && (target?.Header is null || !ReferenceEquals(_dropAdorner.AdornedElement, target.Header)))
        {
            AdornerLayer.GetAdornerLayer(_dropAdorner.AdornedElement)?.Remove(_dropAdorner);
            _dropAdorner = null;
        }
        if (target?.Header is null) return;
        if (_dropAdorner is null && AdornerLayer.GetAdornerLayer(target.Header) is { } layer)
        {
            _dropAdorner = new InsertionAdorner(target.Header, (Brush)FindResource("Accent"));
            layer.Add(_dropAdorner);
        }
        _dropAdorner?.SetMode(target.Kind switch
        {
            DropKind.Before => InsertionAdorner.Mode.Before,
            DropKind.After => InsertionAdorner.Mode.After,
            _ => InsertionAdorner.Mode.Inside,
        });
    }

    /// <summary>Alt+Up / Alt+Down: one step among the node's siblings (folders among folders, sessions among sessions).</summary>
    private void MoveNode(SidebarNode node, int step)
    {
        if (_filtering) return; // positions are hidden while searching
        _reselectKey = NodeKey(node);
        if (node.Session is { } session)
        {
            var siblings = _store.OrderedSessions(session.Folder);
            var index = siblings.FindIndex(s => s.Id == session.Id);
            var target = index + step;
            if (index < 0 || target < 0 || target >= siblings.Count) return;
            _store.PlaceSession(session, session.Folder, target);
        }
        else
        {
            var parent = SessionStore.ParentOf(node.FolderPath);
            var siblings = _store.OrderedChildFolders(parent);
            var index = siblings.FindIndex(f => SessionStore.FolderComparer.Equals(f, node.FolderPath));
            var target = index + step;
            if (index < 0 || target < 0 || target >= siblings.Count) return;
            _store.PlaceFolder(node.FolderPath, parent, target);
        }
    }

    private void SortAll_Click(object sender, RoutedEventArgs e) => SortAlphabetically(null);

    private void SortAlphabetically(string? folder)
    {
        var message = folder is null
            ? L.T("Colocar todas as sessões e pastas em ordem alfabética?\nA ordem que você arrumou manualmente será substituída.")
            : L.F("Colocar a pasta \"{0}\" e o que há dentro dela em ordem alfabética?\nA ordem que você arrumou manualmente será substituída.", folder);
        if (!Dialogs.Confirm(this, L.T("Ordenar A→Z"), message, L.T("Ordenar")))
            return;
        _store.SortAlphabetically(folder);
    }

    private static TreeViewItem? ItemFromElement(DependencyObject? element)
    {
        while (element is not null and not TreeViewItem)
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        return element as TreeViewItem;
    }

    // ---- Commands ----

    private void NewSession(string folder)
    {
        var editor = CreateSessionEditor(new SessionInfo { Folder = folder }, isNew: true);
        if (editor.ShowDialog() == true && editor.Result is { } result)
        {
            if (result.Folder.Length > 0) ExpandPath(result.Folder);
            _store.Upsert(result);
        }
    }

    private void EditSession(SessionInfo session)
    {
        var editor = CreateSessionEditor(session, isNew: false);
        if (editor.ShowDialog() == true && editor.Result is { } result) _store.Upsert(result);
    }

    private SessionEditorWindow CreateSessionEditor(SessionInfo session, bool isNew)
    {
        SessionEditorWindow? editor = null;
        editor = new SessionEditorWindow(session, isNew, _vault, () => CreateCredentialInteractive(editor!)) { Owner = this };
        return editor;
    }

    private void DuplicateSession(SessionInfo session)
    {
        var copy = session.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = L.F("{0} (cópia)", session.Name);
        _store.Upsert(copy);
    }

    private void DeleteSession(SessionInfo session)
    {
        if (Dialogs.Confirm(this, L.T("Excluir sessão"), L.F("Excluir a sessão \"{0}\"?", session.Name), L.T("Excluir"), danger: true))
            _store.Remove(session);
    }

    /// <summary>Deletes the multi-selection, after one confirmation for all of them.</summary>
    private void DeleteSessions(IReadOnlyList<SessionInfo> sessions)
    {
        if (sessions.Count == 0) return;
        if (sessions.Count == 1)
        {
            DeleteSession(sessions[0]);
            ClearMarks();
            return;
        }
        var names = string.Join("\n", sessions.Take(8).Select(s => "• " + s.Name))
                    + (sessions.Count > 8 ? "\n" + L.F("… e mais {0}", sessions.Count - 8) : "");
        if (!Dialogs.Confirm(this, L.T("Excluir sessões"),
                L.F("Excluir as {0} sessões selecionadas?", sessions.Count) + "\n\n" + names + "\n\n" + L.T("Esta ação não pode ser desfeita."),
                L.T("Excluir"), danger: true))
            return;
        ClearMarks();
        _store.RemoveMany(sessions);
    }

    private void NewFolder(string parent)
    {
        var name = Dialogs.Prompt(this, L.T("Nova pasta"), parent.Length == 0 ? L.T("Nome da pasta:") : L.F("Nova pasta dentro de \"{0}\":", parent));
        if (string.IsNullOrWhiteSpace(name)) return;
        var path = parent.Length == 0 ? name : parent + "/" + name;
        if (parent.Length > 0) ExpandPath(parent);
        _store.AddFolder(path);
    }

    private void RenameFolder(string path)
    {
        var name = Dialogs.Prompt(this, L.T("Renomear pasta"), L.T("Novo nome:"), SessionStore.LeafOf(path));
        if (string.IsNullOrWhiteSpace(name)) return;
        var parent = SessionStore.ParentOf(path);
        var newPath = parent.Length == 0 ? name : parent + "/" + name;
        RememberRenamedExpansion(path, newPath);
        _store.RenameFolder(path, newPath);
    }

    private void DeleteFolder(string path)
    {
        var count = _store.CountInside(path);
        var message = count == 0
            ? L.F("Excluir a pasta \"{0}\"?", path)
            : L.F("Excluir a pasta \"{0}\" e as {1} sessões dentro dela?\nEsta ação não pode ser desfeita.", path, count);
        if (Dialogs.Confirm(this, L.T("Excluir pasta"), message, L.T("Excluir"), danger: true))
            _store.DeleteFolder(path);
    }

    private void ExpandPath(string folder)
    {
        for (var p = SessionStore.NormalizeFolder(folder); p.Length > 0; p = SessionStore.ParentOf(p))
            _expandedFolders.Add(p);
    }

    private void RememberRenamedExpansion(string oldPath, string newPath)
    {
        foreach (var f in _expandedFolders.Where(f => SessionStore.IsSameOrInside(f, oldPath)).ToList())
        {
            _expandedFolders.Remove(f);
            _expandedFolders.Add(newPath + f[oldPath.Length..]);
        }
    }

    // ---- Import / export ----

    private void ImportMoba()
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("Importar sessões do MobaXterm"),
            Filter = L.T("Sessões do MobaXterm (*.mxtsessions)|*.mxtsessions|Todos os arquivos|*.*"),
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var result = MobaXtermImporter.Import(dialog.FileName);
            var (added, duplicates) = _store.Merge(result.Sessions, result.Folders);
            var ssh = result.Sessions.Count(s => s.Kind == SessionKind.Ssh);
            var rdp = result.Sessions.Count(s => s.Kind == SessionKind.Rdp);

            var lines = new List<string> { L.F("{0} sessões importadas.", added) };
            if (ssh + rdp > 0) lines.Add(L.F("No arquivo: {0} SSH e {1} RDP.", ssh, rdp));
            if (duplicates > 0) lines.Add(L.F("{0} já existiam e foram ignoradas.", duplicates));
            if (result.Unsupported > 0) lines.Add(L.F("{0} de outros tipos (VNC, FTP, serial…) não foram importadas.", result.Unsupported));
            lines.Add("\n" + L.T("Senhas não vêm na exportação do MobaXterm; elas serão pedidas ao conectar."));
            foreach (var f in result.Folders) ExpandPath(SessionStore.ParentOf(SessionStore.NormalizeFolder(f)));
            ShowSessionsPanel();
            Dialogs.Info(this, L.T("Importação concluída"), string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao importar do MobaXterm", ex);
            Dialogs.Info(this, L.T("Falha na importação"), ex.Message);
        }
    }

    private void ImportJson()
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("Importar sessões do Mᴹ Terminal"),
            Filter = L.T("Sessões do Mᴹ Terminal (*.json)|*.json|Todos os arquivos|*.*"),
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var file = SessionStore.ReadFile(dialog.FileName);
            var (added, duplicates) = _store.Merge(file.Sessions, file.Folders);
            ShowSessionsPanel();
            Dialogs.Info(this, L.T("Importação concluída"),
                L.F("{0} sessões importadas.", added) + (duplicates > 0 ? "\n" + L.F("{0} já existiam e foram ignoradas.", duplicates) : ""));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao importar JSON", ex);
            Dialogs.Info(this, L.T("Falha na importação"), ex.Message);
        }
    }

    /// <summary>Right-click on a folder: export just that folder (with subfolders) to a file.</summary>
    private void ExportFolder(string folder)
    {
        var leaf = SessionStore.LeafOf(folder);
        var safe = string.Concat(leaf.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog
        {
            Title = L.F("Exportar a pasta \"{0}\"", folder),
            FileName = $"sessoes-{safe}-{DateTime.Now:yyyyMMdd}.json",
            Filter = L.T("Sessões do Mᴹ Terminal (*.json)|*.json"),
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var count = _store.ExportFolderTo(dialog.FileName, folder);
            Dialogs.Info(this, L.T("Exportação concluída"),
                L.F("{0} sessões exportadas para:\n{1}\n\nO arquivo não contém senhas.", count, dialog.FileName));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao exportar pasta", ex);
            Dialogs.Info(this, L.T("Falha na exportação"), ex.Message);
        }
    }

    private void ExportJson()
    {
        var dialog = new SaveFileDialog
        {
            Title = L.T("Exportar sessões"),
            FileName = $"sessoes-mmterminal-{DateTime.Now:yyyyMMdd}.json",
            Filter = L.T("Sessões do Mᴹ Terminal (*.json)|*.json"),
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            _store.ExportTo(dialog.FileName);
            Dialogs.Info(this, L.T("Exportação concluída"),
                L.F("{0} sessões exportadas para:\n{1}\n\nO arquivo não contém senhas.", _store.Sessions.Count, dialog.FileName));
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao exportar", ex);
            Dialogs.Info(this, L.T("Falha na exportação"), ex.Message);
        }
    }

    private void ShowSessionsPanel()
    {
        _settings.SidebarPanel = "sessions";
        _settings.SidebarVisible = true;
        ApplySidebarVisibility();
    }
}
