// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Base of the painted workflow controls (Stepper, Timeline, ApprovalTrail, ActionCard, ActionCardList, DropZone,
/// DiffViewer): a layout pass in content coordinates, interactive parts (hit testing, hot and pressed tracking, a
/// keyboard focus part with Tab/arrow navigation and Enter/Space activation, part tooltips), a vertical overlay scroll
/// bar for lists taller than the control, and hosted child elements (e.g. <c>TimelineItem.Content</c>). The web
/// widgets build one focusable widget per part; here the control is one tab stop whose Tab key first moves through
/// its parts. Parts are identified by keys (records, tuples) so the state survives a new layout.
/// </summary>
public abstract class WorkflowControl : ModernControl, WpfNt.Windows.Controls.IScrollAreaElement
{
    private const double LineStep = 24;
    internal const double ScrollBarWidth = 10;

    internal sealed class Part
    {
        public object Key { get; init; }

        /// <summary>The bounds in content coordinates (control coordinates plus the scroll offset).</summary>
        public Rect Bounds { get; set; }

        public Action Activate { get; init; }

        public bool Enabled { get; init; } = true;

        public bool Focusable { get; init; } = true;

        public string ToolTip { get; init; }

        /// <summary>The corner radius of the focus ring.</summary>
        public double Radius { get; init; } = 4;

        /// <summary>The cursor over the part (default: Hand when it can be activated).</summary>
        public Cursor Cursor { get; init; }
    }

    private readonly List<Part> _parts = new();
    private readonly List<UIElement> _hosted = new();
    private readonly List<UIElement> _fixed = new();
    private HostLayer _layer;
    private bool _layoutValid;
    private double _layoutWidth = -1;
    private double _contentHeight;
    private double _scroll;
    private bool _scrollVisible;
    private bool _inLayout;
    private bool _thumbHot;
    private double? _thumbDrag;
    private bool _focusCue;

    private protected WorkflowControl()
    {
    }

    static WorkflowControl()
    {
        FocusVisualStyleProperty.OverrideMetadata(typeof(WorkflowControl), new FrameworkPropertyMetadata(null));
        IsEnabledProperty.OverrideMetadata(typeof(WorkflowControl), new UIPropertyMetadata(OnViewPropertyChanged));
    }

    private static void OnViewPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((WorkflowControl)d).UpdateView();

    /// <summary>
    /// Registers a dependency property of a derived control whose changes re-lay out and re-render it
    /// (<paramref name="changed"/> runs after that).
    /// </summary>
    internal static DependencyProperty ViewProperty<TOwner>(string name, Type type, object defaultValue, PropertyChangedCallback changed = null, ValidateValueCallback validate = null, CoerceValueCallback coerce = null, bool twoWay = false)
        where TOwner : WorkflowControl
    {
        var options = FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;
        if (twoWay)
        {
            options |= FrameworkPropertyMetadataOptions.BindsTwoWayByDefault;
        }

        return DependencyProperty.Register(name, type, typeof(TOwner), new FrameworkPropertyMetadata(defaultValue, options, (d, e) =>
        {
            ((WorkflowControl)d).UpdateView();
            changed?.Invoke(d, e);
        }, coerce), validate);
    }

    /// <summary>A <see cref="ValidateValueCallback"/> accepting the defined values of an enum.</summary>
    internal static bool IsDefined<T>(object value) where T : struct, Enum => value is T t && Enum.IsDefined(t);

