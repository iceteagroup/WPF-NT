// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;

namespace System.Windows.Automation.Peers;

/// <summary>
/// Base of the UI Automation peers of the modern controls: the control type, a name taken from the control's own
/// texts when <see cref="AutomationProperties.NameProperty"/> is not set, and children made of the drawn parts of
/// the control (<see cref="ModernPartAutomationPeer"/>: steps, cards, nodes, rows, buttons painted in
/// <c>OnRender</c>) followed by the peers of its child elements. Parts keep their peer while their key stays in the
/// control, so automation clients can hold on to them.
/// </summary>
public class ModernAutomationPeer : FrameworkElementAutomationPeer, ISelectionProvider
{
    private readonly AutomationControlType _controlType;
    private Dictionary<object, ModernPartAutomationPeer> _parts = new();

    /// <summary>Creates the peer of a modern control.</summary>
    public ModernAutomationPeer(FrameworkElement owner, AutomationControlType controlType)
        : base(owner)
    {
        _controlType = controlType;
    }

    /// <summary>The control type (overridable for controls whose type depends on their state).</summary>
    internal virtual AutomationControlType ControlType => _controlType;

    /// <summary>The name when <see cref="AutomationProperties.NameProperty"/> is not set.</summary>
    internal virtual string DefaultName => null;

    /// <summary>The help text when <see cref="AutomationProperties.HelpTextProperty"/> is not set.</summary>
    internal virtual string DefaultHelpText => null;

    /// <summary>The item status (for example a presence or a state) when <see cref="AutomationProperties.ItemStatusProperty"/> is not set.</summary>
    internal virtual string DefaultItemStatus => null;

    /// <summary>The drawn parts, in reading order (they come before the child elements).</summary>
    internal virtual IEnumerable<AutomationPart> GetParts() => Array.Empty<AutomationPart>();

    /// <summary>Whether the child elements of the control are listed (after the parts).</summary>
    internal virtual bool IncludeElementChildren => true;

    /// <summary>Whether the child elements come before the parts (a search box above a result list).</summary>
    internal virtual bool ElementsFirst => false;

    /// <summary>Selection over the parts (<see cref="ISelectionProvider"/>): null when the control has none.</summary>
    internal virtual (bool Multiple, bool Required)? Selection => null;

    /// <summary>Scrolling (<see cref="IScrollProvider"/>): null when the control does not scroll.</summary>
    internal virtual IScrollProvider ScrollProvider => null;

    /// <summary>Another pattern of the control (overridden by the peers that implement more).</summary>
    internal virtual object GetOwnPattern(PatternInterface patternInterface) => null;

    public override object GetPattern(PatternInterface patternInterface)
    {
        object own = GetOwnPattern(patternInterface);
        if (own is not null)
        {
            return own;
        }

        return patternInterface switch
        {
            PatternInterface.Selection when Selection is not null => this,
            PatternInterface.Scroll when ScrollProvider is { } scroll => scroll,
            _ => base.GetPattern(patternInterface),
        };
    }

    bool ISelectionProvider.CanSelectMultiple => Selection?.Multiple == true;

    bool ISelectionProvider.IsSelectionRequired => Selection?.Required == true;

