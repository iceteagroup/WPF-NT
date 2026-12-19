// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Represents a read-only column that shows a small trend chart of the cell value: a <c>double[]</c> or any list of
/// numbers.
/// </summary>
/// <example>
/// <code>
/// grid.Columns.Add(new DataGridViewSparklineColumn { DataPropertyName = "Trend", ChartType = SparklineChartType.Area });
/// </code>
/// </example>
public partial class DataGridViewSparklineColumn : DataGridViewVisualColumn
{
    // The renderer's SVG: a 92x30 plot in a "-2 -2 96 34" view box stretched over the cell (height 34).
    private const double PlotWidth = 92, PlotHeight = 30, ViewWidth = 96, ViewHeight = 34;

    /// <summary>Identifies the <see cref="ChartType"/> dependency property.</summary>
    public static readonly DependencyProperty ChartTypeProperty = DependencyProperty.Register(
        nameof(ChartType), typeof(SparklineChartType), typeof(DataGridViewSparklineColumn), new PropertyMetadata(SparklineChartType.Line, OnChanged), v => Enum.IsDefined((SparklineChartType)v));

    /// <summary>Identifies the <see cref="Tone"/> dependency property.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(SparklineTone), typeof(DataGridViewSparklineColumn), new PropertyMetadata(SparklineTone.Primary, OnChanged), v => Enum.IsDefined((SparklineTone)v));

