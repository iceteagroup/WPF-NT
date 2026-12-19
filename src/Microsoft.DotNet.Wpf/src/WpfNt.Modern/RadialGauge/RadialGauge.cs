// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays a read-only circular capacity gauge with absolute tone thresholds.
/// </summary>
/// <remarks>
/// Values outside the range remain available as text; only the painted fill is clamped.
/// Thresholds use the same nonnegative absolute boundaries as MeterBar, even when Minimum is negative.
/// The sweep and the centered text are fitted to the control (including the round stroke caps); in Arc mode a small
/// marker shows the end point. Value changes animate (0.3 s) when Animated.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var gauge = new RadialGauge { Value = 81, Shape = RadialGaugeShape.Arc, Label = "MEMORY" };
/// gauge.Thresholds.Add(new MeterThreshold(75, MeterTone.Warning));
/// gauge.Thresholds.Add(new MeterThreshold(90, MeterTone.Danger));
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Value))]
[DefaultEvent(nameof(ValueChanged))]
[Description("Circular capacity gauge with absolute tone thresholds.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class RadialGauge : VisualControl
{
    /// <summary>Identifies the <see cref="Value"/> property.</summary>
    public static readonly DependencyProperty ValueProperty = VisualProps.Register<RadialGauge, double>(nameof(Value), 0d, VisualProps.Render, (g, o, n) => g.OnValueChanged(o, n), double.IsFinite);

    /// <summary>Identifies the <see cref="Minimum"/> property.</summary>
    public static readonly DependencyProperty MinimumProperty = VisualProps.Register<RadialGauge, double>(nameof(Minimum), 0d, validate: double.IsFinite);

    /// <summary>Identifies the <see cref="Maximum"/> property.</summary>
    public static readonly DependencyProperty MaximumProperty = VisualProps.Register<RadialGauge, double>(nameof(Maximum), 100d, validate: double.IsFinite);

    /// <summary>Identifies the <see cref="Shape"/> property.</summary>
    public static readonly DependencyProperty ShapeProperty = VisualProps.Register<RadialGauge, RadialGaugeShape>(nameof(Shape), RadialGaugeShape.Ring);

    /// <summary>Identifies the <see cref="Thickness"/> property.</summary>
    public static readonly DependencyProperty ThicknessProperty = VisualProps.Register<RadialGauge, int>(nameof(Thickness), 8, validate: v => v >= 1);

    /// <summary>Identifies the <see cref="Tone"/> property.</summary>
    public static readonly DependencyProperty ToneProperty = VisualProps.Register<RadialGauge, MeterTone>(nameof(Tone), MeterTone.Primary);

    /// <summary>Identifies the <see cref="Label"/> property.</summary>
    public static readonly DependencyProperty LabelProperty = VisualProps.Register<RadialGauge, string>(nameof(Label), "", coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="ValueFormat"/> property.</summary>
    public static readonly DependencyProperty ValueFormatProperty = VisualProps.Register<RadialGauge, string>(nameof(ValueFormat), "{3:P0}", validate: IsValidFormat, coerce: (_, v) => v ?? "{3:P0}");

    /// <summary>Identifies the <see cref="ShowValue"/> property.</summary>
    public static readonly DependencyProperty ShowValueProperty = VisualProps.Register<RadialGauge, bool>(nameof(ShowValue), true);

    /// <summary>Identifies the <see cref="Animated"/> property.</summary>
    public static readonly DependencyProperty AnimatedProperty = VisualProps.Register<RadialGauge, bool>(nameof(Animated), false);

    /// <summary>Identifies the <see cref="StartAngle"/> property (unset: -90 for Ring, 180 for Arc).</summary>
    public static readonly DependencyProperty StartAngleProperty = VisualProps.Register<RadialGauge, int>(nameof(StartAngle), -90);

    /// <summary>Identifies the <see cref="SweepAngle"/> property (unset: 360 for Ring, 180 for Arc).</summary>
    public static readonly DependencyProperty SweepAngleProperty = VisualProps.Register<RadialGauge, int>(nameof(SweepAngle), 360, validate: v => v is >= 1 and <= 360);

    private readonly VisualAnimation _animation;
    private double _animationFrom;

    static RadialGauge()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(RadialGauge), new FrameworkPropertyMetadata(typeof(RadialGauge)));
    }

    /// <summary>Initializes a nonfocusable gauge with a range of zero to one hundred.</summary>
    public RadialGauge()
    {
        _animation = new VisualAnimation(this, 300);
        Thresholds.Changed += (_, _) => InvalidateVisual();
    }

    #region Events

    /// <summary>Occurs after Value changes.</summary>
    [Category("Property Changed"), Description("Occurs after Value changes.")]
    public event EventHandler ValueChanged;

    /// <summary>Occurs after ValueChanged for each crossed boundary, in traversal order.</summary>
    [Category("Action"), Description("Occurs for every absolute threshold crossed by Value.")]
    public event EventHandler<MeterThresholdEventArgs> ThresholdCrossed;

    /// <summary>Raises ValueChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);

    /// <summary>Raises ThresholdCrossed.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnThresholdCrossed(MeterThresholdEventArgs e) => ThresholdCrossed?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets the finite absolute value. The default is zero.</summary>
    [DefaultValue(0d), Bindable(true), Category("Data"), Description("The finite absolute value.")]
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Gets or sets the finite lower bound, strictly less than Maximum.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not less than Maximum.</exception>
    [DefaultValue(0d), Category("Data"), Description("The finite lower range bound.")]
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set
        {
            if (value >= Maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(MinimumProperty, value);
        }
    }

    /// <summary>Gets or sets the finite upper bound, strictly greater than Minimum.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not greater than Minimum.</exception>
    [DefaultValue(100d), Category("Data"), Description("The finite upper range bound.")]
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set
        {
            if (value <= Minimum)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(MaximumProperty, value);
        }
    }

    /// <summary>Gets or sets the ring or arc layout. Uncustomized angles follow the shape.</summary>
    [DefaultValue(RadialGaugeShape.Ring), Category("Appearance"), Description("The ring or arc layout.")]
    public RadialGaugeShape Shape { get => (RadialGaugeShape)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    /// <summary>Gets or sets stroke thickness in pixels; the renderer caps it to fit small gauges.</summary>
    [DefaultValue(8), Category("Appearance"), Description("The stroke thickness in pixels.")]
    public int Thickness { get => (int)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    /// <summary>Gets or sets the tone used when no threshold matches.</summary>
    [DefaultValue(MeterTone.Primary), Category("Appearance"), Description("The tone used when no threshold matches.")]
    public MeterTone Tone { get => (MeterTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Gets or sets the plain-text label beneath the value.</summary>
    [DefaultValue(""), Category("Appearance"), Description("The plain-text label beneath the value.")]
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    /// <summary>Gets or sets a composite format using Value, Minimum, Maximum, and the range fraction.</summary>
    [DefaultValue("{3:P0}"), Category("Appearance"), Description("Composite format: {0}=Value, {1}=Minimum, {2}=Maximum, {3}=range fraction.")]
    public string ValueFormat { get => (string)GetValue(ValueFormatProperty); set => SetValue(ValueFormatProperty, value); }

    /// <summary>Gets or sets whether the formatted center value is visible.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Whether the center value is visible.")]
    public bool ShowValue { get => (bool)GetValue(ShowValueProperty); set => SetValue(ShowValueProperty, value); }

    /// <summary>Gets or sets whether value updates animate, respecting reduced-motion preferences.</summary>
    [DefaultValue(false), Category("Behavior"), Description("Whether value updates animate, respecting reduced motion.")]
    public bool Animated { get => (bool)GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }

    /// <summary>Gets or sets the angle. Clockwise degrees from three o’clock; defaults to -90 for Ring and 180 for Arc.</summary>
    [Category("Appearance"), Description("The clockwise start angle in degrees from three o’clock.")]
    public int StartAngle
    {
        get => IsSet(StartAngleProperty) ? (int)GetValue(StartAngleProperty) : Shape == RadialGaugeShape.Ring ? -90 : 180;
        set => SetValue(StartAngleProperty, value);
    }

    /// <summary>Gets or sets the angle. Clockwise sweep from 1 through 360 degrees; defaults to 360 for Ring and 180 for Arc.</summary>
    [Category("Appearance"), Description("The clockwise sweep from 1 to 360 degrees.")]
    public int SweepAngle
    {
        get => IsSet(SweepAngleProperty) ? (int)GetValue(SweepAngleProperty) : Shape == RadialGaugeShape.Ring ? 360 : 180;
        set => SetValue(SweepAngleProperty, value);
    }

    /// <summary>Gets the observed collection of absolute tone boundaries shared with MeterBar.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [Category("Data"), Description("The observed collection of absolute tone boundaries.")]
    public MeterThresholdCollection Thresholds { get; } = new MeterThresholdCollection();

    /// <summary>Gets the effective tone after applying thresholds.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public MeterTone CurrentTone => Thresholds.Where(t => t.From <= Value).OrderBy(t => t.From).LastOrDefault()?.Tone ?? Tone;

    /// <summary>Gets the formatted value using the current culture.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ValueText => string.Format(CultureInfo.CurrentCulture, ValueFormat, Value, Minimum, Maximum, Fraction);

    #endregion

    #region Implementation

    private bool IsSet(DependencyProperty property) => DependencyPropertyHelper.GetValueSource(this, property).BaseValueSource != BaseValueSource.Default;

    private static bool IsValidFormat(string format)
    {
        if (format is null)
        {
            return true;
        }

        try
        {
            _ = string.Format(CultureInfo.CurrentCulture, format, 0d, 0d, 100d, 0d);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private double Fraction => FractionOf(Value, Minimum, Maximum);

    private void OnValueChanged(double old, double value)
    {
        MeterThresholdEventArgs[] crossings = Thresholds.Where(t => value > old ? old < t.From && t.From <= value : value < t.From && t.From <= old)
            .OrderBy(t => value > old ? t.From : -t.From)
            .Select(t => new MeterThresholdEventArgs(t.From, t.Tone, old, value)).ToArray();
        if (Animated)
        {
            _animationFrom = _animation.IsRunning ? _animation.Interpolate(_animationFrom, FractionOf(old, Minimum, Maximum)) : FractionOf(old, Minimum, Maximum);
            _animation.Start();
        }

        OnValueChanged(EventArgs.Empty);
        foreach (MeterThresholdEventArgs crossing in crossings)
        {
            OnThresholdCrossed(crossing);
        }
    }

    internal static Color ToneColor(DependencyObject e, MeterTone tone) => tone switch
    {
        MeterTone.Neutral => ModernTheme.Get(e, "RadialGauge.Neutral", "#94A3B8", "#8A96AB"),
        MeterTone.Success => ModernTheme.Get(e, "RadialGauge.Success", "#00B85A", "#22C77F"),
        MeterTone.Warning => ModernTheme.Get(e, "RadialGauge.Warning", "#F59A23", "#F5A83F"),
        MeterTone.Danger => ModernTheme.Get(e, "RadialGauge.Danger", "#FF2938", "#FF5A66"),
        _ => ModernTheme.Get(e, "RadialGauge.Primary", "#4F46E5", "#7C75FF"),
    };

    private double DisplayedFraction => _animation.IsRunning ? _animation.Interpolate(_animationFrom, Fraction) : Fraction;

    /// <summary>A clamped fraction without overflowing extreme finite ranges.</summary>
    internal static double FractionOf(double value, double minimum, double maximum)
    {
        double scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
        if (scale == 0)
        {
            scale = 1;
        }

        double span = (maximum / scale) - (minimum / scale);
        return span > 0 ? Math.Clamp(((Math.Clamp(value, minimum, maximum) / scale) - (minimum / scale)) / span, 0, 1) : 0;
    }

    /// <summary>The geometry fitting the sweep and the centered text into a rectangle.</summary>
    internal readonly record struct GaugeGeometry(double CX, double CY, double Radius, double Stroke, double Start, double Sweep)
    {
        public Point Point(double angle)
        {
            double a = angle * Math.PI / 180;
            return new Point(CX + (Math.Cos(a) * Radius), CY + (Math.Sin(a) * Radius));
        }
    }

    internal static GaugeGeometry Fit(Rect area, int startAngle, int sweepAngle, double thickness)
    {
        double start = ((startAngle % 360) + 360) % 360;
        double sweep = Math.Clamp(sweepAngle, 1, 360);
        static Point Unit(double angle) => new(Math.Cos(angle * Math.PI / 180), Math.Sin(angle * Math.PI / 180));
        List<Point> points = [Unit(start), Unit(start + sweep), new Point(-0.65, -0.3), new Point(0.65, 0.42)];
        for (int angle = 0; angle < 360; angle += 90)
        {
            if ((((angle - start) % 360) + 360) % 360 <= sweep)
            {
                points.Add(Unit(angle));
            }
        }

        double left = points.Min(p => p.X), right = points.Max(p => p.X), top = points.Min(p => p.Y), bottom = points.Max(p => p.Y);
        double stroke = Math.Min(thickness, Math.Min(area.Width, area.Height) / 4);
        double pad = (stroke / 2) + 1;
        double radius = Math.Max(0, Math.Min((area.Width - (pad * 2)) / (right - left), (area.Height - (pad * 2)) / (bottom - top)));
        double cx = area.X + ((area.Width - (radius * (right + left))) / 2), cy = area.Y + ((area.Height - (radius * (bottom + top))) / 2);
        return new GaugeGeometry(cx, cy, radius, stroke, start, sweep);
    }

    /// <summary>An arc stroke geometry (clockwise from <paramref name="start"/> by <paramref name="sweep"/> degrees).</summary>
    internal static Geometry Arc(Point center, double radius, double start, double sweep)
    {
        sweep = Math.Clamp(sweep, 0, 360);
        if (sweep >= 359.999)
        {
            var circle = new EllipseGeometry(center, radius, radius);
            circle.Freeze();
            return circle;
        }

        static Point At(Point c, double r, double angle) => new(c.X + (Math.Cos(angle * Math.PI / 180) * r), c.Y + (Math.Sin(angle * Math.PI / 180) * r));
        var g = new StreamGeometry();
        using (StreamGeometryContext context = g.Open())
        {
            context.BeginFigure(At(center, radius, start), false, false);
            context.ArcTo(At(center, radius, start + sweep), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }

        g.Freeze();
        return g;
    }

    /// <summary>Paints a gauge (track, fill, arc end marker, value and label) into <paramref name="area"/>.</summary>
    internal static void PaintGauge(DrawingContext dc, Control owner, Rect area, double fraction, int startAngle, int sweepAngle, double thickness,
        Color gauge, bool arcMarker, string valueText, string label)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        GaugeGeometry geo = Fit(area, startAngle, sweepAngle, thickness);
        if (geo.Radius <= 0)
        {
            return;
        }

        Point center = new(geo.CX, geo.CY);
        Color track = ModernTheme.Get(owner, "RadialGauge.Track", "#E4E7EF", "#343A46");
        PenLineCap cap = geo.Sweep >= 360 ? PenLineCap.Flat : PenLineCap.Round;
        dc.DrawGeometry(null, VisualPaint.Pen(track, geo.Stroke, cap), Arc(center, geo.Radius, geo.Start, geo.Sweep));
        if (fraction > 0)
        {
            dc.DrawGeometry(null, VisualPaint.Pen(gauge, geo.Stroke, PenLineCap.Round), Arc(center, geo.Radius, geo.Start, geo.Sweep * fraction));
            if (arcMarker && fraction < 1)
            {
                Point end = geo.Point(geo.Start + (geo.Sweep * fraction));
                double r = geo.Stroke * 0.35;
                dc.DrawEllipse(ModernTheme.Brush(track), VisualPaint.Pen(gauge, geo.Stroke * 0.25), end, r, r);
            }
        }

        bool hasLabel = !string.IsNullOrEmpty(label);
        double valueSize = Math.Min(24, geo.Radius * 0.52), labelSize = Math.Min(10, geo.Radius * 0.23);
        double available = Math.Max(0, (geo.Radius - (geo.Stroke / 2)) * 1.5);
        if (valueText is not null && valueSize >= 4)
        {
            VisualFont font = Fitted(owner, VisualPaint.UIFont(owner, valueSize), valueText, available);
            VisualPaint.TextAt(dc, owner, valueText, font, geo.CX, geo.CY + (hasLabel ? 0 : valueSize * 0.33), ModernTheme.Get(owner, "RadialGauge.Value", "#14223B", "#E6EAF2"), TextAlignment.Center);
        }

        if (hasLabel && labelSize >= 4)
        {
            VisualFont font = Fitted(owner, VisualPaint.MonoFont(labelSize), label, available);
            VisualPaint.TextAt(dc, owner, label, font, geo.CX, geo.CY + (valueText is not null ? labelSize * 1.65 : labelSize * 0.33), ModernTheme.Get(owner, "RadialGauge.Label", "#8491AA", "#8D99AE"), TextAlignment.Center);
        }
    }

    private static VisualFont Fitted(Visual visual, VisualFont font, string text, double width)
    {
        // SVG squeezes long text with textLength; reduce the size instead.
        double measured = VisualPaint.Measure(visual, text, font).Width;
        return measured > width && measured > 0 && width > 0 ? font.With(Math.Max(4, font.Size * width / measured)) : font;
    }

    protected override Size MeasureOverride(Size constraint) => new(
        double.IsInfinity(constraint.Width) ? 140 : Math.Min(140, constraint.Width),
        double.IsInfinity(constraint.Height) ? 140 : Math.Min(140, constraint.Height));

    protected override void Paint(DrawingContext dc)
    {
        Thickness padding = Padding;
        Rect area = new(padding.Left, padding.Top, Math.Max(0, ActualWidth - padding.Left - padding.Right), Math.Max(0, ActualHeight - padding.Top - padding.Bottom));
        PaintGauge(dc, this, area, DisplayedFraction, StartAngle, SweepAngle, Thickness, ToneColor(this, CurrentTone), Shape == RadialGaugeShape.Arc,
            ShowValue ? ValueText : null, Label);
    }

    #endregion
}

/// <summary>Specifies the default geometry of a radial gauge.</summary>
public enum RadialGaugeShape
{
    /// <summary>A full circle starting at twelve o’clock.</summary>
    Ring,

    /// <summary>An upper semicircle starting at nine o’clock.</summary>
    Arc,
}