    IRawElementProviderSimple[] ISelectionProvider.GetSelection()
    {
        var selected = new List<IRawElementProviderSimple>();
        void Walk(List<AutomationPeer> peers)
        {
            foreach (AutomationPeer peer in peers ?? new List<AutomationPeer>())
            {
                if (peer is ModernPartAutomationPeer part)
                {
                    if (part.Part.IsSelected?.Invoke() == true)
                    {
                        selected.Add(ProviderFromPeer(part));
                    }

                    if (part.Part.Children is { Count: > 0 })
                    {
                        Walk(part.GetChildren());
                    }
                }
            }
        }

        Walk(GetChildren());
        return selected.ToArray();
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => ControlType;

    protected override string GetClassNameCore() => Owner.GetType().Name;

    protected override string GetNameCore()
    {
        string name = base.GetNameCore();
        return string.IsNullOrEmpty(name) ? DefaultName ?? string.Empty : name;
    }

    protected override string GetHelpTextCore()
    {
        string help = base.GetHelpTextCore();
        return string.IsNullOrEmpty(help) ? DefaultHelpText ?? string.Empty : help;
    }

    protected override string GetItemStatusCore()
    {
        string status = base.GetItemStatusCore();
        return string.IsNullOrEmpty(status) ? DefaultItemStatus ?? string.Empty : status;
    }

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    protected override List<AutomationPeer> GetChildrenCore()
    {
        var children = new List<AutomationPeer>();
        List<AutomationPeer> elements = IncludeElementChildren ? base.GetChildrenCore() : null;
        if (ElementsFirst && elements is not null)
        {
            children.AddRange(elements);
        }

        _parts = ModernPartAutomationPeer.Sync(this, null, _parts, GetParts(), children);
        if (!ElementsFirst && elements is not null)
        {
            children.AddRange(elements);
        }

        return children.Count > 0 ? children : null;
    }

    /// <summary>The provider of a peer (for pattern implementations outside the peer classes).</summary>
    internal IRawElementProviderSimple Provider(AutomationPeer peer) => ProviderFromPeer(peer);

    /// <summary>The peer of a part by key (after the children were listed), or null.</summary>
    internal ModernPartAutomationPeer FindPart(object key)
    {
        if (key is null)
        {
            return null;
        }

        GetChildren();
        return ModernPartAutomationPeer.Find(_parts, key);
    }

    /// <summary>Converts a rectangle of the owner's coordinates to screen coordinates (Rect.Empty when the owner is not shown).</summary>
    internal Rect ToScreen(Rect bounds)
    {
        if (bounds.IsEmpty || PresentationSource.FromVisual(Owner) is null)
        {
            return Rect.Empty;
        }

        try
        {
            return new Rect(Owner.PointToScreen(bounds.TopLeft), Owner.PointToScreen(bounds.BottomRight));
        }
        catch (InvalidOperationException)
        {
            return Rect.Empty;
        }
    }

    /// <summary>The area of the owner where parts are visible (others are off screen).</summary>
    internal virtual Rect VisibleArea => new(Owner.RenderSize);

    private bool _refreshPending;

    /// <summary>
    /// Called when a modern control renders (its layout, state or scroll offset changed): when an automation client
    /// created its peer, the peer's children (the drawn parts and their bounds) are refreshed once the dispatcher is
    /// idle, coalescing the renders of one burst. Nothing is done while no peer exists.
    /// </summary>
    internal static void NotifyRendered(UIElement owner)
    {
        if (FromElement(owner) is not ModernAutomationPeer peer || peer._refreshPending)
        {
            return;
        }

        peer._refreshPending = true;
        owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            peer._refreshPending = false;
            peer.ResetChildrenCache();
        }));
    }

    /// <summary>Raises a property change on the peer of an element, if a client created it.</summary>
    internal static void RaisePropertyChanged(UIElement element, AutomationProperty property, object oldValue, object newValue)
    {
        if (FromElement(element) is { } peer && !Equals(oldValue, newValue))
        {
            peer.RaisePropertyChangedEvent(property, oldValue, newValue);
        }
    }

    // Scrolling (IScrollProvider) for controls with a vertical scroll offset.

    /// <summary>A vertical-only <see cref="IScrollProvider"/> over a scroll offset.</summary>
    internal sealed class VerticalScroll : IScrollProvider
    {
        private readonly Func<double> _offset;
        private readonly Func<double> _maximum;
        private readonly Func<double> _viewport;
        private readonly Action<double> _scroll;

        internal VerticalScroll(Func<double> offset, Func<double> maximum, Func<double> viewport, Action<double> scroll)
        {
            _offset = offset;
            _maximum = maximum;
            _viewport = viewport;
            _scroll = scroll;
        }

        public double HorizontalScrollPercent => ScrollPatternIdentifiers.NoScroll;

        public double VerticalScrollPercent => _maximum() <= 0 ? ScrollPatternIdentifiers.NoScroll : Math.Clamp(_offset() / _maximum() * 100, 0, 100);

        public double HorizontalViewSize => 100;

        public double VerticalViewSize => _maximum() <= 0 ? 100 : Math.Clamp(_viewport() / (_viewport() + _maximum()) * 100, 0, 100);

        public bool HorizontallyScrollable => false;

        public bool VerticallyScrollable => _maximum() > 0;

        public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
        {
            if (horizontalAmount != ScrollAmount.NoAmount)
            {
                throw new InvalidOperationException("The control does not scroll horizontally.");
            }

            double step = verticalAmount switch
            {
                ScrollAmount.LargeDecrement => -_viewport(),
                ScrollAmount.LargeIncrement => _viewport(),
                ScrollAmount.SmallDecrement => -24,
                ScrollAmount.SmallIncrement => 24,
                _ => 0,
            };
            _scroll(_offset() + step);
        }

        public void SetScrollPercent(double horizontalPercent, double verticalPercent)
        {
            if (horizontalPercent != ScrollPatternIdentifiers.NoScroll)
            {
                throw new InvalidOperationException("The control does not scroll horizontally.");
            }

            if (verticalPercent != ScrollPatternIdentifiers.NoScroll)
            {
                if (verticalPercent is < 0 or > 100)
                {
                    throw new ArgumentOutOfRangeException(nameof(verticalPercent));
                }

                _scroll(_maximum() * verticalPercent / 100);
            }
        }
    }
}

