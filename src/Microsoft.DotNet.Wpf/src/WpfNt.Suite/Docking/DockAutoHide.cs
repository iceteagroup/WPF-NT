// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace System.Windows.Controls.Suite;

/// <summary>The buttons of the auto-hidden panes at an edge of the workspace.</summary>
internal sealed class DockEdgeStrip : DockPart
{
    private readonly DockWorkspace _workspace;
    private readonly DockEdge _edge;

    internal DockEdgeStrip(DockWorkspace workspace, DockEdge edge)
    {
        _workspace = workspace;
        _edge = edge;
        Background = Brushes.Transparent;
        ClipToBounds = true;
    }

    private bool Upright => DockTree.IsSideBySide(_edge);

    protected override bool FollowsDirection => !Upright;

    internal IEnumerable<DockEdgeButton> Buttons => InternalChildren.Cast<DockEdgeButton>();

    internal IEnumerable<DockPane> Panes => Buttons.Select(b => b.Pane);

    internal DockEdgeButton? ButtonOf(DockPane pane) => Buttons.FirstOrDefault(b => b.Pane == pane);

    internal void Sync()
    {
        DockPane[] panes = [.. _workspace.AutoHiddenPanes.Where(p => p.Edge == _edge)];
        if (!panes.SequenceEqual(Panes))
        {
            Dictionary<DockPane, DockEdgeButton> old = Buttons.ToDictionary(b => b.Pane);
            Children.Clear();
            foreach (DockPane pane in panes)
            {
                Children.Add(old.TryGetValue(pane, out DockEdgeButton? button) ? button : new DockEdgeButton(_workspace, pane, _edge));
            }
        }

        foreach (DockEdgeButton button in Buttons)
        {
            button.Sync();
        }

        Visibility = panes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double along = 0, across = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            along += (along > 0 ? 2 : 4) + (Upright ? child.DesiredSize.Height : child.DesiredSize.Width);
            across = Math.Max(across, Upright ? child.DesiredSize.Width : child.DesiredSize.Height);
        }

        return Upright ? new Size(across, 0) : new Size(0, across);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double at = 4;
        foreach (UIElement child in InternalChildren)
        {
            double length = Upright ? child.DesiredSize.Height : child.DesiredSize.Width;
            child.Arrange(Upright ? new Rect(0, at, finalSize.Width, length) : new Rect(at, 0, length, finalSize.Height));
            at += length + 2;
        }

        return finalSize;
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => new DockPartAutomationPeer(this, AutomationControlType.ToolBar, () => SuiteText.Get("Dock_AutoHide"));
}

/// <summary>The button of one auto-hidden pane. It reads from the top down at the sides, as the spine of a book.</summary>
internal sealed class DockEdgeButton : DockPart
{
    private const double Side = 9;
    private readonly DockWorkspace _workspace;
    private readonly DockEdge _edge;
    private readonly TextBlock _text = NewText();
    private readonly Image _image = NewImage();
    private readonly DispatcherTimer _hover;
    private bool _pressed;

