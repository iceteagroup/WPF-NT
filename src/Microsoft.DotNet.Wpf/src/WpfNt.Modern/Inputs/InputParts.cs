// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace System.Windows.Controls.Modern;

/// <summary>A UI Automation range value over functions (the input controls and their parts).</summary>
internal sealed class RangeValueProvider : IRangeValueProvider
{
    private readonly Func<double> _value;
    private readonly Action<double> _set;
    private readonly Func<double> _minimum;
    private readonly Func<double> _maximum;
    private readonly Func<double> _small;
    private readonly Func<double> _large;
    private readonly Func<bool> _readOnly;

    public RangeValueProvider(Func<double> value, Action<double> set, Func<double> minimum, Func<double> maximum, Func<double> small, Func<double> large, Func<bool> readOnly)
    {
        _value = value;
        _set = set;
        _minimum = minimum;
        _maximum = maximum;
        _small = small;
        _large = large;
        _readOnly = readOnly;
    }

    public double Value => _value();

    public bool IsReadOnly => _readOnly();

    public double Maximum => _maximum();

    public double Minimum => _minimum();

    public double LargeChange => _large();

    public double SmallChange => _small();

    public void SetValue(double value)
    {
        if (IsReadOnly)
        {
            throw new ElementNotEnabledException();
        }

        if (value < Minimum || value > Maximum)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        _set(value);
    }
}

/// <summary>Helpers of the input controls.</summary>
internal static class InputParts
{
    /// <summary>
    /// Moves a 0..1 phase property to <paramref name="target"/>: animated (150 ms) when the element is shown and motion is
    /// not reduced, else at once.
    /// </summary>
    public static void AnimatePhase(FrameworkElement element, DependencyProperty phase, double target, double milliseconds = 150)
    {
        double from = (double)element.GetValue(phase);
        element.BeginAnimation(phase, null);
        element.SetValue(phase, target);
        if (from == target || !element.IsLoaded || !element.IsVisible || (Motion.IsReducedMotion && Motion.GetRespectReducedMotion(element)))
        {
            return;
        }

        element.BeginAnimation(phase, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(milliseconds))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    /// <summary>The checkerboard behind translucent colors.</summary>
    public static Brush Checkerboard(bool dark)
    {
        Color a = dark ? Color.FromRgb(0x3A, 0x3A, 0x3A) : Colors.White;
        Color b = dark ? Color.FromRgb(0x55, 0x55, 0x55) : Color.FromRgb(0xD4, 0xD4, 0xD4);
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(a), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        var squares = new GeometryGroup();
        squares.Children.Add(new RectangleGeometry(new Rect(0, 0, 4, 4)));
        squares.Children.Add(new RectangleGeometry(new Rect(4, 4, 4, 4)));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(b), null, squares));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        brush.Freeze();
        return brush;
    }
}

/// <summary>The kind of glyph of a <see cref="SpinButton"/>.</summary>
internal enum SpinGlyph
{
    Up,
    Down,
    Plus,
    Minus,
}

/// <summary>
/// A spin button of <see cref="NumericUpDown"/>: a repeat button drawn by itself (no template), a chevron or a plus or
/// minus sign in the palette of its owner.
/// </summary>
internal sealed class SpinButton : RepeatButton, IThemed
{
    private readonly FrameworkElement _owner;

    static SpinButton()
    {
        FocusableProperty.OverrideMetadata(typeof(SpinButton), new FrameworkPropertyMetadata(false));
        OverridesDefaultStyleProperty.OverrideMetadata(typeof(SpinButton), new FrameworkPropertyMetadata(true));
    }

    public SpinButton(FrameworkElement owner, SpinGlyph glyph, string name)
    {
        _owner = owner;
        Glyph = glyph;
        Style = new Style(typeof(SpinButton)); // no implicit or theme style: drawn by OnRender
        Template = null;
        Delay = 400;
        Interval = 60;
        Cursor = Cursors.Arrow;
        Automation.AutomationProperties.SetName(this, name);
        NavigationTheme.Watch(this);
    }