/// <summary>
/// A drawn part of a modern control as the peer tree sees it: what <see cref="ModernPartAutomationPeer"/> reports.
/// Bounds are in the owner control's coordinates. A pattern is supported when its callbacks are set.
/// </summary>
internal sealed record AutomationPart
{
    internal AutomationPart(object key, AutomationControlType controlType, string name)
    {
        Key = key;
        ControlType = controlType;
        Name = name ?? string.Empty;
    }

    /// <summary>Identifies the part across layouts (value equality).</summary>
    public object Key { get; }

    public AutomationControlType ControlType { get; }

    public string Name { get; }

    public string HelpText { get; init; }

    public string ItemStatus { get; init; }

    public string AutomationId { get; init; }

    public string AcceleratorKey { get; init; }

    /// <summary>The bounds in the owner's coordinates (Rect.Empty: none).</summary>
    public Rect Bounds { get; init; } = Rect.Empty;

    public bool Enabled { get; init; } = true;

    /// <summary>Activates the part: <see cref="IInvokeProvider"/>.</summary>
    public Action Invoke { get; init; }

    /// <summary>Whether the part is selected: <see cref="ISelectionItemProvider"/> (with <see cref="Select"/>).</summary>
    public Func<bool> IsSelected { get; init; }

    /// <summary>Selects (true) or unselects (false) the part.</summary>
    public Action<bool> Select { get; init; }

    /// <summary>Selects only this part (default: <see cref="Select"/> true).</summary>
    public Action SelectOnly { get; init; }

    /// <summary>The peer whose <see cref="ISelectionProvider"/> contains the part (default: the owner's peer).</summary>
    public AutomationPeer SelectionContainer { get; init; }

    /// <summary>The toggle state: <see cref="IToggleProvider"/> (with <see cref="Toggle"/>).</summary>
    public Func<ToggleState> ToggleState { get; init; }

    public Action Toggle { get; init; }

    /// <summary>The expand state (LeafNode: no pattern): <see cref="IExpandCollapseProvider"/> (with <see cref="SetExpanded"/>).</summary>
    public Func<ExpandCollapseState> ExpandState { get; init; }

    public Action<bool> SetExpanded { get; init; }

    /// <summary>A read-only value: <see cref="IValueProvider"/>.</summary>
    public string Value { get; init; }

    /// <summary>A read-only range value (minimum, maximum, value): <see cref="IRangeValueProvider"/>.</summary>
    public (double Minimum, double Maximum, double Value)? Range { get; init; }

    /// <summary>The cell position in a grid (row, column): <see cref="IGridItemProvider"/> (with <see cref="GridContainer"/>).</summary>
    public (int Row, int Column)? Cell { get; init; }

    public AutomationPeer GridContainer { get; init; }

    /// <summary>Moves the keyboard focus to the part (default: focuses the owner).</summary>
    public Action Focus { get; init; }

    public bool HasKeyboardFocus { get; init; }

    /// <summary>The child parts.</summary>
    public IReadOnlyList<AutomationPart> Children { get; init; }
}

