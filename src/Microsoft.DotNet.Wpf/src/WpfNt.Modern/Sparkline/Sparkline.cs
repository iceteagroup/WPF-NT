// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays a compact line, area, or bar chart without axes.
/// </summary>
/// <remarks>
/// Samples use absolute units. The newest MaxPoints samples are retained. An optional threshold band shades the
/// region above Threshold; moving the mouse over a different sample raises PointHover.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var chart = new Sparkline { ChartType = SparklineChartType.Area, MaxPoints = 60, ShowLastPoint = true };
/// chart.Values = new double[] { 12, 18, 14, 25, 20 };
/// chart.Push(28);
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Values))]
[DefaultEvent(nameof(PointHover))]
[Description("Compact line, area, or bar chart with a rolling window and optional threshold band.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class Sparkline : VisualControl
{
    internal const double MarkerRadius = 3;
    internal const double ChartPadding = 4;

    /// <summary>Identifies the <see cref="Values"/> property.</summary>
    public static readonly DependencyProperty ValuesProperty = VisualProps.Register<Sparkline, double[]>(nameof(Values), Array.Empty<double>(), VisualProps.Render,
        (s, _, _) => s.DataChanged(), v => v is null || v.All(double.IsFinite), (s, v) => s.Window(v));

    /// <summary>Identifies the <see cref="ChartType"/> property.</summary>
    public static readonly DependencyProperty ChartTypeProperty = VisualProps.Register<Sparkline, SparklineChartType>(nameof(ChartType), SparklineChartType.Line);

    /// <summary>Identifies the <see cref="Tone"/> property.</summary>
    public static readonly DependencyProperty ToneProperty = VisualProps.Register<Sparkline, SparklineTone>(nameof(Tone), SparklineTone.Primary);

    /// <summary>Identifies the <see cref="LineColor"/> property.</summary>
    public static readonly DependencyProperty LineColorProperty = VisualProps.Register<Sparkline, Color>(nameof(LineColor), default);

    /// <summary>Identifies the <see cref="LineWidth"/> property.</summary>
    public static readonly DependencyProperty LineWidthProperty = VisualProps.Register<Sparkline, int>(nameof(LineWidth), 2, validate: v => v >= 1);

    /// <summary>Identifies the <see cref="ShowLastPoint"/> property.</summary>
    public static readonly DependencyProperty ShowLastPointProperty = VisualProps.Register<Sparkline, bool>(nameof(ShowLastPoint), false);

    /// <summary>Identifies the <see cref="Minimum"/> property.</summary>
    public static readonly DependencyProperty MinimumProperty = VisualProps.Register<Sparkline, double?>(nameof(Minimum), null, validate: IsFiniteOrNull);

    /// <summary>Identifies the <see cref="Maximum"/> property.</summary>
    public static readonly DependencyProperty MaximumProperty = VisualProps.Register<Sparkline, double?>(nameof(Maximum), null, validate: IsFiniteOrNull);

    /// <summary>Identifies the <see cref="Threshold"/> property.</summary>
    public static readonly DependencyProperty ThresholdProperty = VisualProps.Register<Sparkline, double?>(nameof(Threshold), null, validate: IsFiniteOrNull);

    /// <summary>Identifies the <see cref="Smooth"/> property.</summary>
    public static readonly DependencyProperty SmoothProperty = VisualProps.Register<Sparkline, bool>(nameof(Smooth), false);

    /// <summary>Identifies the <see cref="MaxPoints"/> property.</summary>
    public static readonly DependencyProperty MaxPointsProperty = VisualProps.Register<Sparkline, int>(nameof(MaxPoints), 30, VisualProps.Render,
        (s, _, _) => s.CoerceValue(ValuesProperty), v => v >= 1);

    /// <summary>Identifies the <see cref="SampleSummaryText"/> property.</summary>
    public static readonly DependencyProperty SampleSummaryTextProperty = VisualProps.Register<Sparkline, string>(nameof(SampleSummaryText), null, VisualProps.None, (s, _, _) => s.UpdateSummary());

    /// <summary>Identifies the <see cref="SamplesSummaryText"/> property.</summary>
    public static readonly DependencyProperty SamplesSummaryTextProperty = VisualProps.Register<Sparkline, string>(nameof(SamplesSummaryText), null, VisualProps.None, (s, _, _) => s.UpdateSummary());

    /// <summary>Identifies the <see cref="NoSamplesText"/> property.</summary>
    public static readonly DependencyProperty NoSamplesTextProperty = VisualProps.Register<Sparkline, string>(nameof(NoSamplesText), null, VisualProps.None, (s, _, _) => s.UpdateSummary());

    private int hoverIndex = -1;
    private SparkGeometry _geometry;

    static Sparkline()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Sparkline), new FrameworkPropertyMetadata(typeof(Sparkline)));
    }

    /// <summary>Initializes an empty, nonfocusable sparkline with a 30-sample rolling window.</summary>
    public Sparkline()
    {
        UpdateSummary();
    }

    #region Events

    /// <summary>Occurs when the pointer enters a different sample's horizontal region.</summary>
    [Category("Action")]
    [Description("Occurs when the pointer enters a different sample, reporting its window index and absolute value.")]
    public event EventHandler<SparklinePointEventArgs> PointHover;

    /// <summary>Raises PointHover with a snapshot of the hovered sample.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnPointHover(SparklinePointEventArgs e) => PointHover?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets a copy of the samples or replaces them, retaining the newest MaxPoints values.</summary>
    /// <exception cref="ArgumentException">A sample is not finite.</exception>
    [Category("Data"), Description("Finite samples in chronological order. Only the newest MaxPoints samples are retained.")]
    [Bindable(true), MergableProperty(false)]
    public double[] Values
    {
        get => (double[])Samples.Clone();
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>Clears the samples, restoring the default Values property.</summary>
    public void ResetValues() => Clear();

    /// <summary>Gets or sets the chart mode. The default is Line.</summary>
    [Category("Appearance"), DefaultValue(SparklineChartType.Line), Description("Draws a line, filled area, or individual bars.")]
    public SparklineChartType ChartType { get => (SparklineChartType)GetValue(ChartTypeProperty); set => SetValue(ChartTypeProperty, value); }

    /// <summary>Gets or sets the semantic color. The default is Primary.</summary>
    [Category("Appearance"), DefaultValue(SparklineTone.Primary), Description("Semantic theme color used when LineColor is empty.")]
    public SparklineTone Tone { get => (SparklineTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Gets or sets a custom chart color. A fully transparent color (the default) uses the theme's Tone color.</summary>
    [Category("Appearance"), Description("Overrides the tone color for the line, area, and last bar. Empty uses the theme.")]
    public Color LineColor { get => (Color)GetValue(LineColorProperty); set => SetValue(LineColorProperty, value); }

    /// <summary>Gets or sets line thickness in pixels. The default is 2.</summary>
    [Category("Appearance"), DefaultValue(2), Description("Line thickness in pixels. Does not change bar width.")]
    public int LineWidth { get => (int)GetValue(LineWidthProperty); set => SetValue(LineWidthProperty, value); }

    /// <summary>Gets or sets whether the last line or area sample has a marker. The default is false.</summary>
    [Category("Appearance"), DefaultValue(false), Description("Marks the newest sample in line and area modes. A single sample always has a marker.")]
    public bool ShowLastPoint { get => (bool)GetValue(ShowLastPointProperty); set => SetValue(ShowLastPointProperty, value); }

    /// <summary>Gets or sets the lower scale bound, or null for automatic scaling.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not finite, or not less than Maximum.</exception>
    [Category("Behavior"), DefaultValue(null), Description("Fixed lower bound in sample units, or null for automatic scaling. Values outside the scale are clipped.")]
    public double? Minimum
    {
        get => (double?)GetValue(MinimumProperty);
        set
        {
            if (value.HasValue && Maximum.HasValue && value >= Maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Minimum must be less than Maximum.");
            }

            SetValue(MinimumProperty, value);
        }
    }

    /// <summary>Gets or sets the upper scale bound, or null for automatic scaling.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not finite, or not greater than Minimum.</exception>
    [Category("Behavior"), DefaultValue(null), Description("Fixed upper bound in sample units, or null for automatic scaling. Values outside the scale are clipped.")]
    public double? Maximum
    {
        get => (double?)GetValue(MaximumProperty);
        set
        {
            if (value.HasValue && Minimum.HasValue && value <= Minimum)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Maximum must be greater than Minimum.");
            }

            SetValue(MaximumProperty, value);
        }
    }

    /// <summary>Gets or sets the absolute level above which a threshold band is drawn, or null to hide it.</summary>
    [Category("Appearance"), DefaultValue(null), Description("Absolute threshold level. Shades the region above it without changing the scale; null hides the band.")]
    public double? Threshold { get => (double?)GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }

    /// <summary>Gets or sets whether line and area paths use smooth curves. The default is false.</summary>
    [Category("Appearance"), DefaultValue(false), Description("Uses smooth curves between samples in line and area modes, without overshooting adjacent values.")]
    public bool Smooth { get => (bool)GetValue(SmoothProperty); set => SetValue(SmoothProperty, value); }

    /// <summary>Gets or sets the positive rolling-window capacity. The default is 30.</summary>
    /// <remarks>Reducing it discards the oldest samples immediately.</remarks>
    [Category("Behavior"), DefaultValue(30), Description("Maximum retained sample count. Reducing it discards the oldest samples immediately.")]
    public int MaxPoints { get => (int)GetValue(MaxPointsProperty); set => SetValue(MaxPointsProperty, value); }

    /// <summary>Gets or sets the localized override for the "{0} sample. Latest value: {1}." text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} sample. Latest value: {1}.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string SampleSummaryText { get => (string)GetValue(SampleSummaryTextProperty); set => SetValue(SampleSummaryTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "{0} samples. Latest value: {1}." text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} samples. Latest value: {1}.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string SamplesSummaryText { get => (string)GetValue(SamplesSummaryTextProperty); set => SetValue(SamplesSummaryTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "No samples." text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “No samples.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string NoSamplesText { get => (string)GetValue(NoSamplesTextProperty); set => SetValue(NoSamplesTextProperty, value); }

    #endregion

    #region Methods

    /// <summary>Appends a sample, discarding the oldest sample when the window is full.</summary>
    /// <param name="value">A finite sample.</param>
    /// <exception cref="ArgumentOutOfRangeException">The value is not finite.</exception>
    public void Push(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Values must be finite.");
        }

        double[] values = Samples;
        int keep = Math.Min(values.Length, MaxPoints - 1);
        var next = new double[keep + 1];
        Array.Copy(values, values.Length - keep, next, 0, keep);
        next[keep] = value;
        SetValue(ValuesProperty, next);
    }

    /// <summary>Removes all samples while preserving scale, style, and rolling-window settings.</summary>
    public void Clear() => SetValue(ValuesProperty, Array.Empty<double>());

    #endregion

    #region Implementation

    /// <summary>The retained samples (not a copy).</summary>
    internal double[] Samples => (double[])GetValue(ValuesProperty) ?? Array.Empty<double>();

    private static bool IsFiniteOrNull(double? value) => !value.HasValue || double.IsFinite(value.Value);

    private double[] Window(double[] samples)
    {
        samples ??= Array.Empty<double>();
        int max = MaxPoints;
        return samples.Length <= max ? samples : samples.Skip(samples.Length - max).ToArray();
    }

    private void DataChanged()
    {
        hoverIndex = -1;
        UpdateSummary();
        InvalidateVisual();
    }

    private void UpdateSummary()
    {
        double[] values = Samples;
        string summary = values.Length == 0
            ? ControlText.Get("SparklineDefaultNoSamplesText", NoSamplesText)
            : VisualPaint.Format(values.Length == 1 ? ControlText.Get("SparklineDefaultSampleSummaryText", SampleSummaryText) : ControlText.Get("SparklineDefaultSamplesSummaryText", SamplesSummaryText),
                values.Length, values[^1].ToString(CultureInfo.CurrentCulture));
        AutomationProperties.SetHelpText(this, summary);
        AutomationProperties.SetName(this, ControlText.Get("SparklineDefaultAccessibleText", null));
    }

    internal static Color ToneColor(DependencyObject e, SparklineTone tone) => tone switch
    {
        SparklineTone.Neutral => ModernTheme.Get(e, "Sparkline.Neutral", "#94A3B8", "#8A96AB"),
        SparklineTone.Success => ModernTheme.Get(e, "Sparkline.Success", "#00B85A", "#22C77F"),
        SparklineTone.Warning => ModernTheme.Get(e, "Sparkline.Warning", "#F59A23", "#F5A83F"),
        SparklineTone.Danger => ModernTheme.Get(e, "Sparkline.Danger", "#FF2938", "#FF5A66"),
        _ => ModernTheme.Get(e, "Sparkline.Primary", "#4F46E5", "#7C75FF"),
    };

    /// <summary>The scaled geometry of a sparkline.</summary>
    internal sealed class SparkGeometry
    {
        public double Left, Right, Top, Bottom, Baseline;
        public Point[] Points = [];
        public Func<double, double> Y = _ => 0;
    }

    /// <summary>Scales the samples into <paramref name="area"/> (sparkline.js _geometry).</summary>
    internal static SparkGeometry LayoutSamples(double[] values, Rect area, SparklineChartType type, double? minimum, double? maximum, double lineWidth)
    {
        double low = values.Length > 0 ? values.Min() : 0, high = values.Length > 0 ? values.Max() : 1;
        if (type != SparklineChartType.Line)
        {
            low = Math.Min(0, low);
            high = Math.Max(0, high);
        }

        if (minimum.HasValue)
        {
            low = minimum.Value;
        }

        if (maximum.HasValue)
        {
            high = maximum.Value;
        }

        if (high <= low)
        {
            double center = minimum ?? maximum ?? low;
            double delta = Math.Max(Math.Abs(center) * 0.05, 1);
            low = minimum ?? Math.Max(-double.MaxValue, center - delta);
            high = maximum ?? Math.Min(double.MaxValue, center + delta);
        }

        double inset = Math.Max(ChartPadding, Math.Max(lineWidth / 2, MarkerRadius));
        double left = area.Left + Math.Min(area.Width / 2, inset), top = area.Top + Math.Min(area.Height / 2, inset);
        double right = area.Right - Math.Min(area.Width / 2, inset), bottom = area.Bottom - Math.Min(area.Height / 2, inset);
        double scale = Math.Max(Math.Abs(low), Math.Abs(high));
        if (scale == 0)
        {
            scale = 1;
        }

        double lo = low / scale, span = (high / scale) - lo;
        double Y(double v)
        {
            double ratio = span > 0 ? ((Math.Clamp(v, low, high) / scale) - lo) / span : 0.5;
            return bottom - (ratio * (bottom - top));
        }

        int count = values.Length;
        bool bars = type == SparklineChartType.Bar;
        var points = new Point[count];
        for (int i = 0; i < count; i++)
        {
            double fraction = bars ? (i + 0.5) / count : count == 1 ? 0.5 : (double)i / (count - 1);
            points[i] = new Point(left + (fraction * (right - left)), Y(values[i]));
        }

        return new SparkGeometry { Left = left, Right = right, Top = top, Bottom = bottom, Points = points, Baseline = Y(0), Y = Y };
    }

    /// <summary>Adds a line through the points to a figure (already started at points[0]), with horizontal-tangent Bézier segments when smooth.</summary>
    internal static void AddLine(StreamGeometryContext context, IReadOnlyList<Point> points, bool smooth)
    {
        for (int i = 1; i < points.Count; i++)
        {
            Point a = points[i - 1], b = points[i];
            if (smooth)
            {
                double mid = (a.X + b.X) / 2;
                context.BezierTo(new Point(mid, a.Y), new Point(mid, b.Y), b, true, true);
            }
            else
            {
                context.LineTo(b, true, true);
            }
        }
    }

    /// <summary>Paints a sparkline into <paramref name="area"/> and returns its geometry.</summary>
    internal static SparkGeometry PaintSparkline(DrawingContext dc, DependencyObject owner, Rect area, double[] values, SparklineChartType type, Color color, int lineWidth,
        bool showLastPoint, double? minimum, double? maximum, double? threshold, bool smooth)
    {
        SparkGeometry geo = LayoutSamples(values, area, type, minimum, maximum, lineWidth);
        Point[] points = geo.Points;
        if (values.Length > 0 && threshold.HasValue)
        {
            Color band = ModernTheme.Get(owner, "Sparkline.Threshold", "#F59A23", "#F5A83F");
            double y = geo.Y(threshold.Value);
            dc.DrawRectangle(ModernTheme.Brush(VisualPaint.Alpha(band, 0.12)), null, new Rect(geo.Left, geo.Top, Math.Max(0, geo.Right - geo.Left), Math.Max(0, y - geo.Top)));
        }

        if (points.Length > 0 && type == SparklineChartType.Bar)
        {
            double slot = (geo.Right - geo.Left) / points.Length, barWidth = slot * 0.7;
            Color muted = ModernTheme.Get(owner, "Sparkline.Muted", "#CBD0DF", "#4A5163");
            for (int i = 0; i < points.Length; i++)
            {
                Point p = points[i];
                Rect bar = new(p.X - (barWidth / 2), Math.Min(p.Y, geo.Baseline), barWidth, Math.Abs(p.Y - geo.Baseline));
                VisualPaint.FillRound(dc, i == points.Length - 1 ? color : muted, bar, 1);
            }
        }
        else if (points.Length > 0)
        {
            Point last = points[^1];
            if (type == SparklineChartType.Area && points.Length > 1)
            {
                var fill = new StreamGeometry();
                using (StreamGeometryContext c = fill.Open())
                {
                    c.BeginFigure(points[0], true, true);
                    AddLine(c, points, smooth);
                    c.LineTo(new Point(last.X, geo.Baseline), true, false);
                    c.LineTo(new Point(points[0].X, geo.Baseline), true, false);
                }

                fill.Freeze();
                dc.DrawGeometry(ModernTheme.Brush(VisualPaint.Alpha(color, 0.18)), null, fill);
            }

            if (points.Length > 1)
            {
                var line = new StreamGeometry();
                using (StreamGeometryContext c = line.Open())
                {
                    c.BeginFigure(points[0], false, false);
                    AddLine(c, points, smooth);
                }

                line.Freeze();
                dc.DrawGeometry(null, VisualPaint.Pen(color, lineWidth, PenLineCap.Round), line);
            }

            if (showLastPoint || points.Length == 1)
            {
                VisualPaint.FillEllipse(dc, color, new Rect(last.X - MarkerRadius, last.Y - MarkerRadius, MarkerRadius * 2, MarkerRadius * 2));
            }
        }

        return geo;
    }

    protected override Size MeasureOverride(Size constraint) => new(
        double.IsInfinity(constraint.Width) ? 140 : Math.Min(140, constraint.Width),
        double.IsInfinity(constraint.Height) ? 48 : Math.Min(48, constraint.Height));

    protected override void Paint(DrawingContext dc)
    {
        Color color = LineColor.A == 0 ? ToneColor(this, Tone) : LineColor;
        _geometry = PaintSparkline(dc, this, new Rect(0, 0, ActualWidth, ActualHeight), Samples, ChartType, color, LineWidth, ShowLastPoint, Minimum, Maximum, Threshold, Smooth);
    }

    /// <summary>The sample index under a local x coordinate (sparkline.js _hitIndex), or -1.</summary>
    internal int HitIndex(double x)
    {
        double[] values = Samples;
        SparkGeometry geo = _geometry ?? LayoutSamples(values, new Rect(0, 0, ActualWidth, ActualHeight), ChartType, Minimum, Maximum, LineWidth);
        int count = values.Length;
        if (count == 0 || geo.Right <= geo.Left)
        {
            return -1;
        }

        double fraction = Math.Clamp((x - geo.Left) / (geo.Right - geo.Left), 0, 1);
        return ChartType == SparklineChartType.Bar ? Math.Min(count - 1, (int)Math.Floor(fraction * count)) : (int)Math.Round(fraction * (count - 1));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsEnabled)
        {
            return;
        }

        int index = HitIndex(e.GetPosition(this).X);
        if (index < 0 || index == hoverIndex)
        {
            return;
        }

        hoverIndex = index;
        OnPointHover(new SparklinePointEventArgs(index, Samples[index]));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        hoverIndex = -1;
    }

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
    }

    #endregion
}