    /// <summary>Throws the Wisej <see cref="System.ComponentModel.InvalidEnumArgumentException"/> for an undefined enum value.</summary>
    internal static void CheckEnum<T>(T value, string name = "value") where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new System.ComponentModel.InvalidEnumArgumentException(name, Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture), typeof(T));
        }
    }

    /// <summary>A property callback that re-lays out the control (for dependency properties of derived controls).</summary>
    internal static readonly PropertyChangedCallback ViewChanged = OnViewPropertyChanged;

    // ---------------------------------------------------------------------------------------------------------
    // Layout contract
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The width the control measures to when its parent offers infinite width (the Wisej DefaultSize).</summary>
    internal virtual double DefaultWidth => 400;

    /// <summary>The height the control measures to when it has no content height (the Wisej DefaultSize).</summary>
    internal virtual double DefaultHeight => 0;

    /// <summary>Whether a vertical scroll bar appears when the content is taller than the control.</summary>
    internal virtual bool CanScroll => true;

    /// <summary>The space around the scroll bar inside the control (card-like controls keep it inside their border).</summary>
    internal virtual Thickness ScrollInset => default;

    /// <summary>Lays out the content in <paramref name="width"/> (adding the parts with <see cref="AddPart"/>); returns its height.</summary>
    internal abstract double LayoutContent(double width);

    /// <summary>Draws the content (content coordinates; the scroll offset and the clip are applied).</summary>
    internal abstract void RenderContent(DrawingContext dc);

    /// <summary>Draws below the scrolled content in control coordinates (backgrounds, card borders).</summary>
    internal virtual void RenderBackground(DrawingContext dc, Size size)
    {
    }

    /// <summary>Draws over the scrolled content in control coordinates (fixed headers, footers).</summary>
    internal virtual void RenderOverlay(DrawingContext dc, Size size)
    {
    }

    /// <summary>The area of the control the content scrolls in (control coordinates).</summary>
    internal virtual Rect ContentViewport(Size size) => new(0, 0, size.Width, size.Height);

    /// <summary>Positions the hosted elements (call <see cref="ArrangeHosted(UIElement, Rect)"/> for each).</summary>
    internal virtual void ArrangeHostedElements()
    {
    }

    // ---------------------------------------------------------------------------------------------------------
    // View state
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The Wisej "Update()" (send the state to the browser): lay out and re-render.</summary>
    internal void UpdateView()
    {
        _layoutValid = false;
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    /// <summary>Re-renders without a new layout (hover, focus).</summary>
    internal void Repaint() => InvalidateVisual();

    internal IReadOnlyList<Part> Parts => _parts;

    internal object PressedKey { get; private set; }

    internal object FocusKey { get; private set; }

    /// <summary>The vertical scroll offset.</summary>
    internal double ScrollValue => _scroll;

    internal bool ScrollBarVisible => _scrollVisible;

    internal double ContentHeight => _contentHeight;

    /// <summary>The visible height of the content.</summary>
    internal double Viewport => Math.Max(1, ContentViewport(RenderSize).Height);

    internal double MaxScroll => Math.Max(0, _contentHeight - Viewport);

    /// <summary>The width available to the content (the control width minus the scroll bar when it is shown).</summary>
    internal double LayoutWidth => _layoutWidth;

    internal Part AddPart(object key, Rect bounds, Action activate, bool enabled = true, bool focusable = true, string toolTip = null, double radius = 4, Cursor cursor = null)
    {
        var part = new Part
        {
            Key = key,
            Bounds = bounds,
            Activate = activate,
            Enabled = enabled,
            Focusable = focusable && enabled && activate is not null,
            ToolTip = toolTip,
            Radius = radius,
            Cursor = cursor,
        };
        _parts.Add(part);
        return part;
    }

    internal Part FindPart(object key) => key is null ? null : _parts.Find(p => p.Key.Equals(key));

    /// <summary>The topmost part at a point in control coordinates.</summary>
    internal Part PartAt(Point point)
    {
        EnsureLayout();
        if (!ContentViewport(RenderSize).Contains(point))
        {
            return null;
        }

        Point content = new(point.X, point.Y + _scroll);
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            if (_parts[i].Bounds.Contains(content))
            {
                return _parts[i];
            }
        }

        return null;
    }

    internal bool IsHot(object key) => key.Equals(HotPart) && IsEnabled && FindPart(key) is { Enabled: true, Activate: not null };

    internal bool IsPressed(object key) => key.Equals(PressedKey) && key.Equals(HotPart);

    /// <summary>Whether the part shows the keyboard focus cue.</summary>
    internal bool IsFocused(object key) => key.Equals(FocusKey) && IsKeyboardFocused && IsEnabled && _focusCue;

    /// <summary>The bounds of a part in control coordinates (tests, hosted elements), or Rect.Empty.</summary>
    internal Rect GetPartBounds(object key)
    {
        EnsureLayout();
        if (FindPart(key) is not { } part)
        {
            return Rect.Empty;
        }

        Rect r = part.Bounds;
        r.Offset(0, -_scroll);
        return r;
    }

    /// <summary>Converts content coordinates to control coordinates.</summary>
    internal Rect ToControl(Rect content)
    {
        if (content.IsEmpty)
        {
            return content;
        }

        content.Offset(0, -_scroll);
        return content;
    }

    internal void SetFocusPart(object key)
    {
        if (Equals(FocusKey, key))
        {
            return;
        }

        FocusKey = key;
        Repaint();
        if (FindPart(key) is { } part)
        {
            EnsureVisible(part.Bounds);
            OnFocusPartChanged(part);
        }
    }

    /// <summary>Called when the keyboard focus part changes.</summary>
    internal virtual void OnFocusPartChanged(Part part)
    {
    }

    internal void EnsureLayout()
    {
        double width = RenderSize.Width;
        if (width <= 0)
        {
            width = double.IsNaN(Width) ? DefaultWidth : Width;
        }

        EnsureLayout(width);
    }

    private void EnsureLayout(double width)
    {
        if ((_layoutValid && Math.Abs(width - _layoutWidth - (_scrollVisible ? ScrollBarWidth + ScrollInset.Right : 0)) < 0.01) || _inLayout)
        {
            return;
        }

        _inLayout = true;
        try
        {
            double viewport = RenderSize.Height > 0 ? ContentViewport(RenderSize).Height : double.PositiveInfinity;
            bool scroll = _scrollVisible;
            double height = Layout(width, scroll);
            bool needed = CanScroll && height > viewport + 0.5 && width > ScrollBarWidth * 3;
            if (needed != scroll)
            {
                scroll = needed;
                height = Layout(width, scroll);
            }

            _scrollVisible = scroll;
            _contentHeight = height;
            _scroll = Math.Clamp(ScrollAfterLayout(_scroll, MaxScroll), 0, MaxScroll);
            _layoutValid = true;
        }
        finally
        {
            _inLayout = false;
        }
    }

    private double Layout(double width, bool scroll)
    {
        _parts.Clear();
        _layoutWidth = Math.Max(0, width - (scroll ? ScrollBarWidth + ScrollInset.Right : 0));
        double height = LayoutContent(_layoutWidth);
        if (HotPart is not null && FindPart(HotPart) is null)
        {
            SetHotPart(null);
        }

        if (PressedKey is not null && FindPart(PressedKey) is null)
        {
            PressedKey = null;
        }

        if (FocusKey is not null && FindPart(FocusKey) is not { Focusable: true })
        {
            FocusKey = null;
        }

        return height;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Scrolling
    // ---------------------------------------------------------------------------------------------------------

    private bool CanScrollBy(double delta)
    {
        EnsureLayout();
        return _scrollVisible && delta != 0 && (delta > 0 ? _scroll < MaxScroll - 0.01 : _scroll > 0.01);
    }

    // Scroll chaining (WpfNt.Windows.Controls.ScrollChaining): a finger pans the content, and a pan or a wheel notch it
    // cannot use goes on to the scrollable element around it.
    bool WpfNt.Windows.Controls.IScrollChainElement.CanScroll(Orientation axis, double delta, Point position) =>
        axis == Orientation.Vertical && CanScrollBy(delta);

    double WpfNt.Windows.Controls.IScrollChainElement.ScrollBy(Orientation axis, double delta, Point position)
    {
        if (axis != Orientation.Vertical || !CanScrollBy(delta))
        {
            return delta;
        }

        double before = _scroll;
        SetScroll(_scroll + delta);
        double used = _scroll - before;
        return Math.Abs(delta - used) < 1e-9 ? 0 : delta - used;
    }

    /// <summary>What the page of the remote backend moves before the server answers.</summary>
    void WpfNt.Windows.Controls.IScrollAreaElement.GetScrollAreas(IList<WpfNt.Windows.Controls.ScrollArea> areas)
    {
        EnsureLayout();
        if (_scrollVisible)
        {
            areas.Add(new WpfNt.Windows.Controls.ScrollArea
            {
                Key = this,
                Bounds = ContentViewport(RenderSize),
                Position = new Point(0, _scroll),
                Maximum = new Point(0, MaxScroll),
                Wheel = LineStep * 2,
                Thumbs = [ThumbRect()],
                Bars = [DragParts()],
            });
        }
    }

    internal void SetScroll(double value)
    {
        EnsureLayout();
        value = Math.Clamp(value, 0, MaxScroll);
        if (Math.Abs(value - _scroll) < 0.01)
        {
            return;
        }

        _scroll = value;
        OnScrollChanged();
        InvalidateArrange();
        InvalidateVisual();
    }

    /// <summary>
    /// The scroll offset after a layout: the content can have changed above the viewport, or grown at the end a control
    /// follows (<see cref="MaxScroll"/> is <paramref name="maximum"/>). The default keeps it.
    /// </summary>
    internal virtual double ScrollAfterLayout(double offset, double maximum) => offset;

    /// <summary>Called after the scroll offset changed.</summary>
    internal virtual void OnScrollChanged()
    {
    }

    /// <summary>Scrolls the content rectangle (content coordinates) into view.</summary>
    internal void EnsureVisible(Rect content)
    {
        if (!_scrollVisible || content.IsEmpty)
        {
            return;
        }

        if (content.Top < _scroll)
        {
            SetScroll(content.Top - 4);
        }
        else if (content.Bottom > _scroll + Viewport)
        {
            SetScroll(content.Bottom - Viewport + 4);
        }
    }

    private Rect TrackRect()
    {
        Rect view = ContentViewport(RenderSize);
        Thickness inset = ScrollInset;
        return new Rect(view.Right - ScrollBarWidth - inset.Right, view.Top + inset.Top, ScrollBarWidth, Math.Max(0, view.Height - inset.Top - inset.Bottom));
    }

    private (bool Vertical, Rect Track, Rect Thumb) DragParts()
    {
        Rect track = TrackRect();
        Rect thumb = ThumbRect();
        return (true, new Rect(thumb.X, track.Y, thumb.Width, track.Height), thumb);
    }

    private Rect ThumbRect()
    {
        Rect track = TrackRect();
        double ratio = Viewport / Math.Max(Viewport, _contentHeight);
        double h = Math.Max(24, track.Height * ratio);
        double y = track.Top + ((track.Height - h) * (MaxScroll <= 0 ? 0 : _scroll / MaxScroll));
        return new Rect(track.X + 2, y, track.Width - 4, h);
    }

    // ---------------------------------------------------------------------------------------------------------
    // UI Automation (WorkflowControlAutomationPeer)
    // ---------------------------------------------------------------------------------------------------------

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.WorkflowControlAutomationPeer(this);

    /// <summary>The automation control type of the control.</summary>
    internal virtual System.Windows.Automation.Peers.AutomationControlType AutomationControlType => System.Windows.Automation.Peers.AutomationControlType.Group;

    /// <summary>The automation name when AutomationProperties.Name is not set.</summary>
    internal virtual string AutomationName => null;

    internal virtual string AutomationHelpText => null;

    /// <summary>Whether the hosted elements come before the parts in the automation tree.</summary>
    internal virtual bool AutomationElementsFirst => false;

    /// <summary>Selection over the parts (Selection pattern), or null.</summary>
    internal virtual (bool Multiple, bool Required)? AutomationSelection => null;

    /// <summary>
    /// Describes a part for automation (null: not exposed). The default is a button named by its tooltip or key that
    /// activates the part; <paramref name="bounds"/> are in control coordinates.
    /// </summary>
    internal virtual System.Windows.Automation.Peers.AutomationPart DescribePart(Part part, Rect bounds, System.Windows.Automation.Peers.AutomationPeer peer)
        => DefaultPart(part, bounds, System.Windows.Automation.Peers.AutomationControlType.Button, part.ToolTip ?? Convert.ToString(part.Key, Globalization.CultureInfo.CurrentCulture));

    /// <summary>A part description with the common state: bounds, enabled, Invoke (activation) and keyboard focus.</summary>
    internal System.Windows.Automation.Peers.AutomationPart DefaultPart(Part part, Rect bounds, System.Windows.Automation.Peers.AutomationControlType type, string name)
    {
        object key = part.Key;
        return new System.Windows.Automation.Peers.AutomationPart(key, type, name)
        {
            Bounds = bounds,
            Enabled = part.Enabled,
            Invoke = part.Activate is { } activate && part.Enabled ? activate : null,
            Focus = part.Focusable ? () =>
            {
                Focus();
                SetFocusPart(key);
            } : null,
            HasKeyboardFocus = IsKeyboardFocused && key.Equals(FocusKey),
        };
    }

    /// <summary>The parts exposed to automation, in layout order (the default describes every part).</summary>
    internal virtual IEnumerable<System.Windows.Automation.Peers.AutomationPart> GetAutomationParts(System.Windows.Automation.Peers.AutomationPeer peer)
    {
        EnsureLayout();
        var parts = new List<System.Windows.Automation.Peers.AutomationPart>();
        foreach (Part part in _parts)
        {
            if (DescribePart(part, ToControl(part.Bounds), peer) is { } info)
            {
                parts.Add(info);
            }
        }

        return parts;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Hosted elements
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds an element as a child of the control (positioned by <see cref="ArrangeHostedElements"/>). Elements of the
    /// scrolled content (<paramref name="scrolls"/>) are children of an internal layer clipped to the
    /// <see cref="ContentViewport"/>; fixed elements (in a header or footer) are direct children and are not clipped.
    /// The control's own drawing is never clipped by the viewport (a layout clip on the control would clip its fixed
    /// header and footer too).
    /// </summary>
    internal void Host(UIElement element, bool scrolls = true)
    {
        if (element is null || _hosted.Contains(element))
        {
            return;
        }

        if (ParentOf(element) is WorkflowControl other)
        {
            other.Unhost(element);
        }

        _hosted.Add(element);
        AddLogicalChild(element);
        if (scrolls)
        {
            if (_layer is null)
            {
                _layer = new HostLayer(this);
                AddVisualChild(_layer);
            }

            _layer.Add(element);
        }
        else
        {
            _fixed.Add(element);
            AddVisualChild(element);
        }

        InvalidateMeasure();
    }

    internal void Unhost(UIElement element)
    {
        if (element is not null && _hosted.Remove(element))
        {
            if (_fixed.Remove(element))
            {
                RemoveVisualChild(element);
            }
            else
            {
                _layer?.Remove(element);
            }

            RemoveLogicalChild(element);
            InvalidateMeasure();
        }
    }

    internal IReadOnlyList<UIElement> Hosted => _hosted;

    /// <summary>
    /// The element's parent as the control sees it: the logical parent, else the visual parent, where the internal
    /// layer of the scrolled elements stands for its control.
    /// </summary>
    internal static DependencyObject ParentOf(UIElement element)
    {
        if (element is null)
        {
            return null;
        }

        DependencyObject parent = (element as FrameworkElement)?.Parent ?? VisualTreeHelper.GetParent(element);
        return parent is HostLayer layer ? layer.Owner : parent;
    }

    /// <summary>Arranges a hosted element at content coordinates (the scroll offset is applied).</summary>
    internal void ArrangeHosted(UIElement element, Rect content)
    {
        content.Offset(0, -_scroll);
        element.Arrange(content);
    }

    protected override int VisualChildrenCount => (_layer is null ? 0 : 1) + _fixed.Count;

    protected override Visual GetVisualChild(int index)
    {
        if (_layer is not null)
        {
            if (index == 0)
            {
                return _layer;
            }

            index--;
        }

        return _fixed[index];
    }

    protected internal override Collections.IEnumerator LogicalChildren => _hosted.GetEnumerator();

    /// <summary>
    /// The visual parent of the scrolled hosted elements: covers the control and clips them to the viewport. The
    /// control measures and arranges the elements itself (<see cref="ArrangeHosted(UIElement, Rect)"/>).
    /// </summary>
    private sealed class HostLayer : FrameworkElement
    {
        private readonly List<UIElement> _children = new();

        internal HostLayer(WorkflowControl owner) => Owner = owner;

        internal WorkflowControl Owner { get; }

        internal Rect? ViewportClip { get; set; }

        internal void Add(UIElement element)
        {
            _children.Add(element);
            AddVisualChild(element);
        }

        internal void Remove(UIElement element)
        {
            if (_children.Remove(element))
            {
                RemoveVisualChild(element);
            }
        }

        protected override int VisualChildrenCount => _children.Count;

        protected override Visual GetVisualChild(int index) => _children[index];

        protected override Size MeasureOverride(Size availableSize) => default;

        protected override Size ArrangeOverride(Size finalSize) => finalSize;

        // A hosted element's new desired size re-lays out the control (which measures the elements).
        protected override void OnChildDesiredSizeChanged(UIElement child) => Owner.InvalidateMeasure();

        protected override Geometry GetLayoutClip(Size layoutSlotSize)
        {
            if (ViewportClip is not { } clip)
            {
                return null;
            }

            var geometry = new RectangleGeometry(clip);
            geometry.Freeze();
            return geometry;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Layout and rendering
    // ---------------------------------------------------------------------------------------------------------

    protected override Size MeasureOverride(Size constraint)
    {
        double width = double.IsInfinity(constraint.Width) ? DefaultWidth : constraint.Width;
        double contentWidth = Math.Max(0, width - (_scrollVisible ? ScrollBarWidth + ScrollInset.Right : 0));
        _layer?.Measure(constraint);
        foreach (UIElement element in _hosted)
        {
            element.Measure(HostedMeasureSize(element, contentWidth));
        }

        _layoutValid = false;
        bool scroll = _scrollVisible;
        double height = Layout(width, scroll);
        // The viewport's chrome (card borders, fixed headers) adds to the content height.
        double chrome = 1000 - ContentViewport(new Size(width, 1000)).Height;
        double desired = Math.Max(height + chrome, DefaultHeight);
        _layoutValid = false;
        return new Size(Math.Min(width, DefaultWidth), double.IsInfinity(constraint.Height) ? desired : Math.Min(desired, constraint.Height));
    }

    /// <summary>The size a hosted element is measured with (default: unconstrained).</summary>
    internal virtual Size HostedMeasureSize(UIElement element, double contentWidth) => new(double.PositiveInfinity, double.PositiveInfinity);

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        _layoutValid = _layoutValid && Math.Abs(arrangeBounds.Width - RenderSize.Width) < 0.01 && Math.Abs(arrangeBounds.Height - RenderSize.Height) < 0.01;
        EnsureLayoutFor(arrangeBounds);
        if (_layer is not null)
        {
            // Scrolled hosted elements never draw outside the viewport.
            _layer.ViewportClip = CanScroll ? ContentViewport(arrangeBounds) : null;
            _layer.InvalidateArrange();
            _layer.Arrange(new Rect(arrangeBounds));
        }

        ArrangeHostedElements();
        return arrangeBounds;
    }

    private void EnsureLayoutFor(Size size)
    {
        // RenderSize is set after ArrangeOverride returns: lay out for the arranged size now.
        double viewport = ContentViewport(size).Height;
        if (_layoutValid && Math.Abs(size.Width - _layoutWidth - (_scrollVisible ? ScrollBarWidth + ScrollInset.Right : 0)) < 0.01)
        {
            return;
        }

        bool scroll = _scrollVisible;
        double height = Layout(size.Width, scroll);
        bool needed = CanScroll && height > viewport + 0.5 && size.Width > ScrollBarWidth * 3;
        if (needed != scroll)
        {
            scroll = needed;
            height = Layout(size.Width, scroll);
        }

        _scrollVisible = scroll;
        _contentHeight = height;
        double maximum = Math.Max(0, height - Math.Max(1, viewport));
        _scroll = Math.Clamp(ScrollAfterLayout(_scroll, maximum), 0, maximum);
        _layoutValid = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        Size size = RenderSize;
        EnsureLayoutFor(size);
        // Hit testing on the whole control (empty areas included: wheel, clicks that focus).
        dc.DrawRectangle(Background ?? Brushes.Transparent, null, new Rect(size));
        RenderBackground(dc, size);
        Rect view = ContentViewport(size);
        dc.PushClip(new RectangleGeometry(view));
        dc.PushTransform(new TranslateTransform(0, -_scroll));
        RenderContent(dc);
        dc.Pop();
        dc.Pop();
        RenderOverlay(dc, size);
        if (_scrollVisible)
        {
            Rect thumb = ThumbRect();
            Color color = ThemeColor("Workflow.ScrollThumb", "#9AA4B6", "#5B6378");
            WorkflowDraw.Fill(dc, WorkflowDraw.Alpha(color, _thumbHot || _thumbDrag is not null ? 0.9 : 0.6), thumb, thumb.Width / 2);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Input
    // ---------------------------------------------------------------------------------------------------------

    protected override object HitTestPart(Point point)
    {
        Part part = PartAt(point);
        return part is { Enabled: true } && (part.Activate is not null || part.ToolTip is not null || part.Cursor is not null) ? part.Key : null;
    }

    protected override object GetPartToolTip(object part) => FindPart(part)?.ToolTip;

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
        Part part = FindPart(newPart);
        Cursor = part?.Cursor ?? (part is { Enabled: true, Activate: not null } && IsEnabled ? Cursors.Hand : null);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point p = e.GetPosition(this);
        if (_thumbDrag is double grab)
        {
            Rect track = TrackRect();
            Rect thumb = ThumbRect();
            double range = track.Height - thumb.Height;
            if (range > 0)
            {
                SetScroll((p.Y - grab - track.Top) / range * MaxScroll);
            }

            e.Handled = true;
            return;
        }

        bool thumbHot = _scrollVisible && TrackRect().Contains(p);
        if (thumbHot != _thumbHot)
        {
            _thumbHot = thumbHot;
            InvalidateVisual();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_thumbHot)
        {
            _thumbHot = false;
            InvalidateVisual();
        }

        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled)
        {
            return;
        }

        EnsureLayout();
        Point p = e.GetPosition(this);
        if (_scrollVisible && TrackRect().Contains(p))
        {
            Rect thumb = ThumbRect();
            if (thumb.Contains(new Point(thumb.X + 1, p.Y)))
            {
                _thumbDrag = p.Y - thumb.Top;
            }
            else
            {
                SetScroll(_scroll + (p.Y < thumb.Top ? -Viewport : Viewport));
            }

            if (_thumbDrag is not null)
            {
                CaptureMouse();
            }

            e.Handled = true;
            return;
        }

        Part hit = PartAt(p);
        _focusCue = false;
        if (hit is { Enabled: true, Activate: not null } && IsEnabled)
        {
            PressedKey = hit.Key;
            SetHotPart(hit.Key);
            if (hit.Focusable)
            {
                FocusKey = hit.Key;
            }

            if (Focusable)
            {
                Focus();
            }

            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }
        else if (OnContentMouseDown(p, e))
        {
            e.Handled = true;
        }
    }

    /// <summary>A left button press on no part (e.g. a card body). Returns whether it was handled.</summary>
    internal virtual bool OnContentMouseDown(Point point, MouseButtonEventArgs e) => false;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_thumbDrag is not null)
        {
            _thumbDrag = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (PressedKey is null)
        {
            return;
        }

        object pressed = PressedKey;
        PressedKey = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        Part hit = PartAt(e.GetPosition(this));
        e.Handled = true;
        if (hit is not null && hit.Key.Equals(pressed) && hit.Enabled && IsEnabled)
        {
            hit.Activate?.Invoke();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _thumbDrag = null;
        if (PressedKey is not null)
        {
            PressedKey = null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_scrollVisible && e.Delta != 0 && !e.Handled
            && !WpfNt.Windows.Controls.ScrollChaining.ShouldPassWheel(this, e, CanScrollBy(-e.Delta)))
        {
            // A notch the control cannot use (at its end) goes to the scrollable element around it (scroll chaining).
            SetScroll(_scroll - (e.Delta / 120.0 * LineStep * 2));
            WpfNt.Windows.Controls.ScrollChaining.OnWheelScrolled(this, e);
            e.Handled = true;
        }

        base.OnMouseWheel(e);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus != this)
        {
            return;
        }

        EnsureLayout();
        if (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            _focusCue = true;
        }

        if (FindPart(FocusKey) is not { Focusable: true })
        {
            List<Part> parts = FocusableParts();
            bool backward = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            SetFocusPart(parts.Count == 0 ? null : backward ? parts[^1].Key : parts[0].Key);
        }

        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.OriginalSource != this)
        {
            return;
        }

        EnsureLayout();
        if (OnPartsKeyDown(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers))
        {
            _focusCue = true;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    private List<Part> FocusableParts() => _parts.FindAll(p => p.Focusable);

    /// <summary>Tab/Shift+Tab move through the parts; Enter/Space activate the focus part; arrows move it.</summary>
    internal virtual bool OnPartsKeyDown(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return false;
        }

        switch (key)
        {
            case Key.Tab:
                if (!_focusCue && FindPart(FocusKey) is { Focusable: true })
                {
                    // The first Tab after a click shows the cue on the current part.
                    _focusCue = true;
                    return true;
                }

                return MoveFocus((modifiers & ModifierKeys.Shift) == 0 ? 1 : -1);
            case Key.Enter:
            case Key.Space:
                if (FindPart(FocusKey) is { Enabled: true, Activate: { } activate } && IsEnabled)
                {
                    activate();
                    return true;
                }

                return false;
            case Key.Left:
            case Key.Up:
                return MoveFocus(-1);
            case Key.Right:
            case Key.Down:
                return MoveFocus(1);
            case Key.Home:
                return MoveTo(FocusableParts().FirstOrDefault());
            case Key.End:
                return MoveTo(FocusableParts().LastOrDefault());
        }

        return false;
    }

    internal bool MoveFocus(int direction)
    {
        List<Part> parts = FocusableParts();
        if (parts.Count == 0)
        {
            return false;
        }

        int index = parts.FindIndex(p => p.Key.Equals(FocusKey));
        int next = index < 0 ? (direction > 0 ? 0 : parts.Count - 1) : index + direction;
        if (next < 0 || next >= parts.Count)
        {
            return false;
        }

        return MoveTo(parts[next]);
    }

    private bool MoveTo(Part part)
    {
        if (part is null)
        {
            return false;
        }

        _focusCue = true;
        SetFocusPart(part.Key);
        return true;
    }
}