/// <summary>
/// The peer of a part a modern control draws itself (a step, a card, a tree node, a list row, a painted button).
/// Its patterns follow the part: Invoke, SelectionItem, Toggle, ExpandCollapse, Value, RangeValue and GridItem.
/// </summary>
public sealed class ModernPartAutomationPeer : AutomationPeer, IInvokeProvider, ISelectionItemProvider, IToggleProvider, IExpandCollapseProvider, IValueProvider, IRangeValueProvider, IGridItemProvider
{
    private readonly ModernAutomationPeer _owner;
    private readonly ModernPartAutomationPeer _parentPart;
    private AutomationPart _part;
    private Dictionary<object, ModernPartAutomationPeer> _children = new();
    private bool _childrenBuilt;

    private ModernPartAutomationPeer(ModernAutomationPeer owner, ModernPartAutomationPeer parentPart, AutomationPart part)
    {
        _owner = owner;
        _parentPart = parentPart;
        _part = part;
    }

    /// <summary>The key of the part in its control.</summary>
    public object Key => _part.Key;

    /// <summary>The peer of the control that draws the part.</summary>
    public AutomationPeer OwnerPeer => _owner;

    internal AutomationPart Part => _part;

    internal static Dictionary<object, ModernPartAutomationPeer> Sync(ModernAutomationPeer owner, ModernPartAutomationPeer parent, Dictionary<object, ModernPartAutomationPeer> previous, IEnumerable<AutomationPart> parts, List<AutomationPeer> into)
    {
        var next = new Dictionary<object, ModernPartAutomationPeer>();
        if (parts is null)
        {
            return next;
        }

        foreach (AutomationPart part in parts)
        {
            if (part is null || next.ContainsKey(part.Key))
            {
                continue;
            }

            if (previous.TryGetValue(part.Key, out ModernPartAutomationPeer peer))
            {
                peer._part = part;
                if (peer._childrenBuilt)
                {
                    // The part's children were listed before: list them again from the new description.
                    peer.ResetChildrenCache();
                }
            }
            else
            {
                peer = new ModernPartAutomationPeer(owner, parent, part);
            }

            next[part.Key] = peer;
            into.Add(peer);
        }

        return next;
    }

