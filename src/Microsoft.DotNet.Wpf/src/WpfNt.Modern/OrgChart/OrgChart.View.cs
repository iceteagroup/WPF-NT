// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

// Rendering and interaction of OrgChart (the wisej.web.OrgChart.js widget and its mixin): the tidy tree layout of the
// web widget (top-down or left-right), node cards with tone avatars, connectors and "− N reports" expand buttons drawn
// in OnRender; scrolling, panning by dragging the background, Ctrl+wheel zoom, drag and drop reparenting and tree
// keyboard navigation. Only the visible cards are drawn.
public partial class OrgChart : WpfNt.Windows.Controls.IScrollAreaElement
{
    private const double NodeWidth = 184;
    private const double NodeHeight = 64;
    private const double ExpandHeight = 24;
    private const double SiblingGap = 24;
    private const double LevelGap = 42;
    private const double ChartMargin = 24;
    private const double DetailSize = 11;

    private sealed class Box
    {
        public OrgNode Node;
        public Box Parent;
        public readonly List<Box> Children = new();
        public int Depth;
        public int ChildCount;
        public bool Expanded;
        public double Width = NodeWidth;
        public double Height = NodeHeight;
        public double Span;
        public double X;
        public double Y;

        public Rect Bounds => new(X, Y, Width, Height);

        public Rect ExpandBounds => new(X, Y + Height + 2, Width, ExpandHeight);
    }

    private sealed class DragState
    {
        public Box Box;
        public Point Origin;
        public Point Location;
        public Point Offset;
        public bool Active;
        public Box Target;
        public bool Pan;
        public Point PanStart;
    }

    private readonly List<Box> _boxes = new();
    private readonly Dictionary<OrgNode, Box> _boxByNode = new();
    private bool _layoutValid;
    private Size _contentSize;
    private double _zoom = 1;
    private PlanningScrollBar _hScroll;
    private PlanningScrollBar _vScroll;
    private PlanningScrollBar _scrollTracking;
    private OrgNode _selected;
    private OrgNode _focus;
    private bool _focusOnExpand;
    private OrgNode _hoverNode;
    private OrgNode _hoverExpand;
    private OrgNode _pressedExpand;
    private DragState _drag;

    private void InitializeView()
    {
        _hScroll = new PlanningScrollBar(this, vertical: false);
        _vScroll = new PlanningScrollBar(this, vertical: true);
        _hScroll.ValueChanged += InvalidateArrange;
        _vScroll.ValueChanged += InvalidateArrange;
        IsEnabledChanged += OnEnabledChanged;
    }

