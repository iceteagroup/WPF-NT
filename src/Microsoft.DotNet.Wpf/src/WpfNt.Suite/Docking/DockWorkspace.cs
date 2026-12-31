// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Modern;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A workspace of panes that the user arranges: tool panes at the edges, tabbed documents in the middle, panes behind
///  buttons at the edges and in windows of their own. The arrangement is saved and loaded as a text.
/// </summary>
/// <remarks>
///  <para>
///   Panes are moved with the mouse (the layout changes only when they are dropped; Escape leaves it as it was), from
///   their menu (right-click, or Alt+Minus), and from code. Keys: Ctrl+Tab goes through the panes in the order of their last
///   use, Ctrl+F4 closes a document, Shift+Escape hides a tool pane, Alt+Shift+arrow moves the splitter beside the
///   active pane.
///  </para>
///  <para>
///   The documents can come from a collection of the application: see <see cref="DocumentsSource"/>.
///  </para>
/// </remarks>
/// <example>
/// <code>
/// &lt;suite:DockWorkspace xmlns:suite="urn:wpf-nt:suite"&gt;
///   &lt;suite:DockPane LayoutName="files" Text="Files"&gt;&lt;TreeView/&gt;&lt;/suite:DockPane&gt;
///   &lt;suite:DockPane LayoutName="log" Text="Log" Edge="Bottom"&gt;&lt;ListBox/&gt;&lt;/suite:DockPane&gt;
///   &lt;suite:DockPane LayoutName="readme" Text="Readme" Kind="Document"&gt;&lt;TextBox/&gt;&lt;/suite:DockPane&gt;
/// &lt;/suite:DockWorkspace&gt;
/// </code>
/// </example>
[ToolboxItem(true)]
[DefaultProperty(nameof(Panes))]
[DefaultEvent(nameof(ActivePaneChanged))]
[ContentProperty(nameof(Panes))]
[Description("A workspace with dockable, floating and auto-hiding panes and tabbed documents.")]
public partial class DockWorkspace : Control
{
    /// <summary>Identifies the <see cref="ActivePane"/> property.</summary>
    public static readonly DependencyProperty ActivePaneProperty = DependencyProperty.Register(nameof(ActivePane), typeof(DockPane), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((DockWorkspace)d).OnActivePaneSet((DockPane?)e.NewValue)));

    /// <summary>Identifies the <see cref="EmptyText"/> property.</summary>
    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(nameof(EmptyText), typeof(string), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, _) => ((DockWorkspace)d).SyncEmptyText()));

    /// <summary>Identifies the <see cref="AllowDragging"/> property.</summary>
    public static readonly DependencyProperty AllowDraggingProperty = DependencyProperty.Register(nameof(AllowDragging), typeof(bool), typeof(DockWorkspace), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="ShortcutsEnabled"/> property.</summary>
    public static readonly DependencyProperty ShortcutsEnabledProperty = DependencyProperty.Register(nameof(ShortcutsEnabled), typeof(bool), typeof(DockWorkspace), new FrameworkPropertyMetadata(true));

    /// <summary>Identifies the <see cref="OpenOnHover"/> property.</summary>
    public static readonly DependencyProperty OpenOnHoverProperty = DependencyProperty.Register(nameof(OpenOnHover), typeof(bool), typeof(DockWorkspace), new FrameworkPropertyMetadata(true));

    private readonly DockFrame _frame;
    private readonly DockSurface _surface;
    private readonly DockEdgeStrip[] _strips;
    private readonly DockFlyout _flyout;
    private readonly List<DockFloatingWindow> _windows = [];
    private readonly List<DockPane> _autoHidden = [];
    private readonly List<DockPane> _recent = [];
    private readonly List<(DockPane Pane, DockPaneState Old)> _stateChanges = [];
    private DockGroupNode _documents;
    private DockPane? _activePane;
    private DockPane? _focusedBefore;
    private bool _commitAgain;
    private ContextMenu? _menu;
    private DockNavigator? _navigator;
    private int _updating;
    private bool _committing;
    private bool _layoutNoted;

    static DockWorkspace()
    {
        FocusableProperty.OverrideMetadata(typeof(DockWorkspace), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(DockWorkspace), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Creates an empty workspace.</summary>
    public DockWorkspace()
    {
        Panes = new DockPaneCollection(this);
        _documents = new DockGroupNode { IsDocuments = true, IsPermanent = true };
        _surface = new DockSurface(this, null) { Root = _documents };
        _strips = [new DockEdgeStrip(this, DockEdge.Left), new DockEdgeStrip(this, DockEdge.Top), new DockEdgeStrip(this, DockEdge.Right), new DockEdgeStrip(this, DockEdge.Bottom)];
        _flyout = new DockFlyout(this);
        _frame = new DockFrame(this);
        AddVisualChild(_frame);
        AddLogicalChild(_frame);
        FollowTheme();
        IsVisibleChanged += (_, _) => OnShownChanged();
        Loaded += (_, _) => OnShownChanged();
        Unloaded += (_, _) => OnShownChanged();
        Commit();
    }

    /// <summary>All panes, wherever they are.</summary>
    [Category("Docking")]
    [Description("The panes of the workspace, wherever they are.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [MergableProperty(false)]
    public DockPaneCollection Panes { get; }

    /// <summary>The pane the user works in, or worked in last. Setting it shows the pane and gives it the focus.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DockPane? ActivePane
    {
        get => _activePane;
        set => SetValue(ActivePaneProperty, value);
    }

    /// <summary>The document the user works in, or worked in last.</summary>
    [Browsable(false)]
    public DockPane? ActiveDocument => _recent.Find(p => p.Group is { IsDocuments: true }) ?? _documents.Selected;

    /// <summary>The panes that are shown or behind a tab or button, the one used last first.</summary>
    [Browsable(false)]
    public IReadOnlyList<DockPane> RecentPanes
    {
        get
        {
            HashSet<DockPane> used = [.. _recent];
            return [.. _recent.Where(p => p.State != DockPaneState.Hidden), .. Panes.Where(p => p.State != DockPaneState.Hidden && !used.Contains(p))];
        }
    }

    /// <summary>The text in the middle while no document is open. Null: the built-in text, in the language of the user.</summary>
    [Category("Appearance")]
    [Description("The text in the middle of the workspace while no document is open.")]
    [Localizable(true)]
    public string? EmptyText
    {
        get => (string?)GetValue(EmptyTextProperty) ?? SuiteText.Get("Dock_Empty");
        set => SetValue(EmptyTextProperty, value);
    }

    /// <summary>Whether the user can move panes with the mouse.</summary>
    [Category("Behavior")]
    [Description("Whether the user can move panes with the mouse.")]
    public bool AllowDragging
    {
        get => (bool)GetValue(AllowDraggingProperty);
        set => SetValue(AllowDraggingProperty, value);
    }

    /// <summary>Whether the workspace takes its keys: Ctrl+Tab, Ctrl+F4, Shift+Escape, Alt+Minus, Alt+Shift+arrows.</summary>
    [Category("Behavior")]
    [Description("Whether the workspace takes its keys: Ctrl+Tab, Ctrl+F4, Shift+Escape, Alt+Minus, Alt+Shift+arrows.")]
    public bool ShortcutsEnabled
    {
        get => (bool)GetValue(ShortcutsEnabledProperty);
        set => SetValue(ShortcutsEnabledProperty, value);
    }

    /// <summary>Whether a pane slides out when the mouse rests on its button at the edge (else on a click).</summary>
    [Category("Behavior")]
    [Description("Whether a pane slides out when the mouse rests on its button at the edge.")]
    public bool OpenOnHover
    {
        get => (bool)GetValue(OpenOnHoverProperty);
        set => SetValue(OpenOnHoverProperty, value);
    }

    /// <summary>Occurs when <see cref="ActivePane"/> has changed.</summary>
    [Category("Docking")]
    [Description("Occurs when another pane has become the active one.")]
    public event EventHandler? ActivePaneChanged;

    /// <summary>Occurs before a pane is closed; it can be cancelled.</summary>
    [Category("Docking")]
    [Description("Occurs before a pane is closed.")]
    public event EventHandler<DockPaneClosingEventArgs>? PaneClosing;

    /// <summary>Occurs when a pane was closed.</summary>
    [Category("Docking")]
    [Description("Occurs when a pane was closed.")]
    public event EventHandler<DockPaneEventArgs>? PaneClosed;

    /// <summary>Occurs when a pane was docked, auto-hidden, floated or hidden.</summary>
    [Category("Docking")]
    [Description("Occurs when a pane was docked, auto-hidden, floated or hidden.")]
    public event EventHandler<DockPaneStateChangedEventArgs>? PaneStateChanged;

    /// <summary>Occurs when a layout that is being loaded names a pane that does not exist: create it here.</summary>
    [Category("Docking")]
    [Description("Occurs when a layout that is being loaded names a pane that does not exist.")]
    public event EventHandler<DockPaneRequestedEventArgs>? PaneRequested;

    /// <summary>Occurs before the menu of a pane opens.</summary>
    [Category("Docking")]
    [Description("Occurs before the menu of a pane opens: change its items here.")]
    public event EventHandler<DockPaneMenuEventArgs>? PaneMenuOpening;

    /// <summary>Occurs after the arrangement has changed: a pane moved, a splitter, a tab. Several changes at once raise it once.</summary>
    [Category("Docking")]
    [Description("Occurs after the arrangement of the panes has changed.")]
    public event EventHandler? LayoutChanged;

    /// <summary>Raises the <see cref="ActivePaneChanged"/> event.</summary>
    protected virtual void OnActivePaneChanged(EventArgs e) => ActivePaneChanged?.Invoke(this, e);

    /// <summary>Raises the <see cref="PaneClosing"/> event.</summary>
    protected virtual void OnPaneClosing(DockPaneClosingEventArgs e) => PaneClosing?.Invoke(this, e);

    /// <summary>Raises the <see cref="PaneClosed"/> event.</summary>
    protected virtual void OnPaneClosed(DockPaneEventArgs e) => PaneClosed?.Invoke(this, e);

    /// <summary>Raises the <see cref="PaneStateChanged"/> event.</summary>
    protected virtual void OnPaneStateChanged(DockPaneStateChangedEventArgs e) => PaneStateChanged?.Invoke(this, e);

    /// <summary>Raises the <see cref="PaneRequested"/> event.</summary>
    protected virtual void OnPaneRequested(DockPaneRequestedEventArgs e) => PaneRequested?.Invoke(this, e);

    /// <summary>Raises the <see cref="PaneMenuOpening"/> event.</summary>
    protected virtual void OnPaneMenuOpening(DockPaneMenuEventArgs e) => PaneMenuOpening?.Invoke(this, e);

    /// <summary>Raises the <see cref="LayoutChanged"/> event.</summary>
    protected virtual void OnLayoutChanged(EventArgs e) => LayoutChanged?.Invoke(this, e);

    // For the tests and the other parts of the control.
    internal DockSurface Surface => _surface;

    internal IReadOnlyList<DockFloatingWindow> FloatingWindows => _windows;

    internal DockFlyout Flyout => _flyout;

    internal IReadOnlyList<DockPane> AutoHiddenPanes => _autoHidden;

    internal DockEdgeStrip Strip(DockEdge edge) => _strips[(int)edge];

    internal DockEdgeStrip[] Strips => _strips;

    internal ContextMenu? PaneMenu => _menu;

    internal DockNavigator? Navigator => _navigator;

    internal DockDrag? Drag { get; private set; }

    // ------------------------------------------------------------------------------------------------------------
    // Moving panes from code
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>Several changes until the matching <see cref="EndUpdate"/> are laid out once.</summary>
    public void BeginUpdate()
    {
        if (_updating++ == 0 && !_committing)
        {
            _focusedBefore = ActivePane is { IsKeyboardFocusWithin: true } active ? active : null;
        }
    }

    /// <summary>Lays out the changes since <see cref="BeginUpdate"/>.</summary>
    public void EndUpdate()
    {
        if (_updating == 0)
        {
            throw new InvalidOperationException("EndUpdate without BeginUpdate.");
        }

        if (--_updating == 0)
        {
            Commit();
        }
    }

    private void Change(Action change)
    {
        BeginUpdate();
        try
        {
            change();
            _layoutNoted = true;
        }
        finally
        {
            EndUpdate();
        }
    }

    private void Check(DockPane pane)
    {
        ArgumentNullException.ThrowIfNull(pane);
        if (pane.Workspace != this)
        {
            throw new ArgumentException("The pane is not in this workspace: add it to Panes first.", nameof(pane));
        }
    }

    /// <summary>Docks a pane at an edge of the whole workspace.</summary>
    /// <param name="pane">The pane.</param>
    /// <param name="edge">The edge.</param>
    /// <param name="size">Its width or height; 0: <see cref="DockPane.PaneSize"/>.</param>
    public void DockToEdge(DockPane pane, DockEdge edge, double size = 0)
    {
        Check(pane);
        CheckTool(pane);
        Change(() =>
        {
            Detach(pane, keepHome: false);
            DockGroupNode group = new();
            Attach(pane, group);
            InsertAtEdge(group, edge, size > 0 ? size : SizeAt(pane, edge));
            pane.SetEdgeCore(edge);
            NoteState(pane, DockPaneState.Docked);
        });
    }

    /// <summary>Docks a pane beside another one, which can also be in a floating window.</summary>
    /// <param name="pane">The pane to move.</param>
    /// <param name="target">The pane it goes beside.</param>
    /// <param name="edge">On which side.</param>
    /// <param name="size">Its width or height; 0: half of the space, or its <see cref="DockPane.PaneSize"/> beside documents.</param>
    public void DockBeside(DockPane pane, DockPane target, DockEdge edge, double size = 0)
    {
        Check(pane);
        Check(target);
        if (pane == target)
        {
            throw new ArgumentException("A pane cannot go beside itself.", nameof(target));
        }

        DockGroupNode group = GroupForTarget(target);
        if (!group.IsDocuments)
        {
            CheckTool(pane);
        }

        MoveBeside([pane], null, group, edge, size);
    }

    /// <summary>Makes a pane a tab beside another one.</summary>
    /// <param name="pane">The pane to move.</param>
    /// <param name="target">The pane whose group it joins.</param>
    /// <param name="index">Its place among the tabs; -1: the last.</param>
    public void TabWith(DockPane pane, DockPane target, int index = -1)
    {
        Check(pane);
        Check(target);
        if (pane == target)
        {
            return;
        }

        DockGroupNode group = GroupForTarget(target);
        if (!group.IsDocuments)
        {
            CheckTool(pane);
        }

        MoveToTabs([pane], group, index);
    }

    /// <summary>Opens a pane as a tab of the document area. A tool pane can be there too.</summary>
    public void DockAsDocument(DockPane pane)
    {
        Check(pane);
        MoveToTabs([pane], DocumentGroup, -1);
    }

    /// <summary>Moves a pane to a window of its own, where it was last.</summary>
    public void Float(DockPane pane) => Float(pane, Rect.Empty);

    /// <summary>Moves a pane to a window of its own.</summary>
    /// <param name="pane">The pane.</param>
    /// <param name="bounds">The bounds of the window on the screen; empty: where it was last, or near the workspace.</param>
    public void Float(DockPane pane, Rect bounds)
    {
        Check(pane);
        FloatPanes([pane], bounds);
    }

    /// <summary>Moves a pane behind a button at its edge of the workspace.</summary>
    public void AutoHide(DockPane pane)
    {
        Check(pane);
        if (pane.State != DockPaneState.AutoHidden)
        {
            Change(() => AutoHideCore(pane));
        }
    }

    /// <summary>Docks a pane where it was docked last.</summary>
    public void DockBack(DockPane pane)
    {
        Check(pane);
        if (pane.State != DockPaneState.Docked)
        {
            Change(() => DockBackCore(pane));
        }
    }

    /// <summary>Shows a pane where it was last, if it is hidden, and gives it the focus.</summary>
    public void Activate(DockPane pane)
    {
        Check(pane);
        if (pane.State == DockPaneState.Hidden)
        {
            SetPaneState(pane, pane.StateBeforeHidden == DockPaneState.Hidden ? DockPaneState.Docked : pane.StateBeforeHidden);
        }

        if (pane.State == DockPaneState.AutoHidden)
        {
            OpenFlyout(pane, byHover: false);
        }
        else if (pane.Group is { } group && group.Selected != pane)
        {
            group.Selected = pane;
            group.View?.Sync();
            NoteLayoutChanged();
        }

        SetActive(pane);
        if (_updating > 0)
        {
            _focusedBefore = pane;
            return;
        }

        if (IsVisible && !DesignerProperties.GetIsInDesignMode(this))
        {
            WindowOf(pane)?.Activate();
            if (!pane.IsMeasureValid)
            {
                // Its tab was never in front: the templates of its content come with the layout.
                pane.UpdateLayout();
            }

            pane.FocusContent();
        }
    }

    /// <summary>
    ///  Closes a pane as the user does: <see cref="PaneClosing"/> can cancel it; then it is hidden or removed
    ///  (<see cref="DockPane.CloseAction"/>). False: it was cancelled.
    /// </summary>
    public bool Close(DockPane pane)
    {
        Check(pane);
        if (pane.State == DockPaneState.Hidden && pane.HidesOnClose)
        {
            return true;
        }

        DockPaneClosingEventArgs closing = new(pane);
        pane.OnClosing(closing);
        if (!closing.Cancel)
        {
            OnPaneClosing(closing);
        }

        if (closing.Cancel)
        {
            return false;
        }

        if (pane.Workspace != this)
        {
            return true;
        }

        // The focus goes to the pane used before it in the same group, else to the last document.
        bool focused = pane.IsKeyboardFocusWithin;
        DockGroupNode? group = pane.Group;
        if (group is not null && group.Selected == pane && _recent.Find(p => p != pane && p.Group == group) is { } neighbor)
        {
            group.Selected = neighbor;
        }

        if (!pane.HidesOnClose)
        {
            Panes.Remove(pane);
        }
        else
        {
            SetPaneState(pane, DockPaneState.Hidden);
        }

        if (ActivePane is null || ActivePane == pane || focused)
        {
            // (The group of a pane that slid out holds nothing else.)
            DockPane? next = (group?.Selected is { } other && other != pane ? other : null) ?? ActiveDocument ?? _recent.Find(p => p.IsShown);
            if (next is not null && focused)
            {
                Activate(next);
            }
            else
            {
                SetActive(next);
            }
        }

        pane.OnClosed(EventArgs.Empty);
        OnPaneClosed(new DockPaneEventArgs(pane));

        return true;
    }

    /// <summary>Closes all documents, except one. False: a handler cancelled one; the ones after it stay open.</summary>
    public bool CloseDocuments(DockPane? except = null)
    {
        foreach (DockPane pane in Panes.Where(p => p != except && p.CanClose && p.State != DockPaneState.Hidden && p.Group is { IsDocuments: true }).ToArray())
        {
            if (pane.Workspace == this && !Close(pane))
            {
                return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------------------------------------------------
    // The changes of the tree. Each runs inside Change; Commit then brings the controls in line.
    // ------------------------------------------------------------------------------------------------------------

    private static void CheckTool(DockPane pane)
    {
        if (pane.Kind == DockPaneKind.Document)
        {
            throw new ArgumentException("A document can only be in the document area or in a window of its own.", nameof(pane));
        }
    }

    /// <summary>The group a pane is in, or goes back to.</summary>
    private DockGroupNode GroupForTarget(DockPane target)
    {
        if (target.State is DockPaneState.Hidden or DockPaneState.AutoHidden)
        {
            throw new ArgumentException("The target pane is hidden.", nameof(target));
        }

        return target.Group!;
    }

    /// <summary>The document group that takes new documents: the one used last.</summary>
    private DockGroupNode DocumentGroup
    {
        get
        {
            DockGroupNode? used = _recent.Find(p => p.State == DockPaneState.Docked && p.Group is { IsDocuments: true })?.Group;
            return used ?? _documents;
        }
    }

    private bool IsInWorkspace(DockGroupNode group) => Root(group) == _surface.Root;

    private static DockNode Root(DockNode node)
    {
        while (node.Parent is { } parent)
        {
            node = parent;
        }

        return node;
    }

    private static bool IsNowhere(Rect bounds) => bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0;

    internal DockFloatingWindow? WindowOf(DockPane pane) => pane.State == DockPaneState.Floating && pane.Group is { } group ? WindowOf(group) : null;

    private DockFloatingWindow? WindowOf(DockGroupNode group)
    {
        DockNode root = Root(group);
        return _windows.Find(w => w.Surface.Root == root);
    }

    private static double SizeAt(DockPane pane, DockEdge edge) => DockTree.IsSideBySide(edge) ? pane.PaneSize.Width : pane.PaneSize.Height;

    private void InsertAtEdge(DockNode node, DockEdge edge, double size)
    {
        DockNode root = _surface.Root!;
        if (IsNowhere(root.Bounds))
        {
            root.Bounds = new Rect(_surface.SurfaceSize);
        }

        _surface.Root = DockTree.Insert(root, root, node, edge, size);
    }

    /// <summary>Takes a pane out of where it is. With <paramref name="keepHome"/> its docked place waits for it.</summary>
    private void Detach(DockPane pane, bool keepHome)
    {
        _autoHidden.Remove(pane);
        if (!keepHome)
        {
            ForgetHome(pane);
        }

        if (pane.Group is not { } group)
        {
            return;
        }

        if (group == _flyout.Node)
        {
            _flyout.Close();
            return;
        }

        int index = group.Panes.IndexOf(pane);
        if (IsInWorkspace(group))
        {
            if (!group.IsDocuments && !IsNowhere(group.Bounds))
            {
                DockEdge edge = EdgeOf(group) ?? pane.Edge;
                pane.SetEdgeCore(edge);
                pane.SetPaneSizeCore(DockTree.IsSideBySide(edge) ? new Size(group.Bounds.Width, pane.PaneSize.Height) : new Size(pane.PaneSize.Width, group.Bounds.Height));
            }

            if (keepHome)
            {
                ForgetHome(pane);
                group.Absent.Add(pane);
                pane.HomeGroup = group;
                pane.HomeIndex = index;
            }
        }
        else if (WindowOf(group) is { } window)
        {
            pane.FloatingBounds = window.Bounds;
        }

        group.Panes.RemoveAt(index);
        pane.Group = null;
        if (group.Selected == pane)
        {
            group.Selected = group.Panes.Count == 0 ? null : group.Panes[Math.Min(index, group.Panes.Count - 1)];
        }
    }

    private static void ForgetHome(DockPane pane)
    {
        pane.HomeGroup?.Absent.Remove(pane);
        pane.HomeGroup = null;
    }

    private static void Attach(DockPane pane, DockGroupNode group, int index = -1, bool select = true)
    {
        group.Panes.Insert(index < 0 || index > group.Panes.Count ? group.Panes.Count : index, pane);
        pane.Group = group;
        if (select || group.Selected is null)
        {
            group.Selected = pane;
        }
    }

    /// <summary>The side of the documents a tool group is on, or null when it is none.</summary>
    internal DockEdge? EdgeOf(DockGroupNode group)
    {
        // The split where the way to the documents and the way to the group part.
        for (DockNode node = group; node.Parent is { } parent; node = parent)
        {
            int documents = parent.Children.FindIndex(c => c != node && c.Groups.Any(g => g.IsDocuments));
            if (documents >= 0)
            {
                bool before = parent.Children.IndexOf(node) < documents;
                return parent.SideBySide ? (before ? DockEdge.Left : DockEdge.Right) : before ? DockEdge.Top : DockEdge.Bottom;
            }
        }

        return null;
    }

    private void DockBackCore(DockPane pane)
    {
        if (pane.HomeGroup is { } home && (pane.Kind == DockPaneKind.Tool || home.IsDocuments))
        {
            int index = pane.HomeIndex;
            Detach(pane, keepHome: true);
            ForgetHome(pane);
            Attach(pane, home, index);
        }
        else
        {
            Detach(pane, keepHome: false);
            Place(pane);
        }

        NoteState(pane, DockPaneState.Docked);
    }

    /// <summary>The first place of a pane: by its kind and edge.</summary>
    private void Place(DockPane pane)
    {
        if (pane.Kind == DockPaneKind.Document)
        {
            Attach(pane, DocumentGroup);
            return;
        }

        DockGroupNode? group = _surface.Groups.FirstOrDefault(g => g.StartEdge == pane.Edge && g.Panes.Count > 0);
        if (group is not null)
        {
            Attach(pane, group, select: false);
            return;
        }

        group = new DockGroupNode { StartEdge = pane.Edge };
        Attach(pane, group);
        InsertAtEdge(group, pane.Edge, SizeAt(pane, pane.Edge));
    }

    private void AutoHideCore(DockPane pane)
    {
        Detach(pane, keepHome: true);
        _autoHidden.Add(pane);
        NoteState(pane, DockPaneState.AutoHidden);
    }

    internal void AutoHideGroup(DockGroupNode group) => Change(() =>
    {
        foreach (DockPane pane in group.Panes.Where(p => p.Allows(DockPlaces.AutoHide)).ToArray())
        {
            AutoHideCore(pane);
        }
    });

    /// <summary>The pin of a pane that slid out: the panes that were hidden with it come back too.</summary>
    internal void PinGroup(DockPane pane)
    {
        DockPane[] panes = pane.HomeGroup is { } home ? [.. _autoHidden.Where(p => p != pane && p.HomeGroup == home).OrderBy(p => p.HomeIndex), pane] : [pane];
        Change(() =>
        {
            foreach (DockPane member in panes)
            {
                DockBackCore(member);
            }
        });
        Activate(pane);
    }

    internal void ToggleFloating(DockPane[] panes)
    {
        if (panes.Length == 0)
        {
            return;
        }

        DockPane active = panes.FirstOrDefault(p => p.IsActive) ?? panes[0];
        if (active.State == DockPaneState.Floating)
        {
            Change(() =>
            {
                foreach (DockPane pane in panes)
                {
                    DockBackCore(pane);
                }
            });
        }
        else if (AllowDragging && Array.TrueForAll(panes, p => p.Allows(DockPlaces.Floating)))
        {
            FloatPanes(panes, Rect.Empty);
        }

        Activate(active);
    }

    internal void FloatPanes(DockPane[] panes, Rect bounds)
    {
        if (panes.Length == 0)
        {
            return;
        }

        bool documents = panes[0].Group is { IsDocuments: true } || Array.Exists(panes, p => p.Kind == DockPaneKind.Document);
        DockPane? selected = Array.Find(panes, p => p.IsShown);
        if (bounds.IsEmpty)
        {
            bounds = DefaultFloatingBounds(panes[0], documents);
        }

        Change(() =>
        {
            DockGroupNode group = new() { IsDocuments = documents };
            foreach (DockPane pane in panes)
            {
                Detach(pane, keepHome: true);
                Attach(pane, group, select: pane == selected);
                NoteState(pane, DockPaneState.Floating);
            }

            AddWindow(group, DockScreen.OnScreen(bounds), maximized: false);
        });
    }

    private DockFloatingWindow AddWindow(DockNode root, Rect bounds, bool maximized)
    {
        DockFloatingWindow window = new(this, root, bounds, maximized);
        _windows.Add(window);
        return window;
    }

    private Rect DefaultFloatingBounds(DockPane pane, bool documents)
    {
        if (!pane.FloatingBounds.IsEmpty)
        {
            return pane.FloatingBounds;
        }

        Rect area = DockScreen.BoundsOf(this) ?? new Rect(100, 100, 600, 400);
        Size size = documents ? new Size(Math.Max(320, Math.Round(area.Width / 2)), Math.Max(240, Math.Round(area.Height / 2))) : new Size(Math.Max(220, pane.PaneSize.Width), Math.Max(240, pane.PaneSize.Height));
        double step = 24 * (_windows.Count % 8);
        return new Rect(Math.Round(area.X + (area.Width - size.Width) / 2) + step, Math.Round(area.Y + (area.Height - size.Height) / 3) + step, size.Width, size.Height);
    }

    /// <summary>Panes become tabs of a group.</summary>
    internal void MoveToTabs(DockPane[] panes, DockGroupNode group, int index)
    {
        bool docked = IsInWorkspace(group);
        DockPane selected = Array.Find(panes, p => p.IsShown) ?? panes[0];
        Change(() =>
        {
            foreach (DockPane pane in panes)
            {
                if (pane.Group == group && index > group.Panes.IndexOf(pane))
                {
                    index--;
                }

                Detach(pane, keepHome: !docked);
                Attach(pane, group, index, select: pane == selected);
                index = index < 0 ? -1 : index + 1;
                NoteState(pane, docked ? DockPaneState.Docked : DockPaneState.Floating);
            }
        });
    }

    /// <summary>Panes, or the whole content of a floating window, go beside a group.</summary>
    internal void MoveBeside(DockPane[] panes, DockFloatingWindow? window, DockGroupNode target, DockEdge edge, double size)
    {
        bool docked = IsInWorkspace(target);
        bool tool = !Array.Exists(panes, p => p.Kind == DockPaneKind.Document);
        DockPane? selected = Array.Find(panes, p => p.IsShown);
        Change(() =>
        {
            DockNode node = TakeNode(panes, window, asDocuments: target.IsDocuments && !tool, keepHome: !docked, selected);
            if (size <= 0)
            {
                size = SizeAt(panes[0], edge);
            }

            DockSurface surface = docked ? _surface : WindowOf(target)!.Surface;
            surface.Root = DockTree.Insert(surface.Root!, target, node, edge, size);
            foreach (DockPane pane in panes)
            {
                NoteState(pane, docked ? DockPaneState.Docked : DockPaneState.Floating);
            }
        });
    }

    /// <summary>Panes, or the whole content of a floating window, go to an edge of the workspace.</summary>
    internal void MoveToEdge(DockPane[] panes, DockFloatingWindow? window, DockEdge edge)
    {
        DockPane? selected = Array.Find(panes, p => p.IsShown);
        Change(() =>
        {
            DockNode node = TakeNode(panes, window, asDocuments: false, keepHome: false, selected);
            InsertAtEdge(node, edge, SizeAt(panes[0], edge));
            foreach (DockPane pane in panes)
            {
                pane.SetEdgeCore(edge);
                NoteState(pane, DockPaneState.Docked);
            }
        });
    }

    private DockNode TakeNode(DockPane[] panes, DockFloatingWindow? window, bool asDocuments, bool keepHome, DockPane? selected)
    {
        if (window is not null && window.Surface.Root is DockSplitNode root)
        {
            foreach (DockPane pane in panes)
            {
                ForgetHome(pane);
            }

            // Its groups get new views on the other surface.
            foreach (DockGroupNode moved in root.Groups)
            {
                ReleaseView(moved);
            }

            window.Surface.Root = null;
            return root;
        }

        DockGroupNode group = new() { IsDocuments = asDocuments };
        foreach (DockPane pane in panes)
        {
            Detach(pane, keepHome);
            Attach(pane, group, select: pane == selected);
        }

        return group;
    }

    /// <summary>What the setter of <see cref="DockPane.State"/> does.</summary>
    internal void SetPaneState(DockPane pane, DockPaneState state)
    {
        switch (state)
        {
            case DockPaneState.Docked:
                DockBack(pane);
                break;
            case DockPaneState.Floating:
                Float(pane);
                break;
            case DockPaneState.AutoHidden:
                AutoHide(pane);
                break;
            default:
                if (pane.State != DockPaneState.Hidden)
                {
                    Change(() =>
                    {
                        pane.StateBeforeHidden = pane.State;
                        Detach(pane, keepHome: true);
                        NoteState(pane, DockPaneState.Hidden);
                    });
                }

                break;
        }
    }

    private void NoteState(DockPane pane, DockPaneState state)
    {
        DockPaneState old = pane.State;
        if (pane.SetStateCore(state) && !_stateChanges.Exists(c => c.Pane == pane))
        {
            _stateChanges.Add((pane, old));
        }
    }

    internal void NoteLayoutChanged()
    {
        _layoutNoted = true;
        if (_updating == 0 && !_committing)
        {
            RaiseChanges();
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Panes that come, go and change
    // ------------------------------------------------------------------------------------------------------------

    internal void OnPaneAdded(DockPane pane)
    {
        pane.Workspace = this;
        AddLogicalChild(pane);
        Change(() =>
        {
            switch (pane.State)
            {
                case DockPaneState.AutoHidden:
                    _autoHidden.Add(pane);
                    break;
                case DockPaneState.Floating:
                    DockGroupNode group = new() { IsDocuments = pane.Kind == DockPaneKind.Document };
                    Rect bounds = DockScreen.OnScreen(DefaultFloatingBounds(pane, group.IsDocuments));
                    Attach(pane, group);
                    AddWindow(group, bounds, maximized: false);
                    break;
                case DockPaneState.Docked:
                    Place(pane);
                    break;
                default:
                    pane.StateBeforeHidden = DockPaneState.Docked;
                    break;
            }
        });
    }

    internal void OnPaneRemoved(DockPane pane)
    {
        Change(() =>
        {
            Detach(pane, keepHome: false);
            _recent.Remove(pane);
            _stateChanges.RemoveAll(c => c.Pane == pane);
            if (_focusedBefore == pane)
            {
                _focusedBefore = null;
            }

            pane.Workspace = null;
            pane.Host?.Release();
            RemoveLogicalChild(pane);
        });
        if (ActivePane == pane)
        {
            SetActive(null);
        }

        OnItemPaneRemoved(pane);
    }

    internal void OnPaneKindChanged(DockPane pane)
    {
        // A document cannot stay among the tool panes.
        if (pane.Kind == DockPaneKind.Document && pane.Group is { IsDocuments: false } or null)
        {
            Change(() =>
            {
                ForgetHome(pane);
                if (pane.State != DockPaneState.Hidden)
                {
                    Detach(pane, keepHome: false);
                    Place(pane);
                    NoteState(pane, DockPaneState.Docked);
                }
            });
        }
    }

    internal void OnPaneEdgeChanged(DockPane pane)
    {
        if (pane.State == DockPaneState.AutoHidden)
        {
            Change(CloseFlyout);
        }
        else if (pane is { State: DockPaneState.Docked, Kind: DockPaneKind.Tool, Group.IsDocuments: false })
        {
            Change(() =>
            {
                DockEdge edge = pane.Edge;
                Detach(pane, keepHome: false);
                pane.SetEdgeCore(edge);
                Place(pane);
            });
        }
        else
        {
            Change(() => ForgetHome(pane));
        }
    }

    /// <summary>The application gave a pane another size: the place it is docked in, at a side of the documents, takes it.</summary>
    internal void OnPaneSizeChanged(DockPane pane)
    {
        if (pane.Group is not { IsDocuments: false } group)
        {
            return;
        }

        if (group == _flyout.Node)
        {
            _flyout.Resized();
            return;
        }

        if (!IsInWorkspace(group) || EdgeOf(group) is not { } edge)
        {
            return;
        }

        bool sideBySide = DockTree.IsSideBySide(edge);
        for (DockNode node = group; node.Parent is { } parent; node = parent)
        {
            if (parent.SideBySide == sideBySide && parent.Fills && !node.Fills)
            {
                node.Length = SizeAt(pane, edge);
                Commit();
                NoteLayoutChanged();
                return;
            }
        }
    }

    internal void OnPaneAppearanceChanged(DockPane pane)
    {
        pane.Group?.View?.SyncParts();
        if (pane.State == DockPaneState.AutoHidden)
        {
            Strip(pane.Edge).Sync();
        }

        WindowOf(pane)?.UpdateTitle();
    }

    /// <summary>The focus went into a pane.</summary>
    internal void NoteActive(DockPane pane)
    {
        if (!_committing && _updating == 0)
        {
            SetActive(pane);
        }
    }

    private void OnActivePaneSet(DockPane? pane)
    {
        if (pane == _activePane)
        {
            return;
        }

        if (pane is null)
        {
            SetActive(null);
        }
        else if (pane.Workspace == this)
        {
            Activate(pane);
        }
        else
        {
            SetCurrentValue(ActivePaneProperty, _activePane);
            throw new ArgumentException("The pane is not in this workspace: add it to Panes first.");
        }
    }

    private void SetActive(DockPane? pane)
    {
        if (pane is not null && (_recent.Count == 0 || _recent[0] != pane))
        {
            _recent.Remove(pane);
            _recent.Insert(0, pane);
        }

        if (_activePane == pane)
        {
            return;
        }

        DockPane? old = _activePane;
        _activePane = pane;
        SetCurrentValue(ActivePaneProperty, pane);
        old?.SetActiveCore(false);
        pane?.SetActiveCore(true);
        old?.Group?.View?.SyncParts();
        pane?.Group?.View?.SyncParts();
        if (pane is not null)
        {
            WindowOf(pane)?.UpdateTitle();
        }

        if (_flyout.Pane is { } open && open != pane)
        {
            CloseFlyout();
        }

        NoteActiveDocument();
        OnActivePaneChanged(EventArgs.Empty);
    }

    // ------------------------------------------------------------------------------------------------------------
    // From the tree to the elements
    // ------------------------------------------------------------------------------------------------------------

    private void Commit()
    {
        if (_updating > 0)
        {
            return;
        }

        if (_committing)
        {
            // Moving an element moves the focus, and code that hears of it can move panes: that comes after this.
            _commitAgain = true;
            return;
        }

        // The places a drag shows are not there any more when the application moves or closes a pane meanwhile.
        Drag?.Cancel();
        _committing = true;
        _commitAgain = false;
        try
        {
            // The document area stays when its last document goes, in the group that still has some.
            if (_documents.Panes.Count == 0 && _surface.Groups.FirstOrDefault(g => g.IsDocuments && g.Panes.Count > 0) is { } used)
            {
                _documents.IsPermanent = false;
                _documents = used;
                used.IsPermanent = true;
            }

            List<DockGroupNode> gone = [];
            _surface.Root = DockTree.Prune(_surface.Root!, gone.Add);
            foreach (DockFloatingWindow window in _windows)
            {
                window.Surface.Root = window.Surface.Root is { } root ? DockTree.Prune(root, gone.Add) : null;
            }

            SyncViews(_surface);
            foreach (DockFloatingWindow window in _windows)
            {
                SyncViews(window.Surface);
            }

            foreach (DockPane pane in Panes)
            {
                if (pane.Group is null)
                {
                    pane.Host?.Release();
                }
            }

            foreach (DockGroupNode group in gone)
            {
                ReleaseView(group);
            }

            foreach (DockFloatingWindow window in _windows.FindAll(w => w.Surface.Root is null))
            {
                _windows.Remove(window);
                window.Discard();
            }

            foreach (DockEdgeStrip strip in _strips)
            {
                strip.Sync();
            }

            _surface.Update();
            _frame.InvalidateMeasure();
            SyncEmptyText();
            foreach (DockFloatingWindow window in _windows)
            {
                window.Sync();
            }

            ShowWindows();
        }
        finally
        {
            _committing = false;
        }

        if (_commitAgain)
        {
            Commit();
            return;
        }

        if (_focusedBefore is { } focused)
        {
            _focusedBefore = null;
            if (focused.Workspace == this && focused.IsShown && !focused.IsKeyboardFocusWithin)
            {
                Activate(focused);
            }
        }

        RaiseChanges();
    }

    private void RaiseChanges()
    {
        (DockPane Pane, DockPaneState Old)[] changes = [.. _stateChanges];
        _stateChanges.Clear();
        foreach ((DockPane pane, DockPaneState old) in changes)
        {
            if (pane.State != old && pane.Workspace == this)
            {
                pane.OnStateChanged(EventArgs.Empty);
                OnPaneStateChanged(new DockPaneStateChangedEventArgs(pane, old));
            }
        }

        NoteActiveDocument();
        if (_layoutNoted)
        {
            _layoutNoted = false;
            OnLayoutChanged(EventArgs.Empty);
        }
    }

    private void SyncViews(DockSurface surface)
    {
        DockGroupNode[] groups = [.. surface.Groups];
        foreach (DockGroupNode group in groups)
        {
            if (!group.IsShown)
            {
                ReleaseView(group);
                continue;
            }

            if (group.View is null)
            {
                group.View = new DockGroupView(this, group);
                surface.Children.Add(group.View);
            }

            group.View.Sync();
        }
    }

    private static void ReleaseView(DockGroupNode group)
    {
        DockGroupView? view = group.View;
        group.View = null;
        view?.Discard();
    }

    /// <summary>The text of the empty document area.</summary>
    private void SyncEmptyText() => _frame.SetEmpty(_documents.Panes.Count == 0 ? EmptyText : null);

    internal Rect EmptyBounds => _documents.Bounds;

    /// <summary>The floating windows are shown while the workspace is.</summary>
    private void ShowWindows()
    {
        bool shown = IsVisible && IsLoaded && !DesignerProperties.GetIsInDesignMode(this);
        Window? host = shown ? Window.GetWindow(this) : null;
        foreach (DockFloatingWindow window in _windows.ToArray())
        {
            window.ShowFor(shown, host);
        }
    }

    private void OnShownChanged()
    {
        if (!IsVisible)
        {
            Drag?.Cancel();
            CloseFlyout();
            CloseNavigator();
        }

        ShowWindows();
    }

    // ------------------------------------------------------------------------------------------------------------
    // The element
    // ------------------------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? _frame : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>The panes, wherever they are shown, and the parts around them.</summary>
    protected override IEnumerator LogicalChildren
    {
        get
        {
            // The panes first: a walk through the tree that comes to a pane by the element that shows it, before it came
            // here, would leave the pane without the inherited value.
            List<object> children = [.. Panes, _frame, .. _windows.Select(w => w.Frame)];
            return children.GetEnumerator();
        }
    }

    internal void Adopt(FrameworkElement part) => AddLogicalChild(part);

    internal void Disown(FrameworkElement part) => RemoveLogicalChild(part);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        UpdatePalette();
        _frame.Measure(constraint);

        // The panes say nothing about the size: the workspace takes the room it gets.
        return new Size(double.IsFinite(constraint.Width) ? 0 : 600, double.IsFinite(constraint.Height) ? 0 : 400);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _frame.Arrange(new Rect(arrangeBounds));
        return arrangeBounds;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DockWorkspaceAutomationPeer(this);

    // ------------------------------------------------------------------------------------------------------------
    // Colors: each resource they can come from is watched by a property, so that a change of the theme is seen.
    // ------------------------------------------------------------------------------------------------------------

    private static readonly DependencyProperty[] s_watched = [.. DockPalette.Keys.Select((_, i) => Watch("Key" + i)), Watch("Accent1"), Watch("Accent2"), Watch("Accent3")];
    private static readonly DependencyProperty s_windowBackProperty = Watch("WindowBack");

    private static DependencyProperty Watch(string name) => DependencyProperty.RegisterAttached("Watched" + name, typeof(object), typeof(DockWorkspace),
        new FrameworkPropertyMetadata(null, (d, _) => ((DockWorkspace)d).InvalidateMeasure()));

    private void FollowTheme()
    {
        int keys = DockPalette.Keys.Length;
        for (int i = 0; i < keys; i++)
        {
            SetResourceReference(s_watched[i], DockPalette.Keys[i]);
        }

        // Every theme of WPF NT gives the modern controls its accent; Microsoft's Fluent theme has its own name for it.
        SetResourceReference(s_watched[keys], "DataGridViewVisualCell.Primary");
        SetResourceReference(s_watched[keys + 1], "AccentFillColorDefaultBrush");
        SetResourceReference(s_watched[keys + 2], SystemColors.HighlightBrushKey);
        SetBinding(s_windowBackProperty, new Binding { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Window), 1), Path = new PropertyPath(BackgroundProperty), FallbackValue = null });
    }

    private void UpdatePalette()
    {
        int keys = DockPalette.Keys.Length;
        bool highContrast = SystemParameters.HighContrast;
        Color text = Solid(Foreground) ?? (ModernTheme.UsesDark(this) ? Colors.White : Colors.Black);
        Color back = Solid(Background) is { A: 255 } own ? own : Solid(GetValue(s_windowBackProperty)) is { A: 255 } window ? window
            : DockPalette.IsLight(text) ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
        Color accent = highContrast ? SystemColors.HighlightColor
            : Solid(GetValue(s_watched[keys])) ?? Solid(GetValue(s_watched[keys + 1])) ?? Solid(GetValue(s_watched[keys + 2])) ?? SystemColors.HighlightColor;
        DockPalette palette = DockPalette.Make(name => Solid(GetValue(s_watched[Array.IndexOf(DockPalette.Keys, name)])), back, text, accent, highContrast);
        if (!palette.Equals(DockPalette.Of(this)))
        {
            SetValue(DockPalette.CurrentProperty, palette);
        }

        static Color? Solid(object? value) => value switch
        {
            Color color => color,
            SolidColorBrush brush => brush.Color,
            _ => null,
        };
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ForegroundProperty || e.Property == BackgroundProperty || e.Property == ModernTheme.IsDarkProperty)
        {
            InvalidateMeasure();
        }
        else if (e.Property == FlowDirectionProperty)
        {
            SetValue(DockPart.DirectionProperty, e.NewValue);
        }
    }
}