    internal static ModernPartAutomationPeer Find(Dictionary<object, ModernPartAutomationPeer> parts, object key)
    {
        if (parts.TryGetValue(key, out ModernPartAutomationPeer peer))
        {
            return peer;
        }

        foreach (ModernPartAutomationPeer part in parts.Values)
        {
            if (part._part.Children is { Count: > 0 })
            {
                part.GetChildren();
                if (Find(part._children, key) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    public override object GetPattern(PatternInterface patternInterface)
    {
        AutomationPart p = _part;
        bool supported = patternInterface switch
        {
            PatternInterface.Invoke => p.Invoke is not null,
            PatternInterface.SelectionItem => p.IsSelected is not null,
            PatternInterface.Toggle => p.ToggleState is not null,
            PatternInterface.ExpandCollapse => p.ExpandState is not null && p.ExpandState() != ExpandCollapseState.LeafNode,
            PatternInterface.Value => p.Value is not null,
            PatternInterface.RangeValue => p.Range is not null,
            PatternInterface.GridItem => p.Cell is not null && p.GridContainer is not null,
            _ => false,
        };
        return supported ? this : null;
    }

    protected override string GetAcceleratorKeyCore() => _part.AcceleratorKey ?? string.Empty;

    protected override string GetAccessKeyCore() => string.Empty;

    protected override AutomationControlType GetAutomationControlTypeCore() => _part.ControlType;

    protected override string GetAutomationIdCore() => _part.AutomationId ?? string.Empty;

    protected override Rect GetBoundingRectangleCore() => _owner.ToScreen(_part.Bounds);

    protected override List<AutomationPeer> GetChildrenCore()
    {
        var children = new List<AutomationPeer>();
        _childrenBuilt = true;
        _children = Sync(_owner, this, _children, _part.Children, children);
        return children.Count > 0 ? children : null;
    }

    protected override string GetClassNameCore() => _owner.GetClassName() + "Part";

    protected override Point GetClickablePointCore()
    {
        Rect r = GetBoundingRectangleCore();
        return r.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
    }

    protected override string GetHelpTextCore() => _part.HelpText ?? string.Empty;

    protected override string GetItemStatusCore() => _part.ItemStatus ?? string.Empty;

    protected override string GetItemTypeCore() => string.Empty;

    protected override AutomationPeer GetLabeledByCore() => null;

    protected override string GetNameCore() => _part.Name;

    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

    protected override bool HasKeyboardFocusCore() => _part.HasKeyboardFocus;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    protected override bool IsEnabledCore() => _part.Enabled && _owner.IsEnabled();

    protected override bool IsKeyboardFocusableCore() => _part.Focus is not null;

    protected override bool IsOffscreenCore()
    {
        if (_owner.IsOffscreen())
        {
            return true;
        }

        return !_part.Bounds.IsEmpty && !_part.Bounds.IntersectsWith(_owner.VisibleArea);
    }

    protected override bool IsPasswordCore() => false;

    protected override bool IsRequiredForFormCore() => false;

    protected override void SetFocusCore()
    {
        if (_part.Focus is null)
        {
            throw new InvalidOperationException("The part cannot take the keyboard focus.");
        }

        _part.Focus();
    }

    private void EnsureEnabled()
    {
        if (!IsEnabled())
        {
            throw new ElementNotEnabledException();
        }
    }

    // IInvokeProvider

    void IInvokeProvider.Invoke()
    {
        EnsureEnabled();
        _part.Invoke();
    }

    // ISelectionItemProvider

    bool ISelectionItemProvider.IsSelected => _part.IsSelected?.Invoke() == true;

    IRawElementProviderSimple ISelectionItemProvider.SelectionContainer
        => ProviderFromPeer(_part.SelectionContainer ?? (AutomationPeer)_parentPart ?? _owner);

    void ISelectionItemProvider.Select()
    {
        EnsureEnabled();
        if (_part.SelectOnly is not null)
        {
            _part.SelectOnly();
        }
        else
        {
            _part.Select?.Invoke(true);
        }
    }

    void ISelectionItemProvider.AddToSelection()
    {
        EnsureEnabled();
        _part.Select?.Invoke(true);
    }

    void ISelectionItemProvider.RemoveFromSelection()
    {
        EnsureEnabled();
        _part.Select?.Invoke(false);
    }

    // IToggleProvider

    ToggleState IToggleProvider.ToggleState => _part.ToggleState?.Invoke() ?? ToggleState.Indeterminate;

    void IToggleProvider.Toggle()
    {
        EnsureEnabled();
        _part.Toggle?.Invoke();
    }

    // IExpandCollapseProvider

    ExpandCollapseState IExpandCollapseProvider.ExpandCollapseState => _part.ExpandState?.Invoke() ?? ExpandCollapseState.LeafNode;

    void IExpandCollapseProvider.Expand()
    {
        EnsureEnabled();
        _part.SetExpanded?.Invoke(true);
    }

    void IExpandCollapseProvider.Collapse()
    {
        EnsureEnabled();
        _part.SetExpanded?.Invoke(false);
    }

    // IValueProvider (read-only)

    string IValueProvider.Value => _part.Value ?? string.Empty;

    bool IValueProvider.IsReadOnly => true;

    void IValueProvider.SetValue(string value) => throw new InvalidOperationException("The value is read-only.");

    // IRangeValueProvider (read-only)

    double IRangeValueProvider.Value => _part.Range?.Value ?? 0;

    double IRangeValueProvider.Minimum => _part.Range?.Minimum ?? 0;

    double IRangeValueProvider.Maximum => _part.Range?.Maximum ?? 0;

    double IRangeValueProvider.SmallChange => 0;

    double IRangeValueProvider.LargeChange => 0;

    bool IRangeValueProvider.IsReadOnly => true;

    void IRangeValueProvider.SetValue(double value) => throw new InvalidOperationException("The value is read-only.");

    // IGridItemProvider

    int IGridItemProvider.Row => _part.Cell?.Row ?? 0;

    int IGridItemProvider.Column => _part.Cell?.Column ?? 0;

    int IGridItemProvider.RowSpan => 1;

    int IGridItemProvider.ColumnSpan => 1;

    IRawElementProviderSimple IGridItemProvider.ContainingGrid => ProviderFromPeer(_part.GridContainer);
}