    internal DockEdgeButton(DockWorkspace workspace, DockPane pane, DockEdge edge)
    {
        _workspace = workspace;
        _edge = edge;
        Pane = pane;
        Background = Brushes.Transparent;
        Children.Add(_image);
        Children.Add(_text);
        if (DockTree.IsSideBySide(edge))
        {
            LayoutTransform = new RotateTransform(90);
        }

        _hover = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = SystemParameters.MouseHoverTime };
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            if (IsMouseOver && IsVisible && _workspace.OpenOnHover && pane.State == DockPaneState.AutoHidden)
            {
                _workspace.OpenFlyout(pane, byHover: true);
            }
        };
        Unloaded += (_, _) => _hover.Stop();
    }

    internal DockPane Pane { get; }

    internal bool IsOpen => _workspace.Flyout.Pane == Pane;

    internal void Sync()
    {
        _text.Text = Pane.Text;
        _image.Source = Pane.Image;
        _image.Visibility = Pane.Image is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = Pane.ToolTipText.Length > 0 ? Pane.ToolTipText : null;
        OnPaletteChanged();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnPaletteChanged() => _text.Foreground = Brush(Palette.Text);

    protected override Size MeasureOverride(Size availableSize)
    {
        _text.Measure(new Size(400, double.PositiveInfinity));
        double width = _text.DesiredSize.Width + Side * 2;
        if (_image.Visibility == Visibility.Visible)
        {
            _image.Measure(new Size(IconSize, IconSize));
            width += IconSize + 5;
        }

        return new Size(Math.Ceiling(width), Math.Ceiling(Math.Max(_text.DesiredSize.Height, IconSize)) + 10);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = Side;
        if (_image.Visibility == Visibility.Visible)
        {
            _image.Arrange(new Rect(x, (finalSize.Height - IconSize) / 2, IconSize, IconSize));
            x += IconSize + 5;
        }

        _text.Arrange(new Rect(x, 0, Math.Max(0, finalSize.Width - x - Side), finalSize.Height));
        return finalSize;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
        if (_workspace.OpenOnHover && _workspace.Drag is null)
        {
            _hover.Start();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover.Stop();
        _pressed = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = true;
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _hover.Stop();
        if (_pressed)
        {
            _pressed = false;
            e.Handled = true;
            Press();
        }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        _hover.Stop();
        e.Handled = true;
        _workspace.ShowPaneMenu(Pane, null);
    }

    internal void Press()
    {
        if (IsOpen && Pane.IsKeyboardFocusWithin)
        {
            _workspace.LeaveFlyout();
        }
        else
        {
            _workspace.Activate(Pane);
        }
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        Rect all = new(RenderSize);
        bool hot = IsMouseOver || IsOpen;
        if (hot)
        {
            g.DrawRectangle(Brush(Palette.Hot), null, all);
        }

        // The line is on the side of the workspace's edge. Turned by a quarter, the top of the button is at the right.
        bool top = _edge is DockEdge.Top or DockEdge.Right;
        g.DrawRectangle(Brush(hot ? Palette.Accent : Palette.Border), null, new Rect(0, top ? 0 : Math.Max(0, all.Height - 3), all.Width, 3));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DockEdgeButtonAutomationPeer(this);
}

/// <summary>The auto-hidden pane that has slid out, over the other panes.</summary>
internal sealed class DockFlyout : DockPart
{
    private const double GripSize = DockSurface.SplitterSize;
    private readonly DockWorkspace _workspace;
    private readonly DispatcherTimer _timer;
    private readonly TranslateTransform _slide = new();
    private double? _dragStart;
    private Size _dragSize;
    private int _away;
    private bool _closing;

    internal DockFlyout(DockWorkspace workspace)
    {
        _workspace = workspace;
        Visibility = Visibility.Collapsed;
        ClipToBounds = false;
        RenderTransform = _slide;
        FlowDirection = FlowDirection.LeftToRight;
        _timer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += OnTick;
    }

    internal DockGroupNode? Node { get; private set; }

    internal DockPane? Pane => Node?.Selected;

    /// <summary>Whether the timer that closes it after the mouse has left is running.</summary>
    internal bool ClosesByItself => _timer.IsEnabled;

    internal void Open(DockPane pane, bool byHover)
    {
        if (Pane != pane)
        {
            Close();
            Node = new DockGroupNode { Selected = pane };
            Node.Panes.Add(pane);
            pane.Group = Node;
            DockGroupView view = new(_workspace, Node, flyout: true);
            Node.View = view;
            Children.Add(view);
            view.Sync();
            Visibility = Visibility.Visible;
            InvalidateMeasure();
            (Parent as UIElement)?.InvalidateMeasure();
            _workspace.Strip(pane.Edge).ButtonOf(pane)?.InvalidateVisual();
            if (SystemParameters.ClientAreaAnimation && _workspace.IsVisible)
            {
                (int x, int y) = DockDrag.Direction(pane.Edge);
                DoubleAnimation animation = new(24 * (x + y), 0, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase(), FillBehavior = FillBehavior.Stop };
                _slide.BeginAnimation(x != 0 ? TranslateTransform.XProperty : TranslateTransform.YProperty, animation);
            }
        }

        _away = 0;
        _timer.IsEnabled = byHover;
    }

    /// <summary>The pane goes back behind its button.</summary>
    internal void Close()
    {
        if (Node is not { } node || _closing)
        {
            return;
        }

        _closing = true;
        try
        {
            _timer.Stop();
            _dragStart = null;
            DockPane pane = node.Selected!;
            _slide.BeginAnimation(TranslateTransform.XProperty, null);
            _slide.BeginAnimation(TranslateTransform.YProperty, null);
            Node = null;
            pane.Group = null;
            Visibility = Visibility.Collapsed;
            node.View?.Discard();
            node.View = null;
            _workspace.Strip(pane.Edge).ButtonOf(pane)?.InvalidateVisual();
        }
        finally
        {
            _closing = false;
        }
    }

    /// <summary>Where it is over the room of the workspace.</summary>
    internal Rect PlaceIn(Rect area)
    {
        if (Pane is not { } pane)
        {
            return new Rect(area.Location, default(Size));
        }

        bool sideBySide = DockTree.IsSideBySide(pane.Edge);
        double extent = sideBySide ? area.Width : area.Height;
        double size = Math.Max(0, Math.Min((sideBySide ? pane.PaneSize.Width : pane.PaneSize.Height) + GripSize, Math.Max(extent - 24, extent / 2)));
        return pane.Edge switch
        {
            DockEdge.Left => new Rect(area.X, area.Y, size, area.Height),
            DockEdge.Right => new Rect(area.Right - size, area.Y, size, area.Height),
            DockEdge.Top => new Rect(area.X, area.Y, area.Width, size),
            _ => new Rect(area.X, area.Bottom - size, area.Width, size),
        };
    }

    private Rect ViewBounds(Size size) => Pane?.Edge switch
    {
        DockEdge.Left => new Rect(0, 0, Math.Max(0, size.Width - GripSize), size.Height),
        DockEdge.Right => new Rect(Math.Min(GripSize, size.Width), 0, Math.Max(0, size.Width - GripSize), size.Height),
        DockEdge.Top => new Rect(0, 0, size.Width, Math.Max(0, size.Height - GripSize)),
        _ => new Rect(0, Math.Min(GripSize, size.Height), size.Width, Math.Max(0, size.Height - GripSize)),
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        Size size = ViewBounds(PlaceIn(new Rect(availableSize)).Size).Size;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(size);
        }

        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(ViewBounds(finalSize));
        }

        return finalSize;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (Pane is not { } pane || pane.IsKeyboardFocusWithin)
        {
            _timer.Stop();
            return;
        }

        bool near = IsMouseOver || _workspace.Strip(pane.Edge).ButtonOf(pane) is { IsMouseOver: true } || _workspace.PaneMenu is { IsOpen: true } || _dragStart is not null;
        _away = near ? 0 : _away + 1;
        if (_away >= 3)
        {
            _workspace.CloseFlyout();
        }
    }

    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if (!(bool)e.NewValue && !_closing && Node is { } node)
        {
            // The focus is still on its way. When it left the application, the pane stays.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (Node == node && !IsKeyboardFocusWithin && Keyboard.FocusedElement is not null && _workspace.PaneMenu is not { IsOpen: true } && _workspace.Navigator is null)
                {
                    _workspace.CloseFlyout();
                }
            });
        }
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        if (!e.Handled && Pane is { } pane && (_dragStart is not null || e.OriginalSource == this))
        {
            e.Cursor = DockTree.IsSideBySide(pane.Edge) ? Cursors.SizeWE : Cursors.SizeNS;
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.OriginalSource == this && Pane is { } pane && CaptureMouse())
        {
            // Measured in the frame around: this element moves and grows with the mouse.
            _dragStart = Along(e, pane);
            _dragSize = pane.PaneSize;
            e.Handled = true;
        }
    }

    private double Along(MouseEventArgs e, DockPane pane)
    {
        Point p = e.GetPosition((IInputElement)Parent);
        return DockTree.IsSideBySide(pane.Edge) ? p.X : p.Y;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is { } start && Pane is { } pane)
        {
            double moved = Math.Round(Along(e, pane) - start);
            if (pane.Edge is DockEdge.Right or DockEdge.Bottom)
            {
                moved = -moved;
            }

            pane.SetPaneSizeCore(DockTree.IsSideBySide(pane.Edge) ? new Size(Math.Max(0, _dragSize.Width + moved), _dragSize.Height) : new Size(_dragSize.Width, Math.Max(0, _dragSize.Height + moved)));
            Resized();
            _workspace.NoteLayoutChanged();
        }
    }

    /// <summary>The size of the pane has changed.</summary>
    internal void Resized()
    {
        InvalidateMeasure();
        (Parent as UIElement)?.InvalidateMeasure();
        (Parent as UIElement)?.InvalidateArrange();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is not null)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptured)
        {
            _dragStart = null;
        }
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        g.DrawRectangle(Brush(Palette.Border), null, new Rect(RenderSize));
    }
}

public partial class DockWorkspace
{
    internal void OpenFlyout(DockPane pane, bool byHover)
    {
        if (byHover && _flyout.Pane is { IsKeyboardFocusWithin: true })
        {
            return;
        }

        _flyout.Open(pane, byHover);
    }

    internal void CloseFlyout() => _flyout.Close();

    /// <summary>Closes the pane that slid out and goes back to the document.</summary>
    internal void LeaveFlyout()
    {
        DockPane? pane = _flyout.Pane;
        DockPane? next = ActiveDocument ?? _recent.Find(p => p != pane && p.IsShown);
        CloseFlyout();
        if (next is not null)
        {
            Activate(next);
        }
        else
        {
            SetActive(null);
        }
    }
}
