// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>
///  A pane of a <see cref="DockWorkspace"/>: a content with a title that the user can dock at an edge, put behind a button
///  at the edge, move to a window of its own, or open as a tab of the document area.
/// </summary>
/// <remarks>
///  <para>
///   Set <see cref="Kind"/>, <see cref="Edge"/>, <see cref="PaneSize"/> and <see cref="State"/> before the pane is added
///   to <see cref="DockWorkspace.Panes"/>: they say where it starts. Give it a <see cref="LayoutName"/> (or an
///   <c>x:Name</c>): saved layouts know the panes by it.
///  </para>
///  <para>
///   Wherever it is, also in a window of its own, a pane inherits the data context, the resources and the fonts of the
///   workspace.
///  </para>
/// </remarks>
[ToolboxItem(false)]
[DesignTimeVisible(false)]
[DefaultProperty(nameof(Text))]
[DefaultEvent(nameof(StateChanged))]
public class DockPane : ContentControl
{
    /// <summary>Identifies the <see cref="Text"/> property.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(DockPane),
        new FrameworkPropertyMetadata(string.Empty, OnAppearanceChanged, (_, v) => v ?? string.Empty));

    /// <summary>Identifies the <see cref="LayoutName"/> property.</summary>
    public static readonly DependencyProperty LayoutNameProperty = DependencyProperty.Register(nameof(LayoutName), typeof(string), typeof(DockPane),
        new FrameworkPropertyMetadata(string.Empty, null, (_, v) => v ?? string.Empty));

    /// <summary>Identifies the <see cref="Kind"/> property.</summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(DockPaneKind), typeof(DockPane),
        new FrameworkPropertyMetadata(DockPaneKind.Tool, (d, _) => ((DockPane)d).Workspace?.OnPaneKindChanged((DockPane)d)), v => Enum.IsDefined((DockPaneKind)v));

    /// <summary>Identifies the <see cref="State"/> property.</summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(DockPaneState), typeof(DockPane),
        new FrameworkPropertyMetadata(DockPaneState.Docked, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((DockPane)d).OnStateSet((DockPaneState)e.NewValue)),
        v => Enum.IsDefined((DockPaneState)v));

    /// <summary>Identifies the <see cref="Edge"/> property.</summary>
    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(nameof(Edge), typeof(DockEdge), typeof(DockPane),
        new FrameworkPropertyMetadata(DockEdge.Left, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((DockPane)d).Unless(w => w.OnPaneEdgeChanged((DockPane)d))),
        v => Enum.IsDefined((DockEdge)v));

    /// <summary>Identifies the <see cref="PaneSize"/> property.</summary>
    public static readonly DependencyProperty PaneSizeProperty = DependencyProperty.Register(nameof(PaneSize), typeof(Size), typeof(DockPane),
        new FrameworkPropertyMetadata(new Size(240, 200), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((DockPane)d).Unless(w => w.OnPaneSizeChanged((DockPane)d)), (_, v) => Limited((Size)v)));

    /// <summary>Identifies the <see cref="AllowedPlaces"/> property.</summary>
    public static readonly DependencyProperty AllowedPlacesProperty = DependencyProperty.Register(nameof(AllowedPlaces), typeof(DockPlaces), typeof(DockPane),
        new FrameworkPropertyMetadata(DockPlaces.All, OnAppearanceChanged));

    /// <summary>Identifies the <see cref="CanClose"/> property.</summary>
    public static readonly DependencyProperty CanCloseProperty = DependencyProperty.Register(nameof(CanClose), typeof(bool), typeof(DockPane),
        new FrameworkPropertyMetadata(true, OnAppearanceChanged));

    /// <summary>Identifies the <see cref="CloseAction"/> property.</summary>
    public static readonly DependencyProperty CloseActionProperty = DependencyProperty.Register(nameof(CloseAction), typeof(DockCloseAction), typeof(DockPane),
        new FrameworkPropertyMetadata(DockCloseAction.Default));

    /// <summary>Identifies the <see cref="Image"/> property.</summary>
    public static readonly DependencyProperty ImageProperty = DependencyProperty.Register(nameof(Image), typeof(ImageSource), typeof(DockPane),
        new FrameworkPropertyMetadata(null, OnAppearanceChanged));

    /// <summary>Identifies the <see cref="ToolTipText"/> property.</summary>
    public static readonly DependencyProperty ToolTipTextProperty = DependencyProperty.Register(nameof(ToolTipText), typeof(string), typeof(DockPane),
        new FrameworkPropertyMetadata(string.Empty, OnAppearanceChanged, (_, v) => v ?? string.Empty));

    private static readonly DependencyPropertyKey IsActivePropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsActive), typeof(bool), typeof(DockPane), new FrameworkPropertyMetadata(false));

    /// <summary>Identifies the <see cref="IsActive"/> property.</summary>
    public static readonly DependencyProperty IsActiveProperty = IsActivePropertyKey.DependencyProperty;

    private DockPaneState _state = DockPaneState.Docked;
    private Rect _floatingBounds = Rect.Empty;
    private WeakReference<IInputElement>? _lastFocused;
    private bool _own;

    static DockPane()
    {
        FocusVisualStyleProperty.OverrideMetadata(typeof(DockPane), new FrameworkPropertyMetadata(null));
        IsTabStopProperty.OverrideMetadata(typeof(DockPane), new FrameworkPropertyMetadata(false));
        KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(DockPane), new FrameworkPropertyMetadata(KeyboardNavigationMode.Cycle));
    }

    /// <summary>Creates a tool pane.</summary>
    public DockPane()
    {
    }

    /// <summary>Creates a tool pane with a title.</summary>
    public DockPane(string text) => Text = text;

    /// <summary>Creates a pane with a title and a content.</summary>
    public DockPane(string text, object? content) : this(text) => Content = content;

    /// <summary>The workspace it belongs to.</summary>
    [Browsable(false)]
    public DockWorkspace? Workspace { get; internal set; }

    /// <summary>The group that shows it as a tab now (also in a floating window or sliding out), or null.</summary>
    internal DockGroupNode? Group { get; set; }

    /// <summary>The group of the workspace it goes back to when it is docked again.</summary>
    internal DockGroupNode? HomeGroup { get; set; }

    /// <summary>The place it had among the tabs of <see cref="HomeGroup"/>.</summary>
    internal int HomeIndex { get; set; }

    /// <summary>The state it had before it was hidden.</summary>
    internal DockPaneState StateBeforeHidden { get; set; }

    /// <summary>The element that has it as its visual child now, or null.</summary>
    internal DockPaneHost? Host { get; set; }

    /// <summary>The item of <see cref="DockWorkspace.DocumentsSource"/> it was made for.</summary>
    internal object? Item { get; set; }

    /// <summary>The title.</summary>
    [Localizable(true)]
    [Category("Appearance")]
    [Description("The title of the pane, on its tab and its caption.")]
    [Bindable(true)]
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The name that saved layouts know the pane by: any text, a path for example. Empty: <see cref="FrameworkElement.Name"/>.</summary>
    [Category("Docking")]
    [Description("The name that saved layouts know the pane by. Empty: the x:Name.")]
    public string LayoutName
    {
        get => (string)GetValue(LayoutNameProperty) is { Length: > 0 } name ? name : Name;
        set => SetValue(LayoutNameProperty, value);
    }

    /// <summary>What the pane is for: a tool at the edges, or a document.</summary>
    [Category("Docking")]
    [Description("Whether the pane is a tool at the edges of the workspace or a document in its middle.")]
    public DockPaneKind Kind
    {
        get => (DockPaneKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>
    ///  Where the pane is. Set before it is added, it is where the pane starts; later it moves the pane, as
    ///  <see cref="Open"/>, <see cref="Float()"/>, <see cref="AutoHide"/> do.
    /// </summary>
    [Category("Docking")]
    [Description("Whether the pane is docked, behind a button at the edge, in its own window, or hidden.")]
    public DockPaneState State
    {
        get => _state;
        set => SetValue(StateProperty, value);
    }

    /// <summary>The edge a tool pane starts at, and slides out from when it is auto-hidden.</summary>
    [Category("Docking")]
    [Description("The edge of the workspace the pane starts at, and slides out from.")]
    public DockEdge Edge
    {
        get => (DockEdge)GetValue(EdgeProperty);
        set => SetValue(EdgeProperty, value);
    }

    /// <summary>The size of the pane when it is docked at an edge (the width at the left and right, the height at the top and bottom) or slides out.</summary>
    [Category("Docking")]
    [Description("The width of the pane at the left and right edges, and its height at the top and bottom.")]
    public Size PaneSize
    {
        get => (Size)GetValue(PaneSizeProperty);
        set => SetValue(PaneSizeProperty, value);
    }

    /// <summary>The bounds of the pane's own window on the screen: where it was last, or where it will open. Empty: near the workspace.</summary>
    [Browsable(false)]
    public Rect FloatingBounds
    {
        get => _state == DockPaneState.Floating && Workspace?.WindowOf(this) is { } window ? window.Bounds : _floatingBounds;
        set => _floatingBounds = value;
    }

    /// <summary>The places the user can move the pane to. Code can move it anywhere.</summary>
    [Category("Docking")]
    [Description("The places the user can move the pane to.")]
    public DockPlaces AllowedPlaces
    {
        get => (DockPlaces)GetValue(AllowedPlacesProperty);
        set => SetValue(AllowedPlacesProperty, value);
    }

    /// <summary>Whether the user can close the pane.</summary>
    [Category("Docking")]
    [Description("Whether the user can close the pane.")]
    public bool CanClose
    {
        get => (bool)GetValue(CanCloseProperty);
        set => SetValue(CanCloseProperty, value);
    }

    /// <summary>Whether closing hides or removes the pane.</summary>
    [Category("Docking")]
    [Description("Whether closing hides the pane or removes it. Default: a document is removed, a tool pane hidden.")]
    public DockCloseAction CloseAction
    {
        get => (DockCloseAction)GetValue(CloseActionProperty);
        set => SetValue(CloseActionProperty, value);
    }

    /// <summary>A small picture on the tab and the button at the edge (16 by 16).</summary>
    [Category("Appearance")]
    [Description("The picture on the tab of the pane.")]
    public ImageSource? Image
    {
        get => (ImageSource?)GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    /// <summary>The tooltip of the tab: a path, for example. Empty: the title when it is cut off.</summary>
    [Category("Appearance")]
    [Description("The tooltip of the tab.")]
    [Localizable(true)]
    public string ToolTipText
    {
        get => (string)GetValue(ToolTipTextProperty);
        set => SetValue(ToolTipTextProperty, value);
    }

    /// <summary>Whether it is the pane the user works in.</summary>
    [Browsable(false)]
    public bool IsActive => (bool)GetValue(IsActiveProperty);

    /// <summary>Whether it is on the screen: not hidden, not behind a button or another tab.</summary>
    [Browsable(false)]
    public bool IsShown => Group is { } group && group.Selected == this;

    /// <summary>Occurs when <see cref="State"/> has changed.</summary>
    [Category("Docking")]
    [Description("Occurs when the pane was docked, auto-hidden, floated or hidden.")]
    public event EventHandler? StateChanged;

    /// <summary>Occurs before the pane is closed; it can be cancelled.</summary>
    [Category("Docking")]
    [Description("Occurs before the pane is closed.")]
    public event CancelEventHandler? Closing;

    /// <summary>Occurs when the pane was closed.</summary>
    [Category("Docking")]
    [Description("Occurs when the pane was closed.")]
    public event EventHandler? Closed;

    /// <summary>Shows the pane where it was last and gives it the focus.</summary>
    public void Open() => Required().Activate(this);

    /// <summary>Shows the pane and gives it the focus.</summary>
    public void Activate() => Required().Activate(this);

    /// <summary>Moves the pane to a window of its own, where it was last.</summary>
    public void Float() => Required().Float(this);

    /// <summary>Moves the pane behind a button at its edge of the workspace.</summary>
    public void AutoHide() => Required().AutoHide(this);

    /// <summary>Closes the pane: see <see cref="CloseAction"/>. False: a handler of <see cref="Closing"/> cancelled it.</summary>
    public bool Close() => Required().Close(this);

    private DockWorkspace Required() => Workspace ?? throw new InvalidOperationException("The pane is not in a workspace: add it to DockWorkspace.Panes first.");

    internal bool HidesOnClose => CloseAction == DockCloseAction.Hide || (CloseAction == DockCloseAction.Default && Kind == DockPaneKind.Tool);

    internal bool Allows(DockPlaces place) => (AllowedPlaces & place) == place;

    private static Size Limited(Size size) => size.IsEmpty ? new Size(DockSurface.MinimumGroupSize, DockSurface.MinimumGroupSize)
        : new Size(Math.Max(DockSurface.MinimumGroupSize, size.Width), Math.Max(DockSurface.MinimumGroupSize, size.Height));

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((DockPane)d).Workspace?.OnPaneAppearanceChanged((DockPane)d);

    /// <summary>The application (or a binding) set the state; the workspace sets it with <see cref="SetStateCore"/>.</summary>
    private void OnStateSet(DockPaneState state)
    {
        if (_own || state == _state)
        {
            return;
        }

        if (Workspace is { } workspace)
        {
            workspace.SetPaneState(this, state);
        }
        else
        {
            _state = state;
        }
    }

    private void Unless(Action<DockWorkspace> notify)
    {
        if (!_own && Workspace is { } workspace)
        {
            notify(workspace);
        }
    }

    private void SetOwn(DependencyProperty property, object value)
    {
        bool own = _own;
        _own = true;
        try
        {
            SetCurrentValue(property, value);
        }
        finally
        {
            _own = own;
        }
    }

    /// <summary>Records the state; the workspace has moved the pane already.</summary>
    internal bool SetStateCore(DockPaneState state)
    {
        bool changed = _state != state;
        _state = state;
        SetOwn(StateProperty, state);
        return changed;
    }

    internal void SetEdgeCore(DockEdge edge) => SetOwn(EdgeProperty, edge);

    internal void SetPaneSizeCore(Size size) => SetOwn(PaneSizeProperty, size);

    internal void SetActiveCore(bool active) => SetValue(IsActivePropertyKey, active);

    /// <summary>Raises the <see cref="StateChanged"/> event.</summary>
    protected internal virtual void OnStateChanged(EventArgs e) => StateChanged?.Invoke(this, e);

    /// <summary>Raises the <see cref="Closing"/> event.</summary>
    protected internal virtual void OnClosing(CancelEventArgs e) => Closing?.Invoke(this, e);

    /// <summary>Raises the <see cref="Closed"/> event.</summary>
    protected internal virtual void OnClosed(EventArgs e) => Closed?.Invoke(this, e);

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus is { } focused && focused != this)
        {
            _lastFocused = new WeakReference<IInputElement>(focused);
        }
    }

    /// <inheritdoc/>
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if ((bool)e.NewValue)
        {
            Workspace?.NoteActive(this);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (!e.Handled && !IsKeyboardFocusWithin && Workspace is { } workspace)
        {
            // A part of the content that takes no focus itself.
            workspace.Activate(this);
        }
    }

    /// <summary>Gives the focus to what had it last in the pane, else to its first control.</summary>
    internal void FocusContent()
    {
        if (IsKeyboardFocusWithin)
        {
            return;
        }

        if (_lastFocused is not null && _lastFocused.TryGetTarget(out IInputElement? last) && last is DependencyObject element && Contains(element) && last.Focus())
        {
            return;
        }

        ApplyTemplate();
        if (!MoveFocus(new TraversalRequest(FocusNavigationDirection.First)) || !IsKeyboardFocusWithin)
        {
            Focus();
        }
    }

    private bool Contains(DependencyObject? element)
    {
        while (element is not null && element != this)
        {
            element = (element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element);
        }

        return element is not null;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DockPaneAutomationPeer(this);
}

/// <summary>The panes of a <see cref="DockWorkspace"/>, wherever they are.</summary>
public sealed class DockPaneCollection : System.Collections.ObjectModel.Collection<DockPane>
{
    private readonly DockWorkspace _workspace;

    internal DockPaneCollection(DockWorkspace workspace) => _workspace = workspace;

    /// <summary>The pane with a <see cref="DockPane.LayoutName"/>, or null.</summary>
    public DockPane? this[string name]
    {
        get
        {
            foreach (DockPane pane in this)
            {
                if (string.Equals(pane.LayoutName, name, StringComparison.Ordinal))
                {
                    return pane;
                }
            }

            return null;
        }
    }

    /// <summary>Adds a tool pane with a title and a content at an edge.</summary>
    public DockPane AddTool(string name, string text, object? content, DockEdge edge = DockEdge.Left)
    {
        DockPane pane = new(text, content) { LayoutName = name, Edge = edge };
        Add(pane);
        return pane;
    }

    /// <summary>Adds a document with a title and a content.</summary>
    public DockPane AddDocument(string name, string text, object? content)
    {
        DockPane pane = new(text, content) { LayoutName = name, Kind = DockPaneKind.Document };
        Add(pane);
        return pane;
    }

    /// <summary>Adds several panes; the workspace is laid out once.</summary>
    public void AddRange(params DockPane[] panes)
    {
        ArgumentNullException.ThrowIfNull(panes);
        _workspace.BeginUpdate();
        try
        {
            foreach (DockPane pane in panes)
            {
                Add(pane);
            }
        }
        finally
        {
            _workspace.EndUpdate();
        }
    }

    /// <inheritdoc/>
    protected override void InsertItem(int index, DockPane item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Workspace is { } other)
        {
            if (other == _workspace)
            {
                throw new ArgumentException("The pane is in the workspace already.", nameof(item));
            }

            other.Panes.Remove(item);
        }

        if (item.Parent is not null)
        {
            throw new ArgumentException("The pane is inside another element: take it out first.", nameof(item));
        }

        base.InsertItem(index, item);
        _workspace.OnPaneAdded(item);
    }

    /// <inheritdoc/>
    protected override void RemoveItem(int index)
    {
        DockPane pane = this[index];
        base.RemoveItem(index);
        _workspace.OnPaneRemoved(pane);
    }

    /// <inheritdoc/>
    protected override void SetItem(int index, DockPane item)
    {
        if (this[index] != item)
        {
            RemoveItem(index);
            InsertItem(index, item);
        }
    }

    /// <inheritdoc/>
    protected override void ClearItems()
    {
        _workspace.BeginUpdate();
        try
        {
            while (Count > 0)
            {
                RemoveItem(Count - 1);
            }
        }
        finally
        {
            _workspace.EndUpdate();
        }
    }
}
