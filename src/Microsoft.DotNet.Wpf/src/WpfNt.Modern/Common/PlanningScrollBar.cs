// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls.Modern;

/// <summary>
/// A thin overlay scroll bar drawn by a Planning control inside its own area (KanbanBoard lanes, GanttView,
/// SchedulerView, OrgChart). It keeps a pixel offset in 0..content-viewport, drags its thumb, pages on track clicks
/// (repeating while pressed) and scrolls with the wheel. The owner routes the mouse to it and paints it last.
/// </summary>
internal sealed class PlanningScrollBar
{
    private readonly FrameworkElement _owner;
    private double _content;
    private double _viewport;
    private double _value;
    private bool _hot;
    private bool _tracking;
    private double _trackOffset;
    private int _pageDirection;
    private DispatcherTimer _repeat;
    private Point _pagePoint;
    private double _panRest;

    internal PlanningScrollBar(FrameworkElement owner, bool vertical)
    {
        _owner = owner;
        Vertical = vertical;
    }

    /// <summary>Raised when <see cref="Value"/> changes (user or code).</summary>
    internal event Action ValueChanged;

    /// <summary>The width of the bar (its hit area; overlay bars reserve no space unless the owner wants to).</summary>
    internal const double Thickness = 10;

    internal bool Vertical { get; }

    /// <summary>The bar bounds in the owner's coordinates; empty when hidden.</summary>
    internal Rect Bounds { get; set; } = Rect.Empty;

    /// <summary>Whether the content is larger than the viewport (the bar is needed).</summary>
    internal bool IsNeeded => _content > _viewport + 0.5 && _viewport > 0;

    internal bool IsTracking => _tracking;

    /// <summary>The largest offset.</summary>
    internal double MaxValue => Math.Max(0, _content - _viewport);

    internal double Viewport => _viewport;

    internal double Content => _content;

    /// <summary>The scroll offset in pixels.</summary>
    internal double Value
    {
        get => _value;
        set
        {
            value = Math.Round(Math.Clamp(value, 0, MaxValue));
            if (value != _value)
            {
                _value = value;
                ValueChanged?.Invoke();
                _owner.InvalidateVisual();
            }
        }
    }

    /// <summary>The amount scrolled by a wheel notch.</summary>
    internal double SmallChange { get; set; } = 40;

    /// <summary>Sets the content and viewport lengths (clamping the offset).</summary>
    internal void SetRange(double content, double viewport)
    {
        _content = Math.Max(0, content);
        _viewport = Math.Max(0, viewport);
        double clamped = Math.Clamp(_value, 0, MaxValue);
        if (clamped != _value)
        {
            _value = clamped;
            ValueChanged?.Invoke();
        }
    }

    /// <summary>Scrolls by a wheel delta (120 per notch); returns whether the offset changed.</summary>
    internal bool OnWheel(int delta)
    {
        double old = _value;
        Value -= delta * SmallChange / 120.0;
        return old != _value;
    }

    /// <summary>Whether the offset can move in the direction of a delta (positive: towards the end): scroll chaining.</summary>
    internal bool CanScroll(double delta) => IsNeeded && delta != 0 && (delta > 0 ? _value < MaxValue : _value > 0);

    /// <summary>
    /// Scrolls by a distance in pixels (a finger's pan: the fractions add up, the offset stays whole pixels); returns the
    /// part not used (all of it at the end): scroll chaining (<c>WpfNt.Windows.Controls.IScrollChainElement</c>).
    /// </summary>
    internal double ScrollBy(double delta)
    {
        if (!CanScroll(delta))
        {
            return delta;
        }

        double from = _value + _panRest;
        double exact = Math.Clamp(from + delta, 0, MaxValue);
        Value = exact;
        _panRest = exact - _value;
        double used = exact - from;
        return Math.Abs(delta - used) < 1e-9 ? 0 : delta - used;
    }

    internal bool Contains(Point p) => IsNeeded && !Bounds.IsEmpty && Bounds.Contains(p);

    private Rect ThumbBounds
    {
        get
        {
            Rect b = Bounds;
            double length = Vertical ? b.Height : b.Width;
            double thumb = Math.Max(24, length * _viewport / Math.Max(1, _content));
            thumb = Math.Min(thumb, length);
            double pos = MaxValue <= 0 ? 0 : (length - thumb) * _value / MaxValue;
            return Vertical ? new Rect(b.X, b.Y + pos, b.Width, thumb) : new Rect(b.X + pos, b.Y, thumb, b.Height);
        }
    }