    private void InvalidateLayout()
    {
        _layoutValid = false;
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    #region Colors

    private Color TextColor => ThemeColor("OrgChart.Text", "#14213A", "#E6E9F2");
    private Color MutedColor => ThemeColor("OrgChart.Muted", "#8491A8", "#8B95AB");
    private Color BorderColor => ThemeColor("OrgChart.Border", "#DFE4EF", "#363D50");
    private Color PrimaryColor => ThemeColor("OrgChart.Primary", "#4F46E5", "#8B85FF");
    private Color NodeColor => ThemeColor("OrgChart.Background", "#FFFFFF", "#1E2433");
    private Color ConnectorColor => ThemeColor("OrgChart.Connector", "#DCE2ED", "#3A4256");
    private Color DropColor => ThemeColor("OrgChart.Drop", "#EEF0FF", "#2B2A52");

    private (Color Back, Color Text) AvatarColors(MeterTone tone) => tone switch
    {
        MeterTone.Neutral => (ThemeColor("OrgChart.Avatar.Neutral", "#EDF0F5", "#2C3345"), ThemeColor("OrgChart.Avatar.Neutral.Text", "#64748B", "#A3ACBF")),
        MeterTone.Success => (ThemeColor("OrgChart.Avatar.Success", "#D9F2E6", "#173D2C"), ThemeColor("OrgChart.Avatar.Success.Text", "#00945B", "#2BC47E")),
        MeterTone.Warning => (ThemeColor("OrgChart.Avatar.Warning", "#FFE8D1", "#4A3420"), ThemeColor("OrgChart.Avatar.Warning.Text", "#BD6200", "#F7A04B")),
        MeterTone.Danger => (ThemeColor("OrgChart.Avatar.Danger", "#FFE4E8", "#4A2328"), ThemeColor("OrgChart.Avatar.Danger.Text", "#D62040", "#F2606B")),
        _ => (ThemeColor("OrgChart.Avatar.Primary", "#E1E5FF", "#2E2C5C"), PrimaryColor),
    };

    #endregion

    #region Layout

    private bool Horizontal => ChartLayout == OrgChartLayout.LeftRight;

    private void EnsureLayout()
    {
        if (!_layoutValid)
        {
            LayoutNodes();
            ArrangeScrollBars(RenderSize);
        }
    }

    /// <summary>The _layoutNodes of the web widget: subtree spans, level offsets, centered parents.</summary>
    private void LayoutNodes()
    {
        _layoutValid = true;
        _boxes.Clear();
        _boxByNode.Clear();
        Dictionary<string, Box> byId = new(StringComparer.Ordinal);
        Dictionary<string, int> childCounts = new(StringComparer.Ordinal);
        foreach (OrgNode node in Nodes)
        {
            if (!string.IsNullOrEmpty(node.ParentId))
            {
                childCounts[node.ParentId] = childCounts.TryGetValue(node.ParentId, out int count) ? count + 1 : 1;
            }
        }

        foreach (OrgNode node in Nodes.Where(IsNodeVisible))
        {
            Box box = new() { Node = node, Expanded = IsExpanded(node), ChildCount = childCounts.TryGetValue(node.Id, out int count) ? count : 0 };
            if (templates.TryGetValue(node, out FrameworkElement template))
            {
                template.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                box.Width = Math.Max(80, template.DesiredSize.Width + 24);
                box.Height = Math.Max(40, template.DesiredSize.Height + 20);
            }

            byId[node.Id] = box;
            _boxByNode[node] = box;
        }

        List<Box> roots = new();
        foreach (Box box in byId.Values)
        {
            if (byId.TryGetValue(box.Node.ParentId, out Box parent) && parent != box)
            {
                box.Parent = parent;
                parent.Children.Add(box);
            }
            else
            {
                roots.Add(box);
            }
        }

        bool horizontal = Horizontal;
        List<double> levels = new();
        double Cross(Box b) => horizontal ? b.Height + (b.ChildCount > 0 ? 28 : 0) : b.Width;
        double Major(Box b) => horizontal ? b.Width : b.Height + (b.ChildCount > 0 ? 28 : 0);
        double Measure(Box box, int depth)
        {
            box.Depth = depth;
            _boxes.Add(box);
            while (levels.Count <= depth)
            {
                levels.Add(0);
            }

            levels[depth] = Math.Max(levels[depth], Major(box));
            double size = 0;
            for (int i = 0; i < box.Children.Count; i++)
            {
                size += Measure(box.Children[i], depth + 1) + (i > 0 ? SiblingGap : 0);
            }

            return box.Span = Math.Max(Cross(box), size);
        }

        foreach (Box root in roots)
        {
            Measure(root, 0);
        }

        double[] offsets = new double[levels.Count];
        double major = ChartMargin;
        for (int i = 0; i < levels.Count; i++)
        {
            offsets[i] = major;
            major += levels[i] + LevelGap;
        }

        void Place(Box box, double cross)
        {
            double breadth = Cross(box);
            box.X = Math.Round(horizontal ? offsets[box.Depth] : cross + ((box.Span - breadth) / 2));
            box.Y = Math.Round(horizontal ? cross + ((box.Span - breadth) / 2) : offsets[box.Depth]);
            double childrenSpan = box.Children.Sum(c => c.Span) + (Math.Max(0, box.Children.Count - 1) * SiblingGap);
            double start = cross + ((box.Span - childrenSpan) / 2);
            foreach (Box child in box.Children)
            {
                Place(child, start);
                start += child.Span + SiblingGap;
            }
        }

        double position = ChartMargin;
        foreach (Box root in roots)
        {
            Place(root, position);
            position += root.Span + SiblingGap;
        }

        _contentSize = horizontal ? new Size(Math.Max(48, major - 18), position) : new Size(position, Math.Max(48, major - 18));
        if (_selected is not null && !_boxByNode.ContainsKey(_selected))
        {
            _selected = null;
        }

        if (_focus is not null && !_boxByNode.ContainsKey(_focus))
        {
            _focus = null;
        }
    }

    private void ArrangeScrollBars(Size size)
    {
        double t = PlanningScrollBar.Thickness;
        double width = Math.Ceiling(_contentSize.Width * _zoom), height = Math.Ceiling(_contentSize.Height * _zoom);
        bool h = width > size.Width, v = height > size.Height;
        _hScroll.SetRange(h ? width : 0, size.Width);
        _vScroll.SetRange(v ? height : 0, size.Height);
        _hScroll.Bounds = h ? new Rect(0, size.Height - t, Math.Max(0, size.Width - (v ? t : 0)), t) : Rect.Empty;
        _vScroll.Bounds = v ? new Rect(size.Width - t, 0, t, Math.Max(0, size.Height - (h ? t : 0))) : Rect.Empty;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        EnsureLayout();
        foreach (FrameworkElement template in templates.Values)
        {
            template.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        double w = double.IsInfinity(constraint.Width) ? _contentSize.Width : Math.Min(constraint.Width, _contentSize.Width);
        double h = double.IsInfinity(constraint.Height) ? _contentSize.Height : Math.Min(constraint.Height, _contentSize.Height);
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        EnsureLayout();
        ArrangeScrollBars(arrangeBounds);
        foreach ((OrgNode node, FrameworkElement template) in templates)
        {
            if (_boxByNode.TryGetValue(node, out Box box))
            {
                Rect r = ToClient(box.Bounds);
                template.RenderTransform = _zoom == 1 ? Transform.Identity : new ScaleTransform(_zoom, _zoom);
                template.Arrange(new Rect(new Point(Math.Round(r.X + (12 * _zoom)), Math.Round(r.Y + (10 * _zoom))), template.DesiredSize));
                template.Visibility = _drag is { Active: true } && _drag.Box == box ? Visibility.Hidden : Visibility.Visible;
            }
            else
            {
                template.Arrange(new Rect(0, 0, 0, 0));
            }
        }

        return arrangeBounds;
    }

    protected override int VisualChildrenCount => base.VisualChildrenCount + templates.Count;

    protected override Visual GetVisualChild(int index)
    {
        int count = base.VisualChildrenCount;
        return index < count ? base.GetVisualChild(index) : templates.Values.ElementAt(index - count);
    }

    private Point ToClient(Point content) => new((content.X * _zoom) - _hScroll.Value, (content.Y * _zoom) - _vScroll.Value);

    private Rect ToClient(Rect content) => new(ToClient(content.TopLeft), new Size(content.Width * _zoom, content.Height * _zoom));

    private Point ToContent(Point client) => new((client.X + _hScroll.Value) / _zoom, (client.Y + _vScroll.Value) / _zoom);

    private Box BoxAt(Point client, out bool expand)
    {
        Point p = ToContent(client);
        expand = false;
        for (int i = _boxes.Count - 1; i >= 0; i--)
        {
            Box box = _boxes[i];
            if (box.Bounds.Contains(p))
            {
                return box;
            }

            if (box.ChildCount > 0 && box.ExpandBounds.Contains(p))
            {
                expand = true;
                return box;
            }
        }

        return null;
    }

    /// <summary>The bounds of a node card in control coordinates (tests); empty when the node is hidden.</summary>
    internal Rect GetNodeBounds(OrgNode node)
    {
        EnsureLayout();
        return _boxByNode.TryGetValue(node, out Box box) ? ToClient(box.Bounds) : Rect.Empty;
    }

    /// <summary>The bounds of the expand button of a node in control coordinates (tests).</summary>
    internal Rect GetExpandBounds(OrgNode node)
    {
        EnsureLayout();
        return _boxByNode.TryGetValue(node, out Box box) && box.ChildCount > 0 ? ToClient(box.ExpandBounds) : Rect.Empty;
    }

    /// <summary>The zoom factor (Ctrl+wheel, Ctrl+plus/minus/0).</summary>
    internal double ZoomFactor => _zoom;

    /// <summary>The scroll offsets (tests).</summary>
    internal Point ScrollOffset => new(_hScroll.Value, _vScroll.Value);

    private void SetZoom(double zoom, Point anchor)
    {
        zoom = Math.Clamp(zoom, 0.25, 2);
        if (Math.Abs(zoom - _zoom) < 0.001)
        {
            return;
        }

        Point content = ToContent(anchor);
        _zoom = zoom;
        ArrangeScrollBars(RenderSize);
        _hScroll.Value = (content.X * _zoom) - anchor.X;
        _vScroll.Value = (content.Y * _zoom) - anchor.Y;
        InvalidateArrange();
        InvalidateVisual();
    }

    #endregion

    #region Rendering

    protected override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        EnsureLayout();
        Size size = RenderSize;
        dc.DrawRectangle(Background ?? Brushes.Transparent, null, new Rect(size));
        dc.PushTransform(new TranslateTransform(-_hScroll.Value, -_vScroll.Value));
        dc.PushTransform(new ScaleTransform(_zoom, _zoom));
        Rect visible = new(ToContent(new Point(0, 0)), new Size(size.Width / _zoom, size.Height / _zoom));
        DrawConnectors(dc, visible);
        string reportText = ControlText.Get("OrgChartDefaultReportText", ReportText);
        string reportsText = ControlText.Get("OrgChartDefaultReportsText", ReportsText);
        Typeface mono = PlanningGraphics.Mono();
        Color muted = MutedColor, primary = PrimaryColor, drop = DropColor;
        foreach (Box box in _boxes)
        {
            Rect area = Rect.Union(box.Bounds, box.ExpandBounds);
            if (!area.IntersectsWith(visible))
            {
                continue;
            }

            DrawNode(dc, box, box.Bounds, _drag is { Active: true } && _drag.Box == box ? 0.35 : 1);
            if (box.ChildCount > 0)
            {
                string text = string.Format(CultureInfo.CurrentCulture, box.ChildCount == 1 ? reportText : reportsText, box.ChildCount);
                Rect r = box.ExpandBounds;
                bool hot = _hoverExpand == box.Node || (IsKeyboardFocused && _focus == box.Node && _focusOnExpand);
                if (hot)
                {
                    double w = PlanningGraphics.Measure(this, "− " + text, mono, DetailSize) + 20;
                    PlanningGraphics.FillRound(dc, drop, new Rect(r.X + ((r.Width - w) / 2), r.Y + 2, w, r.Height - 4), 10);
                }

                PlanningGraphics.Text(dc, this, text.Length > 0 ? (box.Expanded ? "− " : "+ ") + text : "", mono, DetailSize, hot ? primary : muted, r, TextAlignment.Center);
            }
        }

        dc.Pop();
        dc.Pop();
        if (_drag is { Active: true } drag)
        {
            Rect ghost = new(drag.Location.X - (drag.Offset.X * _zoom), drag.Location.Y - (drag.Offset.Y * _zoom), drag.Box.Width * _zoom, drag.Box.Height * _zoom);
            PlanningGraphics.Shadow(dc, ghost, 9 * _zoom, Colors.Black, 8);
            dc.PushTransform(new TranslateTransform(ghost.X, ghost.Y));
            dc.PushTransform(new ScaleTransform(_zoom, _zoom));
            DrawNode(dc, drag.Box, new Rect(0, 0, drag.Box.Width, drag.Box.Height), 1, ghost: true);
            dc.Pop();
            dc.Pop();
        }

        _hScroll.Paint(dc);
        _vScroll.Paint(dc);
        if (!IsEnabled)
        {
            Color back = (Background as SolidColorBrush)?.Color ?? (IsDark ? Color.FromRgb(0x1E, 0x20, 0x26) : Colors.White);
            PlanningGraphics.Fill(dc, PlanningGraphics.WithAlpha(back, 0.45), new Rect(size));
        }
    }

    private void DrawConnectors(DrawingContext dc, Rect visible)
    {
        bool horizontal = Horizontal;
        Pen pen = PlanningGraphics.Pen(ConnectorColor, 1);
        foreach (Box parent in _boxes)
        {
            foreach (Box child in parent.Children)
            {
                // Half-pixel offsets keep the 1px lines crisp.
                double x1 = parent.X + (horizontal ? parent.Width : Math.Floor(parent.Width / 2)) + 0.5, y1 = parent.Y + (horizontal ? Math.Floor(parent.Height / 2) : parent.Height) + 0.5;
                double x2 = child.X + (horizontal ? 0 : Math.Floor(child.Width / 2)) + 0.5, y2 = child.Y + (horizontal ? Math.Floor(child.Height / 2) : 0) + 0.5;
                Rect bounds = PlanningGraphics.LTRB(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2) + 1, Math.Max(y1, y2) + 1);
                if (!bounds.IntersectsWith(visible))
                {
                    continue;
                }

                if (horizontal)
                {
                    double x = Math.Floor((x1 + x2) / 2) + 0.5;
                    PlanningGraphics.Polyline(dc, pen, new Point(x1, y1), new Point(x, y1), new Point(x, y2), new Point(x2, y2));
                }
                else
                {
                    double y = Math.Floor((y1 + y2) / 2) + 0.5;
                    PlanningGraphics.Polyline(dc, pen, new Point(x1, y1), new Point(x1, y), new Point(x2, y), new Point(x2, y2));
                }
            }
        }
    }