    /// <summary>Identifies the <see cref="ToneMember"/> dependency property.</summary>
    public static readonly DependencyProperty ToneMemberProperty = DependencyProperty.Register(
        nameof(ToneMember), typeof(string), typeof(DataGridViewSparklineColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="ShowValue"/> dependency property.</summary>
    public static readonly DependencyProperty ShowValueProperty = DependencyProperty.Register(
        nameof(ShowValue), typeof(bool), typeof(DataGridViewSparklineColumn), new PropertyMetadata(false, OnChanged));

    /// <summary>Identifies the <see cref="ValueMember"/> dependency property.</summary>
    public static readonly DependencyProperty ValueMemberProperty = DependencyProperty.Register(
        nameof(ValueMember), typeof(string), typeof(DataGridViewSparklineColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="ValueFormat"/> dependency property.</summary>
    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat), typeof(string), typeof(DataGridViewSparklineColumn), new PropertyMetadata("{0:N0}", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="Minimum"/> dependency property.</summary>
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double?), typeof(DataGridViewSparklineColumn), new PropertyMetadata(null, OnChanged), v => v is null || (v is double d && double.IsFinite(d)));

    /// <summary>Identifies the <see cref="Maximum"/> dependency property.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double?), typeof(DataGridViewSparklineColumn), new PropertyMetadata(null, OnChanged), v => v is null || (v is double d && double.IsFinite(d)));

    /// <summary>Identifies the <see cref="TrendAccessibleText"/> dependency property.</summary>
    public static readonly DependencyProperty TrendAccessibleTextProperty = DependencyProperty.Register(
        nameof(TrendAccessibleText), typeof(string), typeof(DataGridViewSparklineColumn), new PropertyMetadata(null, OnChanged));

    /// <summary>Gets or sets the chart type: line, area or bar.</summary>
    [DefaultValue(SparklineChartType.Line), Category("Appearance"), Description("Chart type: line, area or bar.")]
    public SparklineChartType ChartType
    {
        get => (SparklineChartType)GetValue(ChartTypeProperty);
        set
        {
            GridVisualData.ValidateEnum(value);
            SetValue(ChartTypeProperty, value);
        }
    }

    /// <summary>Gets or sets the color of the chart.</summary>
    [DefaultValue(SparklineTone.Primary), Category("Appearance"), Description("Color of the chart.")]
    public SparklineTone Tone
    {
        get => (SparklineTone)GetValue(ToneProperty);
        set
        {
            GridVisualData.ValidateEnum(value);
            SetValue(ToneProperty, value);
        }
    }

    /// <summary>Gets or sets the property path of a per-row tone.</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of a per-row tone.")]
    public string ToneMember
    {
        get => (string)GetValue(ToneMemberProperty);
        set => SetValue(ToneMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets whether the last value is shown after the chart.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether the last value is shown after the chart.")]
    public bool ShowValue
    {
        get => (bool)GetValue(ShowValueProperty);
        set => SetValue(ShowValueProperty, value);
    }

    /// <summary>
    /// Gets or sets the property path of the text shown after the chart (e.g. "+14%"); empty formats the last value
    /// with <see cref="ValueFormat"/>. Shown when <see cref="ShowValue"/> is true.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the text shown after the chart.")]
    public string ValueMember
    {
        get => (string)GetValue(ValueMemberProperty);
        set => SetValue(ValueMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets the composite format of the shown value.</summary>
    [DefaultValue("{0:N0}"), Category("Appearance"), Description("Composite format of the shown value.")]
    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set
        {
            value ??= "";
            _ = string.Format(CultureInfo.CurrentCulture, value, 0d);
            SetValue(ValueFormatProperty, value);
        }
    }

    /// <summary>Gets or sets a fixed lower bound of the scale (null: from the values).</summary>
    [DefaultValue(null), Category("Appearance"), Description("Fixed lower bound of the scale.")]
    public double? Minimum
    {
        get => (double?)GetValue(MinimumProperty);
        set
        {
            if (value.HasValue && (!double.IsFinite(value.Value) || (Maximum.HasValue && value.Value >= Maximum.Value)))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(MinimumProperty, value);
        }
    }

    /// <summary>Gets or sets a fixed upper bound of the scale (null: from the values).</summary>
    [DefaultValue(null), Category("Appearance"), Description("Fixed upper bound of the scale.")]
    public double? Maximum
    {
        get => (double?)GetValue(MaximumProperty);
        set
        {
            if (value.HasValue && (!double.IsFinite(value.Value) || (Minimum.HasValue && value.Value <= Minimum.Value)))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(MaximumProperty, value);
        }
    }

    /// <summary>Gets or sets the accessible description of the trend.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Accessible description of the trend.")]
    public string TrendAccessibleText
    {
        get => (string)GetValue(TrendAccessibleTextProperty);
        set => SetValue(TrendAccessibleTextProperty, value);
    }

    private protected override Type CellType => typeof(DataGridViewSparklineCell);

    private protected override DataGridViewVisualCell CreateCell() => new DataGridViewSparklineCell();

    /// <inheritdoc/>
    public override object Clone()
    {
        var clone = (DataGridViewSparklineColumn)base.Clone();
        clone.ChartType = ChartType;
        clone.Tone = Tone;
        clone.ToneMember = ToneMember;
        clone.ShowValue = ShowValue;
        clone.ValueMember = ValueMember;
        clone.ValueFormat = ValueFormat;
        clone.Minimum = Minimum;
        clone.Maximum = Maximum;
        clone.TrendAccessibleText = TrendAccessibleText;
        return clone;
    }

    /// <summary>The finite values of a cell value (a double[] or any list of numbers).</summary>
    internal static double[] Values(object value) => value switch
    {
        double[] samples => samples.Where(double.IsFinite).ToArray(),
        IEnumerable list and not string => list.Cast<object>().Select(v => GridVisualData.Number(v, double.NaN)).Where(double.IsFinite).ToArray(),
        _ => [],
    };

    /// <summary>The plot geometry of the web renderer: points in a width x height box and the zero baseline.</summary>
    internal static (Point[] Points, double Baseline) Geometry(double[] values, double? minimum, double? maximum, double width, double height, string type, bool rtl)
    {
        if (values.Length == 0)
        {
            return ([], height);
        }

        double low = values.Min(), high = values.Max();
        if (type != "line")
        {
            low = Math.Min(low, 0);
            high = Math.Max(high, 0);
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

        double scale = Math.Max(Math.Abs(low), Math.Abs(high));
        if (scale == 0)
        {
            scale = 1;
        }

        double span = (high / scale) - (low / scale);
        double Y(double value)
        {
            double ratio = span > 0 ? ((Math.Max(low, Math.Min(high, value)) / scale) - (low / scale)) / span : 0.5;
            return height * (1 - ratio);
        }

        var points = new Point[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            double fraction = type == "bar" ? (i + 0.5) / values.Length : values.Length == 1 ? 0.5 : (double)i / (values.Length - 1);
            points[i] = new Point((rtl ? 1 - fraction : fraction) * width, Y(values[i]));
        }

        return (points, Y(0));
    }

    private (double[] Values, string Type, SparklineTone Tone, string Text) Data(GridVisualContext c)
    {
        double[] values = Values(c.Value);
        SparklineTone tone = GridVisualData.Tone(c.Member(ToneMember), Tone);
        string text = !ShowValue ? ""
            : ValueMember.Length > 0 ? GridVisualData.Text(c.Member(ValueMember))
            : values.Length > 0 ? string.Format(CultureInfo.CurrentCulture, ValueFormat, values[^1]) : "";
        return (values, ChartType.ToString().ToLowerInvariant(), tone, text);
    }

    internal override Size MeasureCell(GridVisualContext c)
    {
        (_, _, _, string text) = Data(c);
        (Typeface detail, double detailSize) = GridVisualPaint.Detail(c.Cell);
        double textWidth = text.Length > 0 ? Math.Ceiling(GridVisualPaint.Width(c.Cell, text, detail, detailSize)) + 8 : 0;
        return new Size(PlotWidth + textWidth, ViewHeight);
    }

    internal override void RenderCell(DrawingContext dc, GridVisualContext c)
    {
        (double[] values, string type, SparklineTone tone, string text) = Data(c);
        Color color = GridVisualPaint.Tone(c.Cell, tone.ToString());
        if (!c.Enabled)
        {
            color = ModernTheme.WithOpacity(color, 0.5);
        }

        (Typeface detail, double detailSize) = GridVisualPaint.Detail(c.Cell);
        double textWidth = text.Length > 0 ? Math.Ceiling(GridVisualPaint.Width(c.Cell, text, detail, detailSize)) : 0;

        // The SVG takes the remaining width (flex: 1, at least 16 px) and 34 px of height; the value follows (gap 8).
        double width = Math.Max(16, c.Bounds.Width - (textWidth > 0 ? textWidth + 8 : 0));
        double viewHeight = Math.Max(12, Math.Min(ViewHeight, c.Bounds.Height));
        var box = new Rect(c.Bounds.X, c.Bounds.Y + ((c.Bounds.Height - viewHeight) / 2), width, viewHeight);
        double sx = box.Width / ViewWidth, sy = box.Height / ViewHeight;
        Point Map(Point p) => new(box.X + ((p.X + 2) * sx), box.Y + ((p.Y + 2) * sy));

        (Point[] points, double baseline) = Geometry(values, Minimum, Maximum, PlotWidth, PlotHeight, type, rtl: false);
        if (points.Length > 0)
        {
            if (type == "bar")
            {
                double barWidth = PlotWidth / points.Length * 0.7;
                SolidColorBrush muted = ModernTheme.Brush(GridVisualPaint.Neutral(c.Cell));
                for (int i = 0; i < points.Length; i++)
                {
                    Point a = Map(new Point(points[i].X - (barWidth / 2), Math.Min(points[i].Y, baseline)));
                    Point b = Map(new Point(points[i].X + (barWidth / 2), Math.Max(points[i].Y, baseline)));
                    dc.DrawRectangle(i == points.Length - 1 ? ModernTheme.Brush(color) : muted, null, new Rect(a.X, a.Y, Math.Max(0.5, b.X - a.X), Math.Max(0.5, b.Y - a.Y)));
                }
            }
            else
            {
                Point[] mapped = points.Select(Map).ToArray();
                if (mapped.Length > 1)
                {
                    if (type == "area")
                    {
                        var area = new StreamGeometry();
                        using (StreamGeometryContext g = area.Open())
                        {
                            g.BeginFigure(mapped[0], true, true);
                            g.PolyLineTo(mapped.Skip(1).ToArray(), true, false);
                            g.LineTo(Map(new Point(points[^1].X, baseline)), true, false);
                            g.LineTo(Map(new Point(points[0].X, baseline)), true, false);
                        }

                        area.Freeze();
                        dc.DrawGeometry(ModernTheme.Brush(ModernTheme.WithOpacity(color, 0.18)), null, area);
                    }

                    var line = new StreamGeometry();
                    using (StreamGeometryContext g = line.Open())
                    {
                        g.BeginFigure(mapped[0], false, false);
                        g.PolyLineTo(mapped.Skip(1).ToArray(), true, true);
                    }

                    line.Freeze();
                    dc.DrawGeometry(null, ModernDraw.Pen(ModernTheme.Brush(color), 1.7, PenLineCap.Round), line);
                }
                else
                {
                    Point p = Map(new Point(PlotWidth / 2, points[0].Y));
                    dc.DrawEllipse(ModernTheme.Brush(color), null, p, 2 * sx, 2);
                }
            }
        }

        if (text.Length > 0)
        {
            GridVisualPaint.Text(dc, c.Cell, text, detail, detailSize, color, new Rect(box.Right + 8, c.Bounds.Y, Math.Max(0, c.Bounds.Right - box.Right - 8), c.Bounds.Height));
        }
    }

    internal override object PartToolTip(GridVisualContext c, object part) => null;
}

/// <summary>The cell of a <see cref="DataGridViewSparklineColumn"/>.</summary>
[System.ComponentModel.ToolboxItem(false)]
public class DataGridViewSparklineCell : DataGridViewVisualCell
{
}