    /// <summary>Starts a thumb drag or a page step; returns whether the bar took the press.</summary>
    internal bool OnMouseDown(Point p)
    {
        if (!Contains(p))
        {
            return false;
        }

        Rect thumb = ThumbBounds;
        if (thumb.Contains(p))
        {
            _tracking = true;
            _trackOffset = Vertical ? p.Y - thumb.Y : p.X - thumb.X;
        }
        else
        {
            _pagePoint = p;
            _pageDirection = (Vertical ? p.Y < thumb.Y : p.X < thumb.X) ? -1 : 1;
            Page();
            _repeat ??= new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Input, (_, _) => Page(), _owner.Dispatcher);
            _repeat.Interval = TimeSpan.FromMilliseconds(350);
            _repeat.Start();
        }

        _owner.InvalidateVisual();
        return true;
    }

    private void Page()
    {
        Rect thumb = ThumbBounds;
        bool before = Vertical ? _pagePoint.Y < thumb.Y : _pagePoint.X < thumb.X;
        bool after = Vertical ? _pagePoint.Y > thumb.Bottom : _pagePoint.X > thumb.Right;
        if ((_pageDirection < 0 && before) || (_pageDirection > 0 && after))
        {
            Value += _pageDirection * Math.Max(SmallChange, _viewport - SmallChange);
        }

        if (_repeat is not null)
        {
            _repeat.Interval = TimeSpan.FromMilliseconds(60);
        }
    }

    /// <summary>Tracks the thumb or the hover state; returns whether the bar uses the move.</summary>
    internal bool OnMouseMove(Point p)
    {
        if (_tracking)
        {
            Rect b = Bounds;
            Rect thumb = ThumbBounds;
            double length = Vertical ? b.Height - thumb.Height : b.Width - thumb.Width;
            double pos = (Vertical ? p.Y - b.Y : p.X - b.X) - _trackOffset;
            Value = length <= 0 ? 0 : pos / length * MaxValue;
            return true;
        }

        if (_repeat is { IsEnabled: true })
        {
            _pagePoint = p;
            return true;
        }

        bool hot = Contains(p);
        if (hot != _hot)
        {
            _hot = hot;
            _owner.InvalidateVisual();
        }

        return hot;
    }

    internal void OnMouseUp()
    {
        Cancel();
    }

    internal void OnMouseLeave()
    {
        if (_hot && !_tracking)
        {
            _hot = false;
            _owner.InvalidateVisual();
        }
    }

    internal void Cancel()
    {
        _repeat?.Stop();
        if (_tracking)
        {
            _tracking = false;
            _owner.InvalidateVisual();
        }
    }

    /// <summary>The thumb as drawn over the owner's content (empty when hidden).</summary>
    internal Rect ThumbArea => !IsNeeded || Bounds.IsEmpty ? Rect.Empty : PaintedThumb();

    /// <summary>The bar, for the page of the remote backend to drag its thumb (<see cref="WpfNt.Windows.Controls.ScrollArea.Bars"/>).</summary>
    internal (bool Vertical, Rect Track, Rect Thumb) DragParts
    {
        get
        {
            Rect thumb = ThumbArea;
            return (Vertical, thumb.IsEmpty ? thumb
                : Vertical ? new Rect(thumb.X, Bounds.Y + 2, thumb.Width, Math.Max(0, Bounds.Height - 4))
                : new Rect(Bounds.X + 2, thumb.Y, Math.Max(0, Bounds.Width - 4), thumb.Height), thumb);
        }
    }

    private Rect PaintedThumb()
    {
        Rect thumb = ThumbBounds;
        double width = _hot || _tracking ? 8 : 6;
        return Vertical
            ? new Rect(thumb.Right - width - 2, thumb.Y + 2, width, Math.Max(0, thumb.Height - 4))
            : new Rect(thumb.X + 2, thumb.Bottom - width - 2, Math.Max(0, thumb.Width - 4), width);
    }

    /// <summary>Paints the thumb (a rounded bar, wider when hot or dragged).</summary>
    internal void Paint(DrawingContext dc)
    {
        if (!IsNeeded || Bounds.IsEmpty)
        {
            return;
        }

        bool dark = ModernTheme.UsesDark(_owner);
        Color color = ModernTheme.Get(_owner, "Planning.ScrollBar", "#8A94A6", "#6B7385");
        bool active = _hot || _tracking;
        Rect thumb = PaintedThumb();
        double width = Vertical ? thumb.Width : thumb.Height;
        if (active)
        {
            Rect track = Vertical ? new Rect(thumb.X - 1, Bounds.Y, width + 2, Bounds.Height) : new Rect(Bounds.X, thumb.Y - 1, Bounds.Width, width + 2);
            PlanningGraphics.FillRound(dc, PlanningGraphics.WithAlpha(color, dark ? 0.18 : 0.12), track, width / 2 + 1);
        }

        PlanningGraphics.FillRound(dc, PlanningGraphics.WithAlpha(color, active ? 0.85 : 0.55), thumb, width / 2);
    }
}