    private void DrawNode(DrawingContext dc, Box box, Rect r, double opacity, bool ghost = false)
    {
        OrgNode node = box.Node;
        bool selected = node == _selected;
        bool focused = IsKeyboardFocused && node == _focus && !_focusOnExpand;
        bool target = _drag is { Active: true } && _drag.Target == box && !ghost;
        Color primary = PrimaryColor, borderColor = BorderColor;
        Color back = target ? DropColor : NodeColor;
        Color border = target || selected || focused ? primary : node == _hoverNode && !ghost ? PlanningGraphics.Blend(primary, borderColor, 0.35) : borderColor;
        if (opacity < 1)
        {
            back = PlanningGraphics.WithAlpha(back, opacity);
            border = PlanningGraphics.WithAlpha(border, opacity);
        }

        if (focused)
        {
            Rect ring = r;
            ring.Inflate(2, 2);
            PlanningGraphics.DrawRound(dc, PlanningGraphics.WithAlpha(primary, 0.25), 3, ring, 11);
        }

        PlanningGraphics.FillRound(dc, back, r, 9);
        PlanningGraphics.DrawRound(dc, border, 1, r, 9);
        if (templates.ContainsKey(node) && !ghost)
        {
            return;
        }

        Color text = PlanningGraphics.WithAlpha(TextColor, opacity);
        Color muted = PlanningGraphics.WithAlpha(MutedColor, opacity);
        Rect avatar = new(r.X + 11, r.Y + Math.Round((r.Height - 30) / 2), 30, 30);
        (Color avatarBack, Color avatarText) = AvatarColors(node.Tone);
        PlanningGraphics.FillCircle(dc, PlanningGraphics.WithAlpha(avatarBack, opacity), new Point(avatar.X + 15, avatar.Y + 15), 15);
        PlanningGraphics.Text(dc, this, PlanningGraphics.Initials(node.Text), PlanningGraphics.Mono(), DetailSize, PlanningGraphics.WithAlpha(avatarText, opacity), avatar, TextAlignment.Center);
        if (node.Image is ImageSource image)
        {
            // Portraits cover the initials (bitmaps render once WPF NT draws images; the initials remain the fallback).
            dc.PushClip(new EllipseGeometry(avatar));
            dc.DrawImage(image, avatar);
            dc.Pop();
        }

        double textX = avatar.Right + 10;
        double width = r.Right - 11 - textX;
        Typeface title = ModernDraw.Typeface(this);
        // The web card centers a 16px title line over a 14px detail line slightly above the middle (mixin metrics).
        double top = Math.Round(r.Y + ((r.Height - 44) / 2));
        PlanningGraphics.Text(dc, this, node.Text, title, FontSize, text, new Rect(textX, top, width, 16));
        PlanningGraphics.Text(dc, this, node.SubText, PlanningGraphics.Mono(), DetailSize, muted, new Rect(textX, top + 17, width, 14));
    }