    public SpinGlyph Glyph { get; set; }

    /// <summary>The corners of the hover and press background.</summary>
    public CornerRadius Corners { get; set; } = new(4);

    void IThemed.OnThemeChanged() => InvalidateVisual();

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty || e.Property == IsEnabledProperty)
        {
            InvalidateVisual();
        }
    }

    // Without a height it takes the height it is given (the text box's row), asking for none.
    protected override Size MeasureOverride(Size constraint) => new(double.IsNaN(Width) ? 28 : Width, double.IsNaN(Height) ? 0 : Height);

    protected override Size ArrangeOverride(Size arrangeBounds) => arrangeBounds;

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(RenderSize);
        Brush back = !IsEnabled ? Brushes.Transparent
            : IsPressed ? NavigationTheme.Brush(_owner, "NumericUpDown.ButtonPressed", "#E5E7EB", "#4B5563")
            : IsMouseOver ? NavigationTheme.Brush(_owner, "NumericUpDown.ButtonHover", "#F3F4F6", "#374151")
            : Brushes.Transparent;
        dc.DrawGeometry(back, null, Rounded(area, Corners));
        Brush ink = IsEnabled ? NavigationTheme.Brush(_owner, "NumericUpDown.Glyph", "#374151", "#D1D5DB") : NavigationTheme.Brush(_owner, "NumericUpDown.GlyphDisabled", "#C4C8CF", "#4B5563");
        var pen = new Pen(ink, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var c = new Point(area.Width / 2, area.Height / 2);
        double s = Math.Min(4.5, Math.Min(area.Width, area.Height) / 4);
        switch (Glyph)
        {
            case SpinGlyph.Up:
                dc.DrawGeometry(null, pen, Geometry.Parse(FormattableString.Invariant($"M{c.X - s},{c.Y + (s / 2)} L{c.X},{c.Y - (s / 2)} L{c.X + s},{c.Y + (s / 2)}")));
                break;
            case SpinGlyph.Down:
                dc.DrawGeometry(null, pen, Geometry.Parse(FormattableString.Invariant($"M{c.X - s},{c.Y - (s / 2)} L{c.X},{c.Y + (s / 2)} L{c.X + s},{c.Y - (s / 2)}")));
                break;
            case SpinGlyph.Plus:
                dc.DrawLine(pen, new Point(c.X - s - 1, c.Y), new Point(c.X + s + 1, c.Y));
                dc.DrawLine(pen, new Point(c.X, c.Y - s - 1), new Point(c.X, c.Y + s + 1));
                break;
            default:
                dc.DrawLine(pen, new Point(c.X - s - 1, c.Y), new Point(c.X + s + 1, c.Y));
                break;
        }
    }

    internal static Geometry Rounded(Rect r, CornerRadius cr)
    {
        if (r.Width <= 0 || r.Height <= 0)
        {
            return Geometry.Empty;
        }

        double tl = Math.Min(cr.TopLeft, Math.Min(r.Width, r.Height) / 2), tr = Math.Min(cr.TopRight, Math.Min(r.Width, r.Height) / 2);
        double br = Math.Min(cr.BottomRight, Math.Min(r.Width, r.Height) / 2), bl = Math.Min(cr.BottomLeft, Math.Min(r.Width, r.Height) / 2);
        var g = new StreamGeometry();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(new Point(r.Left + tl, r.Top), true, true);
            ctx.LineTo(new Point(r.Right - tr, r.Top), false, false);
            ctx.ArcTo(new Point(r.Right, r.Top + tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(r.Right, r.Bottom - br), false, false);
            ctx.ArcTo(new Point(r.Right - br, r.Bottom), new Size(br, br), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(r.Left + bl, r.Bottom), false, false);
            ctx.ArcTo(new Point(r.Left, r.Bottom - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(r.Left, r.Top + tl), false, false);
            ctx.ArcTo(new Point(r.Left + tl, r.Top), new Size(tl, tl), 0, false, SweepDirection.Clockwise, false, false);
        }

        g.Freeze();
        return g;
    }
}