    #endregion

    #region Mouse

    protected override object HitTestPart(Point point)
    {
        if (_drag is not null || BoxAt(point, out bool expand) is not Box box || !expand)
        {
            return null;
        }

        bool expanded = IsExpanded(box.Node);
        return ControlText.Get(expanded ? "OrgChartDefaultCollapseBranchText" : "OrgChartDefaultExpandBranchText", expanded ? CollapseBranchText : ExpandBranchText);
    }

    protected override object GetPartToolTip(object part) => part is string s && s.Length > 0 ? s : null;

    private PlanningScrollBar ScrollBarAt(Point p) => _hScroll.Contains(p) ? _hScroll : _vScroll.Contains(p) ? _vScroll : null;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        EnsureLayout();
        Point p = e.GetPosition(this);
        if (Focusable && !IsKeyboardFocusWithin)
        {
            Focus();
        }

        if (ScrollBarAt(p) is PlanningScrollBar bar)
        {
            _scrollTracking = bar;
            bar.OnMouseDown(p);
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Middle))
        {
            return;
        }

        e.Handled = true;
        Box box = BoxAt(p, out bool expand);
        if (box is null || e.ChangedButton == MouseButton.Middle)
        {
            // Pan the chart by dragging the background.
            _drag = new DragState { Pan = true, Origin = p, PanStart = new Point(_hScroll.Value, _vScroll.Value) };
            CaptureMouse();
            return;
        }

        if (expand)
        {
            _pressedExpand = box.Node;
            CaptureMouse();
            return;
        }

        _focus = box.Node;
        _focusOnExpand = false;
        if (e.ClickCount >= 2)
        {
            OnNodeDoubleClick(new OrgNodeEventArgs(box.Node));
            return;
        }

        Point content = ToContent(p);
        _drag = new DragState { Box = box, Origin = p, Location = p, Offset = new Point(content.X - box.X, content.Y - box.Y) };
        CaptureMouse();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (_scrollTracking is not null)
        {
            _scrollTracking.OnMouseMove(p);
            return;
        }

        _hScroll.OnMouseMove(p);
        _vScroll.OnMouseMove(p);
        DragState drag = _drag;
        if (drag is not null && drag.Pan)
        {
            _hScroll.Value = drag.PanStart.X - (p.X - drag.Origin.X);
            _vScroll.Value = drag.PanStart.Y - (p.Y - drag.Origin.Y);
            if (Math.Abs(p.X - drag.Origin.X) > 2 || Math.Abs(p.Y - drag.Origin.Y) > 2)
            {
                Cursor = Cursors.SizeAll;
            }

            return;
        }

        if (drag is not null)
        {
            if (!drag.Active && AllowDragReparent && (Math.Abs(p.X - drag.Origin.X) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(p.Y - drag.Origin.Y) > SystemParameters.MinimumVerticalDragDistance))
            {
                drag.Active = true;
                InvalidateArrange();
            }

            if (drag.Active)
            {
                drag.Location = p;
                Box target = BoxAt(p, out bool expand);
                drag.Target = target is not null && !expand && CanParent(drag.Box, target) ? target : null;
                InvalidateVisual();
            }

            return;
        }

        Box hover = BoxAt(p, out bool onExpand);
        OrgNode hoverNode = hover is not null && !onExpand ? hover.Node : null;
        OrgNode hoverExpand = hover is not null && onExpand ? hover.Node : null;
        if (hoverNode != _hoverNode || hoverExpand != _hoverExpand)
        {
            _hoverNode = hoverNode;
            _hoverExpand = hoverExpand;
            Cursor = hover is not null ? Cursors.Hand : null;
            InvalidateVisual();
        }
    }

    /// <summary>The _canParent of the web widget: not the current parent, not the node or one of its descendants.</summary>
    private bool CanParent(Box item, Box target)
    {
        if (!IsEnabled || !AllowDragReparent || item.Node.ParentId == target.Node.Id)
        {
            return false;
        }

        for (Box b = target; b is not null; b = b.Parent)
        {
            if (b == item)
            {
                return false;
            }
        }

        return true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        Point p = e.GetPosition(this);
        if (_scrollTracking is not null)
        {
            _scrollTracking.OnMouseUp();
            _scrollTracking = null;
            ReleaseMouseCapture();
            return;
        }

        if (_pressedExpand is OrgNode pressed)
        {
            _pressedExpand = null;
            ReleaseMouseCapture();
            Box box = BoxAt(p, out bool expand);
            if (box?.Node == pressed && expand && IsEnabled)
            {
                _focus = pressed;
                _focusOnExpand = true;
                SetExpanded(pressed, !IsExpanded(pressed));
            }

            return;
        }

        DragState drag = _drag;
        _drag = null;
        if (drag is null)
        {
            return;
        }

        ReleaseMouseCapture();
        if (drag.Pan)
        {
            Cursor = null;
            return;
        }

        if (drag.Active)
        {
            InvalidateArrange();
            InvalidateVisual();
            if (drag.Target is Box target && IsEnabled && AllowDragReparent)
            {
                try
                {
                    userMove = true;
                    MoveNode(drag.Box.Node, target.Node);
                }
                finally
                {
                    userMove = false;
                }
            }

            return;
        }

        if (IsEnabled && BoxAt(p, out bool onExpand) == drag.Box && !onExpand)
        {
            _selected = drag.Box.Node;
            InvalidateVisual();
            OnNodeClick(new OrgNodeEventArgs(drag.Box.Node));
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _scrollTracking?.Cancel();
        _scrollTracking = null;
        _pressedExpand = null;
        CompleteDrag();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hScroll.OnMouseLeave();
        _vScroll.OnMouseLeave();
        if (_hoverNode is not null || _hoverExpand is not null)
        {
            _hoverNode = _hoverExpand = null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        EnsureLayout();
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SetZoom(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), e.GetPosition(this));
        }
        else
        {
            // A notch the chart cannot use goes to the scrollable element around it (scroll chaining).
            PlanningScrollBar bar = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 || !_vScroll.IsNeeded ? _hScroll : _vScroll;
            if (WpfNt.Windows.Controls.ScrollChaining.ShouldPassWheel(this, e, bar.CanScroll(-e.Delta)))
            {
                return;
            }

            bar.OnWheel(e.Delta);
            WpfNt.Windows.Controls.ScrollChaining.OnWheelScrolled(this, e);
        }

        e.Handled = true;
    }

    /// <summary>What the page of the remote backend moves before the server answers.</summary>
    void WpfNt.Windows.Controls.IScrollAreaElement.GetScrollAreas(IList<WpfNt.Windows.Controls.ScrollArea> areas)
    {
        EnsureLayout();
        if (!_hScroll.IsNeeded && !_vScroll.IsNeeded)
        {
            return;
        }

        areas.Add(new WpfNt.Windows.Controls.ScrollArea
        {
            Key = this,
            Bounds = new Rect(RenderSize),
            Position = new Point(_hScroll.Value, _vScroll.Value),
            Maximum = new Point(_hScroll.IsNeeded ? _hScroll.MaxValue : 0, _vScroll.IsNeeded ? _vScroll.MaxValue : 0),
            Wheel = _vScroll.IsNeeded ? _vScroll.SmallChange : 0,
            WheelSideways = _hScroll.IsNeeded ? _hScroll.SmallChange : 0,
            WheelTurns = !_vScroll.IsNeeded,
            Thumbs = [_hScroll.ThumbArea, _vScroll.ThumbArea],
            Bars = [_hScroll.DragParts, _vScroll.DragParts],
        });
    }

    // Scroll chaining (WpfNt.Windows.Controls.ScrollChaining): a finger pans the view through its bars, and a pan or a
    // wheel notch it cannot use goes on to the scrollable element around it.
    bool WpfNt.Windows.Controls.IScrollChainElement.CanScroll(Orientation axis, double delta, Point position)
    {
        EnsureLayout();
        return (axis == Orientation.Vertical ? _vScroll : _hScroll).CanScroll(delta);
    }

    double WpfNt.Windows.Controls.IScrollChainElement.ScrollBy(Orientation axis, double delta, Point position)
    {
        EnsureLayout();
        return (axis == Orientation.Vertical ? _vScroll : _hScroll).ScrollBy(delta);
    }

    private void CompleteDrag()
    {
        if (_drag is not null)
        {
            _drag = null;
            Cursor = null;
            InvalidateArrange();
            InvalidateVisual();
        }
    }

    private void OnEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsEnabled)
        {
            ReleaseMouseCapture();
            CompleteDrag();
        }

        InvalidateVisual();
    }

    #endregion

    #region Keyboard

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        EnsureLayout();
        _focus ??= _selected ?? _boxes.FirstOrDefault()?.Node;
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
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        EnsureLayout();
        Key key = e.Key;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        Box box = _focus is not null && _boxByNode.TryGetValue(_focus, out Box current) ? current : null;
        if (ctrl && key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus or Key.D0 or Key.NumPad0)
        {
            Point center = new(RenderSize.Width / 2, RenderSize.Height / 2);
            SetZoom(key is Key.D0 or Key.NumPad0 ? 1 : _zoom * (key is Key.Add or Key.OemPlus ? 1.15 : 1 / 1.15), center);
            e.Handled = true;
            return;
        }

        if (key == Key.Tab && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && box is not null)
        {
            // Tab moves between the node cards and their expand buttons (the focusable widgets of the web control).
            List<(Box Box, bool Expand)> order = new();
            foreach (Box b in _boxes)
            {
                order.Add((b, false));
                if (b.ChildCount > 0)
                {
                    order.Add((b, true));
                }
            }

            int index = order.FindIndex(o => o.Box.Node == _focus && o.Expand == _focusOnExpand);
            int next = index + ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
            if (index >= 0 && next >= 0 && next < order.Count)
            {
                FocusNode(order[next].Box, order[next].Expand);
                e.Handled = true;
            }

            return;
        }

        if (box is null)
        {
            if (_boxes.Count > 0 && key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End)
            {
                FocusNode(_boxes[0]);
                e.Handled = true;
            }

            return;
        }

        bool horizontal = Horizontal;
        switch (key)
        {
            case Key.Enter:
            case Key.Space:
                if (_focusOnExpand)
                {
                    SetExpanded(box.Node, !box.Expanded);
                }
                else
                {
                    _selected = box.Node;
                    InvalidateVisual();
                    OnNodeClick(new OrgNodeEventArgs(box.Node));
                }

                break;
            case Key.Add:
            case Key.OemPlus:
            case Key.Subtract:
            case Key.OemMinus:
                if (box.ChildCount > 0)
                {
                    SetExpanded(box.Node, key is Key.Add or Key.OemPlus);
                }

                break;
            case Key.Home:
                FocusNode(_boxes[0]);
                break;
            case Key.End:
                FocusNode(_boxes[^1]);
                break;
            case Key.Up:
            case Key.Down:
            case Key.Left:
            case Key.Right:
                // Toward the root / toward the children / previous / next sibling (rotated for LeftRight).
                bool toParent = horizontal ? key == Key.Left : key == Key.Up;
                bool toChild = horizontal ? key == Key.Right : key == Key.Down;
                if (toParent)
                {
                    if (box.Parent is Box parent)
                    {
                        FocusNode(parent);
                    }
                }
                else if (toChild)
                {
                    if (box.Children.Count > 0)
                    {
                        FocusNode(box.Children[0]);
                    }
                }
                else
                {
                    int step = key is Key.Left or Key.Up ? -1 : 1;
                    List<Box> level = _boxes.Where(b => b.Depth == box.Depth).OrderBy(b => horizontal ? b.Y : b.X).ToList();
                    int index = level.IndexOf(box) + step;
                    if (index >= 0 && index < level.Count)
                    {
                        FocusNode(level[index]);
                    }
                }

                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void FocusNode(Box box, bool expand = false)
    {
        _focus = box.Node;
        _focusOnExpand = expand;
        Rect r = ToClient(box.ChildCount > 0 ? Rect.Union(box.Bounds, box.ExpandBounds) : box.Bounds);
        Size view = RenderSize;
        if (r.Left < 0)
        {
            _hScroll.Value += Math.Floor(r.Left) - 8;
        }
        else if (r.Right > view.Width)
        {
            _hScroll.Value += Math.Ceiling(r.Right - view.Width) + 8;
        }

        if (r.Top < 0)
        {
            _vScroll.Value += Math.Floor(r.Top) - 8;
        }
        else if (r.Bottom > view.Height)
        {
            _vScroll.Value += Math.Ceiling(r.Bottom - view.Height) + 8;
        }

        InvalidateVisual();
    }

    #endregion
}
