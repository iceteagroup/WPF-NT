// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

// Painting and interaction of ChartView, a port of the SVG renderer of wisej.web.ChartView.js (via the WinForms NT
// port) to a WPF DrawingContext: title, interactive legend, axes and gridlines, annotations, the cartesian series
// (line, area, column, bar, stacked, waterfall, candlestick, scatter, bubble, range area) and the radial ones (pie,
// donut, polar area, radar, funnel, treemap, heatmap), the crosshair and the in-plot tooltip, drag zoom and keyboard
// inspection.
public partial class ChartView
{
    private static readonly ChartType[] s_radialTypes = [ChartType.Pie, ChartType.Donut, ChartType.Radar, ChartType.PolarArea, ChartType.Funnel, ChartType.Treemap, ChartType.Heatmap];
    private static readonly ChartType[] s_categoricalTypes = [ChartType.Pie, ChartType.Donut, ChartType.PolarArea];

    private readonly List<Hit> _hits = [];
    private readonly HashSet<(int, int)> _exploded = [];
    private readonly HashSet<(int, int)> _hiddenSlices = [];
    private readonly VisualAnimation _fade;
    private bool _dataDirty = true;
    private string _dataError;
    private Hit _hover;
    private string _tooltipText;
    private Zoom _zoom;
    private Drag _drag;
    private Point? _down;
    private Geo _geometry;

    private sealed class Hit
    {
        public int Series;
        public int Index;
        public string Kind = "point";
        public double CX, CY;
        public Rect Rect;
        public bool IsArc;
        public double ArcX, ArcY, From, Sweep, Radius, Inner;
    }

    private sealed class AxisScale
    {
        public double Min, Max;
        public Func<double, double> Map = _ => 0;
        public Func<double, double> Inverse = _ => 0;
    }

    private sealed class Geo
    {
        public Rect Plot;
        public AxisScale X = new(), Y = new(), Y2 = new();
        public List<string> Categories = [];
        public bool Cartesian, Bars, NumericX;
        public Dictionary<string, double> Totals = [], Positive = [], Negative = [];
        public Color Grid, Label, Text, Background;
    }

    private sealed record Zoom(double? XMin, double? XMax, double? YMin, double? YMax, double? Y2Min, double? Y2Max);

    private sealed class Drag
    {
        public double X, Y, ToX, ToY;
    }

    private void DataChanged()
    {
        _dataDirty = true;
        _hover = null;
        _tooltipText = null;
        if (Animated && IsLoaded)
        {
            _fade.Start();
        }

        UpdateAutomation();
        InvalidateVisual();
    }

    /// <summary>The points of each series as last rendered (data binding resolved).</summary>
    internal ChartPoint[][] RenderedPoints
    {
        get
        {
            EnsureData();
            return renderedPoints;
        }
    }

    /// <summary>The data binding error of the last rendering, or null.</summary>
    internal string DataError
    {
        get
        {
            EnsureData();
            return _dataError;
        }
    }

    private void EnsureData()
    {
        if (!_dataDirty)
        {
            return;
        }

        _dataDirty = false;
        try
        {
            renderedPoints = [.. Series.Select(series => ChartData.Points(series, DataSource))];
            _dataError = null;
        }
        catch (ArgumentException ex)
        {
            renderedPoints = [.. Series.Select(_ => Array.Empty<ChartPoint>())];
            _dataError = ex.Message;
        }
    }

    internal static Color ToneColor(DependencyObject e, ChartTone tone) => tone switch
    {
        ChartTone.Success => ModernTheme.Get(e, "ChartView.Success", "#00B85A", "#22C77F"),
        ChartTone.Warning => ModernTheme.Get(e, "ChartView.Warning", "#F59A23", "#F5A83F"),
        ChartTone.Danger => ModernTheme.Get(e, "ChartView.Danger", "#F22D3D", "#F25C6A"),
        ChartTone.Neutral => ModernTheme.Get(e, "ChartView.Neutral", "#9AA4BA", "#8A96AB"),
        _ => ModernTheme.Get(e, "ChartView.Primary", "#4F46E5", "#7C75FF"),
    };

    private Color ToneColor(ChartTone tone) => ToneColor(this, tone);

    private Color TealColor => ModernTheme.Get(this, "ChartView.Teal", "#007F7C", "#2BB5B0");

    private Color SeriesColor(ChartSeries series, int index, int? pointIndex = null)
    {
        if (series.Color.A != 0)
        {
            return series.Color;
        }

        if (series.Tone != ChartTone.Primary)
        {
            return ToneColor(series.Tone);
        }

        int key = pointIndex ?? index;
        if (palette.Length > 0)
        {
            return palette[key % palette.Length];
        }

        if (tonePalette.Length > 0)
        {
            return ToneColor(tonePalette[key % tonePalette.Length]);
        }

        Color[] defaults = [ToneColor(ChartTone.Primary), TealColor, ToneColor(ChartTone.Warning), ToneColor(ChartTone.Neutral), ToneColor(ChartTone.Danger), ToneColor(ChartTone.Success)];
        return defaults[key % defaults.Length];
    }

    private string SeriesName(ChartSeries series, int index)
        => series.Name.Length > 0 ? series.Name : VisualPaint.Format(ControlText.Get("ChartViewDefaultSeriesText", SeriesText), index + 1);

    private static string PointLabel(ChartSeries series, ChartPoint point)
        => VisualPaint.Format(series.LabelFormat, point.Value, point.Category);

    private static string TileLabel(ChartSeries series, ChartPoint point)
        => VisualPaint.Format(series.LabelTemplate, point.Value, point.Category, point.ColorValue);

    /// <summary>Formats an axis value (the axis Format: N/F/P/C with decimals, a date pattern, or 5 significant digits).</summary>
    internal static string FormatValue(double value, ChartAxis axis)
    {
        string format = axis?.Format ?? "";
        CultureInfo culture = CultureInfo.CurrentCulture;
        if (format.Length > 0 && "nNfFpPcC".Contains(format[0]) && format[1..].All(char.IsDigit))
        {
            int decimals = format.Length == 1 ? 2 : Math.Min(15, int.Parse(format[1..], CultureInfo.InvariantCulture));
            char kind = char.ToLowerInvariant(format[0]);
            string result = (kind == 'p' ? value * 100 : value).ToString((kind == 'f' ? "F" : "N") + decimals, culture);
            return kind == 'p' ? result + "%" : kind == 'c' ? culture.NumberFormat.CurrencySymbol + result : result;
        }

        if (format.IndexOfAny(['y', 'M', 'd']) >= 0)
        {
            DateTime date = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Clamp(value, -62135596800000, 253402300799000)).UtcDateTime;
            return date.ToString(format, culture);
        }

        if (value == 0)
        {
            return "0";
        }

        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Abs(value))) - 4);
        double rounded = Math.Round(value / magnitude) * magnitude;
        return rounded.ToString("#,0.###", culture);
    }

    private static AxisScale CreateScale(IEnumerable<double> source, ChartAxis axis, double autoPadding, bool zero, double start, double end, double? zoomMin, double? zoomMax)
    {
        double[] values = [.. source.Where(double.IsFinite)];
        double low = values.Length > 0 ? values.Min() : 0, high = values.Length > 0 ? values.Max() : 1;
        if (zero)
        {
            low = Math.Min(0, low);
            high = Math.Max(0, high);
        }

        if (autoPadding > 0 && high > low)
        {
            double pad = ((high / 2) - (low / 2)) * 2 * autoPadding;
            low = Math.Max(-double.MaxValue, low - pad);
            high = Math.Min(double.MaxValue, high + pad);
        }

        if (axis.Min.HasValue)
        {
            low = axis.Min.Value;
        }

        if (axis.Max.HasValue)
        {
            high = axis.Max.Value;
        }

        if (zoomMin.HasValue)
        {
            low = zoomMin.Value;
        }

        if (zoomMax.HasValue)
        {
            high = zoomMax.Value;
        }

        if (high <= low)
        {
            double gap = Math.Max(1, Math.Abs(low) * 0.1);
            low = Math.Max(-double.MaxValue, low - gap);
            high = Math.Min(double.MaxValue, high + gap);
        }

        double norm = Math.Max(Math.Max(Math.Abs(low), Math.Abs(high)), 1), lo = low / norm, span = (high / norm) - lo;
        return new AxisScale
        {
            Min = low,
            Max = high,
            Map = v => start + (((v / norm) - lo) / span * (end - start)),
            Inverse = p => (lo + ((p - start) / (end - start) * span)) * norm,
        };
    }

    // Drawing primitives (SVG text is anchored at its baseline).
    private void DrawText(DrawingContext dc, double x, double y, string text, Color color, double size = 11, TextAlignment anchor = TextAlignment.Left, bool bold = false)
        => VisualPaint.TextAt(dc, this, text, UIFont(size, bold ? FontWeights.Bold : FontWeights.Normal), x, y, color, anchor);

    private static void FillRect(DrawingContext dc, double x, double y, double width, double height, Color color, double radius = 0)
        => VisualPaint.FillRound(dc, color, new Rect(x, y, Math.Max(0, width), Math.Max(0, height)), radius);

    private static void Line(DrawingContext dc, double x1, double y1, double x2, double y2, Color color, double[] dash = null, double width = 1)
        => VisualPaint.Line(dc, color, width, new Point(x1, y1), new Point(x2, y2), PenLineCap.Flat, dash is null ? null : new DoubleCollection(dash.Select(d => d / width)));

    /// <summary>A polyline geometry (smooth: horizontal-tangent Béziers), optionally closed and filled.</summary>
    private static Geometry PolyPath(IReadOnlyList<Point> points, bool smooth, bool close = false, IReadOnlyList<Point> tail = null)
    {
        var g = new StreamGeometry();
        if (points.Count > 0)
        {
            using StreamGeometryContext c = g.Open();
            c.BeginFigure(points[0], close, close);
            if (points.Count == 1)
            {
                c.LineTo(points[0], true, true);
            }

            Sparkline.AddLine(c, points, smooth);
            if (tail is not null)
            {
                foreach (Point p in tail)
                {
                    c.LineTo(p, true, true);
                }
            }
        }

        g.Freeze();
        return g;
    }

    protected override Size MeasureOverride(Size constraint) => new(
        double.IsInfinity(constraint.Width) ? 520 : Math.Min(520, constraint.Width),
        double.IsInfinity(constraint.Height) ? 300 : Math.Min(300, constraint.Height));

    protected override void Paint(DrawingContext dc)
    {
        bool fading = _fade.IsRunning;
        if (fading)
        {
            dc.PushOpacity(0.4 + (0.6 * _fade.Progress));
        }

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        Render(dc, ActualWidth, ActualHeight);
        dc.Pop();
        if (fading)
        {
            dc.Pop();
        }

        if (ShowFocus)
        {
            dc.DrawRectangle(null, VisualPaint.Pen(VisualPaint.FocusRing(this), 2), new Rect(1, 1, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)));
        }
    }

    private void Render(DrawingContext dc, double width, double height)
    {
        EnsureData();
        _hits.Clear();
        Color window = VisualPaint.Window(this);
        var geo = new Geo
        {
            Grid = ModernTheme.Get(this, "ChartView.Grid", "#E8EDF5", "#424854"),
            Label = ModernTheme.Get(this, "ChartView.Label", "#8490A6", "#8D99AE"),
            Text = ModernTheme.Get(this, "ChartView.Text", "#12213A", "#E6EAF2"),
            Background = ModernTheme.Get(this, "ChartView.Background", window, window),
        };

        int count = Series.Count;
        List<int> visible = [.. Enumerable.Range(0, count).Where(i => Series[i].Visible && i < renderedPoints.Length && renderedPoints[i].Length > 0)];
        bool hasSecondary = visible.Any(i => Series[i].SecondaryAxis);
        bool cartesian = visible.Any(i => !s_radialTypes.Contains(Series[i].ChartType));
        List<string> legendItems = [];
        for (int i = 0; i < count; i++)
        {
            if (s_categoricalTypes.Contains(Series[i].ChartType))
            {
                legendItems.AddRange(Points(i).Select(p => p.Category));
            }
            else
            {
                legendItems.Add(SeriesName(Series[i], i));
            }
        }

        int legendRows = 1;
        double legendWidth = 14;
        foreach (string name in legendItems)
        {
            double itemWidth = Math.Min(180, (name.Length * 6) + 60);
            if (legendWidth + itemWidth > width - 10)
            {
                legendRows++;
                legendWidth = 14;
            }

            legendWidth += itemWidth;
        }

        bool bars = visible.Count > 0 && visible.All(i => Series[i].ChartType == ChartType.Bar);
        double left = bars ? 90 : cartesian ? 52 : 14;
        double right = width - (Legend == ChartLegend.Right ? 130 : hasSecondary ? 58 : 18);
        double top = 18 + (Title.Length > 0 ? 24 : 0) + (Legend == ChartLegend.Top ? 24 + ((legendRows - 1) * 17) : 0);
        double bottom = height - (Legend == ChartLegend.Bottom ? 38 + (legendRows * 17) : cartesian ? 43 : 18);
        right = Math.Max(left + 1, right);
        bottom = Math.Max(top + 1, bottom);
        geo.Plot = new Rect(left, top, right - left, bottom - top);
        geo.Cartesian = cartesian;
        geo.Bars = bars;
        _geometry = geo;

        dc.DrawRectangle(ModernTheme.Brush(geo.Background), null, new Rect(0, 0, width, height));
        if (Title.Length > 0)
        {
            DrawText(dc, 14, 24, Title, geo.Text, 12, TextAlignment.Left, bold: true);
        }

        PaintLegend(dc, geo, width);
        if (visible.Count == 0)
        {
            DrawText(dc, width / 2, height / 2, _dataError ?? ControlText.Get("ChartViewDefaultEmptyState", EmptyState), geo.Label, 13, TextAlignment.Center);
            return;
        }

        List<double> xValues = [], yValues = [], y2Values = [];
        foreach (int si in visible)
        {
            ChartSeries s = Series[si];
            double running = 0;
            ChartPoint[] points = Points(si);
            for (int i = 0; i < points.Length; i++)
            {
                ChartPoint p = points[i];
                if (!geo.Categories.Contains(p.Category))
                {
                    geo.Categories.Add(p.Category);
                }

                xValues.Add(p.X ?? i);
                List<double> values = s.SecondaryAxis ? y2Values : yValues;
                double value = p.Y ?? p.Value;
                values.Add(value);
                if (s.ChartType is ChartType.RangeArea or ChartType.Candlestick)
                {
                    if (p.Low.HasValue)
                    {
                        values.Add(p.Low.Value);
                    }

                    if (p.High.HasValue)
                    {
                        values.Add(p.High.Value);
                    }
                }

                if (s.ChartType == ChartType.Waterfall)
                {
                    running = p.IsTotal || !s.RunningTotal ? value : running + value;
                    values.Add(running);
                }

                if (s.ChartType is ChartType.StackedColumn or ChartType.Stacked100)
                {
                    string key = (s.SecondaryAxis ? "2" : "1") + ":" + p.Category;
                    Dictionary<string, double> sum = value < 0 ? geo.Negative : geo.Positive;
                    sum[key] = sum.GetValueOrDefault(key) + value;
                    values.Add(sum[key]);
                    geo.Totals[key] = geo.Totals.GetValueOrDefault(key) + Math.Abs(value);
                }
            }
        }

        foreach (bool secondary in new[] { false, true })
        {
            if (!visible.Any(i => Series[i].ChartType == ChartType.Stacked100 && Series[i].SecondaryAxis == secondary))
            {
                continue;
            }

            bool negativeValues = geo.Negative.Keys.Any(k => k[0] == (secondary ? '2' : '1'));
            List<double> range = [negativeValues ? -100 : 0, 100];
            if (secondary)
            {
                y2Values = range;
            }
            else
            {
                yValues = range;
            }
        }

        geo.Positive.Clear();
        geo.Negative.Clear();
        Zoom zoom = _zoom ?? new Zoom(null, null, null, null, null, null);
        bool numericX = visible.Any(i => Series[i].ChartType is ChartType.Scatter or ChartType.Bubble || Points(i).Any(p => p.X.HasValue));
        bool zero = visible.Any(i => Series[i].ChartType is ChartType.Column or ChartType.Bar or ChartType.Area or ChartType.StackedColumn or ChartType.Stacked100 or ChartType.Waterfall);
        bool markers = visible.Any(i => Series[i].ChartType is ChartType.Bubble or ChartType.Scatter);
        Rect plot = geo.Plot;
        double xPad = markers ? 28 / Math.Max(1, plot.Width - 56) : 0, yPad = markers ? 28 / Math.Max(1, plot.Height - 56) : 0;
        geo.NumericX = numericX;
        geo.X = CreateScale(numericX ? xValues : [-0.5, Math.Max(0.5, geo.Categories.Count - 0.5)], XAxis, xPad, false, plot.Left, plot.Right, zoom.XMin, zoom.XMax);
        geo.Y = CreateScale(yValues, YAxis, yPad, zero, plot.Bottom, plot.Top, zoom.YMin, zoom.YMax);
        geo.Y2 = CreateScale(y2Values, Y2Axis, yPad, zero, plot.Bottom, plot.Top, zoom.Y2Min, zoom.Y2Max);

        if (cartesian)
        {
            PaintAxes(dc, geo, hasSecondary);
        }

        dc.PushClip(new RectangleGeometry(plot));
        if (cartesian)
        {
            PaintAnnotations(dc, geo);
        }

        for (int si = 0; si < count; si++)
        {
            ChartSeries s = Series[si];
            if (!s.Visible || Points(si).Length == 0)
            {
                continue;
            }

            Color color = SeriesColor(s, si);
            if (s_categoricalTypes.Contains(s.ChartType))
            {
                PaintCircular(dc, s, si, geo);
            }
            else if (s.ChartType == ChartType.Radar)
            {
                PaintRadar(dc, s, si, geo, color);
            }
            else if (s.ChartType == ChartType.Funnel)
            {
                PaintFunnel(dc, s, si, geo);
            }
            else if (s.ChartType == ChartType.Treemap)
            {
                PaintTreemap(dc, s, si, geo);
            }
            else if (s.ChartType == ChartType.Heatmap)
            {
                PaintHeatmap(dc, s, si, geo, color);
            }
            else
            {
                PaintCartesian(dc, s, si, geo, color);
            }
        }

        dc.Pop();
        PaintOverlay(dc, geo, width, height);
    }

    private ChartPoint[] Points(int series) => series < renderedPoints.Length ? renderedPoints[series] : [];

    private void PaintLegend(DrawingContext dc, Geo geo, double width)
    {
        if (Legend == ChartLegend.Hidden)
        {
            return;
        }

        Rect plot = geo.Plot;
        double x = Legend == ChartLegend.Right ? plot.Right + 16 : 14;
        double y = Legend == ChartLegend.Bottom ? plot.Bottom + 35 : Legend == ChartLegend.Right ? plot.Top + 12 : Title.Length > 0 ? 47 : 23;
        for (int index = 0; index < Series.Count; index++)
        {
            ChartSeries s = Series[index];
            bool categorical = s_categoricalTypes.Contains(s.ChartType);
            ChartPoint[] points = Points(index);
            double total = categorical ? points.Sum(p => Math.Max(0, p.Value)) : 0;
            int entries = categorical ? points.Length : 1;
            for (int pointIndex = 0; pointIndex < entries; pointIndex++)
            {
                string text = categorical
                    ? points[pointIndex].Category + (total > 0 ? " " + (Math.Max(0, points[pointIndex].Value) / total * 100).ToString("0", CultureInfo.CurrentCulture) + "%" : "")
                    : SeriesName(s, index);
                double length = Math.Min(180, (text.Length * 6) + 28);
                bool hidden = !s.Visible || (categorical && _hiddenSlices.Contains((index, pointIndex)));
                if (Legend != ChartLegend.Right && x + length > width - 10)
                {
                    y += 17;
                    x = 14;
                }

                double alpha = hidden ? 0.4 : 1;
                FillRect(dc, x, y - 8, 9, 9, VisualPaint.Alpha(SeriesColor(s, index, categorical ? pointIndex : null), alpha), 2);
                DrawText(dc, x + 14, y, text, VisualPaint.Alpha(geo.Label, alpha), 10);
                _hits.Add(new Hit { Series = index, Index = categorical ? pointIndex : -1, Kind = categorical ? "sliceLegend" : "legend", Rect = new Rect(x, y - 13, length, 18), CX = x + (length / 2), CY = y - 4 });
                if (Legend == ChartLegend.Right)
                {
                    y += 24;
                }
                else
                {
                    x += length;
                }
            }
        }
    }

    private void PaintAxes(DrawingContext dc, Geo geo, bool secondary)
    {
        Rect p = geo.Plot;
        if (geo.Bars)
        {
            for (int tick = 0; tick <= 4; tick++)
            {
                double bx = p.Left + (p.Width * tick / 4);
                double bv = geo.Y.Inverse(p.Bottom - (p.Height * tick / 4));
                if (YAxis.Gridlines)
                {
                    Line(dc, bx, p.Top, bx, p.Bottom, geo.Grid);
                }

                DrawText(dc, bx, p.Bottom + 17, FormatValue(bv, YAxis), geo.Label, 10, TextAlignment.Center);
            }

            for (int row = 0; row < geo.Categories.Count; row++)
            {
                DrawText(dc, p.Left - 8, p.Top + ((row + 0.5) * p.Height / geo.Categories.Count) + 4, geo.Categories[row], geo.Label, 10, TextAlignment.Right);
            }

            if (YAxis.Title.Length > 0)
            {
                DrawText(dc, (p.Left + p.Right) / 2, p.Bottom + 35, YAxis.Title, geo.Label, 10, TextAlignment.Center);
            }

            return;
        }

        for (int i = 0; i <= 4; i++)
        {
            double y = p.Bottom - (p.Height * i / 4);
            if (YAxis.Gridlines)
            {
                Line(dc, p.Left, y, p.Right, y, geo.Grid);
            }

            DrawText(dc, p.Left - 8, y + 3, FormatValue(geo.Y.Inverse(y), YAxis), geo.Label, 10, TextAlignment.Right);
            if (secondary)
            {
                DrawText(dc, p.Right + 8, y + 3, FormatValue(geo.Y2.Inverse(y), Y2Axis), geo.Label, 10);
            }
        }

        int count = geo.NumericX ? 5 : geo.Categories.Count;
        int step = Math.Max(1, (int)Math.Ceiling(count / Math.Max(2, p.Width / 65)));
        for (int j = 0; j < count; j += step)
        {
            double x = geo.NumericX ? p.Left + (p.Width * j / 4) : geo.X.Map(j);
            string label = geo.NumericX ? FormatValue(geo.X.Inverse(x), XAxis) : geo.Categories[j];
            if (x < p.Left - 0.5 || x > p.Right + 0.5)
            {
                continue;
            }

            if (XAxis.Gridlines)
            {
                Line(dc, x, p.Top, x, p.Bottom, geo.Grid);
            }

            if (XAxis.LabelRotation != 0)
            {
                // Rotated around the label anchor, the end of the text at the tick (SVG text-anchor end).
                var transform = new TransformGroup();
                transform.Children.Add(new RotateTransform(XAxis.LabelRotation));
                transform.Children.Add(new TranslateTransform(x, p.Bottom + 17));
                dc.PushTransform(transform);
                DrawText(dc, 0, 3, label, geo.Label, 10, XAxis.LabelRotation < 0 ? TextAlignment.Right : TextAlignment.Left);
                dc.Pop();
            }
            else
            {
                DrawText(dc, x, p.Bottom + 17, label, geo.Label, 10, TextAlignment.Center);
            }
        }

        if (XAxis.Title.Length > 0)
        {
            DrawText(dc, (p.Left + p.Right) / 2, p.Bottom + 35, XAxis.Title, geo.Label, 10, TextAlignment.Center);
        }

        if (YAxis.Title.Length > 0)
        {
            DrawText(dc, p.Left, p.Top - 6, YAxis.Title, geo.Label, 10);
        }

        if (secondary && Y2Axis.Title.Length > 0)
        {
            DrawText(dc, p.Right, p.Top - 6, Y2Axis.Title, geo.Label, 10, TextAlignment.Right);
        }
    }

    private void PaintAnnotations(DrawingContext dc, Geo geo)
    {
        Rect p = geo.Plot;
        foreach (ChartAnnotation a in Annotations)
        {
            bool horizontal = a.Axis != ChartAnnotationAxis.X;
            AxisScale scale = a.Axis == ChartAnnotationAxis.Y2 ? geo.Y2 : horizontal ? geo.Y : geo.X;
            Color color = ToneColor(a.Tone);
            double value = scale.Map(a.Value);
            if (a.EndValue.HasValue)
            {
                double other = scale.Map(a.EndValue.Value);
                if (horizontal)
                {
                    FillRect(dc, p.Left, Math.Min(value, other), p.Width, Math.Abs(value - other), VisualPaint.Alpha(color, 0.12));
                }
                else
                {
                    FillRect(dc, Math.Min(value, other), p.Top, Math.Abs(value - other), p.Height, VisualPaint.Alpha(color, 0.12));
                }
            }
            else if (horizontal)
            {
                Line(dc, p.Left, value, p.Right, value, color, [4, 3]);
            }
            else
            {
                Line(dc, value, p.Top, value, p.Bottom, color, [4, 3]);
            }

            DrawText(dc, horizontal ? p.Right - 4 : value + 4, horizontal ? value - 5 : p.Top + 12, a.Text, color, 10, horizontal ? TextAlignment.Right : TextAlignment.Left);
        }
    }

    private static double[] Dash(ChartLineStyle style) => style switch { ChartLineStyle.Dashed => [6, 4], ChartLineStyle.Dotted => [1, 4], _ => null };

    private static Pen SeriesPen(Color color, double width, ChartLineStyle style)
    {
        var pen = new Pen(ModernTheme.Brush(color), width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (Dash(style) is { } dash)
        {
            pen.DashStyle = new DashStyle(dash.Select(d => d / width), 0);
            pen.DashCap = PenLineCap.Round;
        }

        pen.Freeze();
        return pen;
    }

    private void PaintCartesian(DrawingContext dc, ChartSeries s, int si, Geo geo, Color color)
    {
        ChartType type = s.ChartType;
        Rect p = geo.Plot;
        AxisScale ys = s.SecondaryAxis ? geo.Y2 : geo.Y;
        ChartPoint[] points = Points(si);
        List<Point> positions = [], upper = [], lower = [];
        List<int> columns = [.. Enumerable.Range(0, Series.Count).Where(i => Series[i].Visible && Series[i].ChartType == ChartType.Column && Series[i].SecondaryAxis == s.SecondaryAxis)];
        double slot = p.Width / Math.Max(1, geo.Categories.Count), barWidth = Math.Max(1, slot * 0.7 / Math.Max(1, columns.Count));
        double running = 0;
        Point? previous = null;
        double maxSize = points.Max(pt => pt.Size == 0 ? 1 : pt.Size);
        List<(double X, double Y, string Text)> labels = [];

        for (int index = 0; index < points.Length; index++)
        {
            ChartPoint point = points[index];
            int categoryIndex = geo.Categories.IndexOf(point.Category);
            double x = geo.X.Map(geo.NumericX ? point.X ?? index : categoryIndex);
            double value = point.Y ?? point.Value;
            double y = ys.Map(value), baseY = ys.Map(0);
            var hit = new Hit { Series = si, Index = index, CX = x, CY = y, Rect = new Rect(x - 7, y - 7, 14, 14) };
            if (type is ChartType.Column or ChartType.StackedColumn or ChartType.Stacked100 or ChartType.Waterfall or ChartType.Candlestick)
            {
                double width = type == ChartType.Column ? barWidth : slot * 0.68, left = x - (width / 2);
                Color fill = color;
                if (type == ChartType.Column)
                {
                    left = x - (slot * 0.35) + (columns.IndexOf(si) * barWidth);
                }

                if (type is ChartType.StackedColumn or ChartType.Stacked100)
                {
                    string key = (s.SecondaryAxis ? "2" : "1") + ":" + point.Category;
                    Dictionary<string, double> sums = value < 0 ? geo.Negative : geo.Positive;
                    double prior = sums.GetValueOrDefault(key);
                    if (type == ChartType.Stacked100)
                    {
                        value = geo.Totals.GetValueOrDefault(key) is double total && total != 0 ? value / total * 100 : 0;
                    }

                    baseY = ys.Map(prior);
                    sums[key] = prior + value;
                    y = ys.Map(sums[key]);
                }

                if (type == ChartType.Waterfall)
                {
                    double start = point.IsTotal || !s.RunningTotal ? 0 : running;
                    running = point.IsTotal || !s.RunningTotal ? value : running + value;
                    baseY = ys.Map(start);
                    y = ys.Map(running);
                    fill = point.IsTotal ? ToneColor(ChartTone.Neutral) : ToneColor(value >= 0 ? s.UpTone : s.DownTone);
                    if (s.Connectors && previous is Point prev)
                    {
                        Line(dc, prev.X, prev.Y, left, prev.Y, geo.Label, [2, 2]);
                    }

                    previous = new Point(left + width, y);
                }

                if (type == ChartType.Candlestick)
                {
                    double open = point.Open ?? value, close = point.Close ?? value;
                    baseY = ys.Map(open);
                    y = ys.Map(close);
                    fill = ToneColor(close >= open ? s.UpTone : s.DownTone);
                    Line(dc, x, ys.Map(point.High ?? Math.Max(open, close)), x, ys.Map(point.Low ?? Math.Min(open, close)), fill);
                }

                FillRect(dc, left + 1, Math.Min(y, baseY), width - 2, Math.Max(1, Math.Abs(y - baseY)), fill, 2);
                hit.Rect = new Rect(left, Math.Min(y, baseY), width, Math.Max(4, Math.Abs(y - baseY)));
                hit.CX = left + (width / 2);
                hit.CY = y;
            }
            else if (type == ChartType.Bar)
            {
                double rowHeight = p.Height / Math.Max(1, geo.Categories.Count), row = p.Top + ((categoryIndex + 0.5) * rowHeight);
                double Horizontal(double v) => p.Left + ((p.Bottom - ys.Map(v)) / p.Height * p.Width);
                double x0 = Horizontal(0), x1 = Horizontal(value);
                FillRect(dc, Math.Min(x0, x1), row - (rowHeight * 0.32), Math.Abs(x1 - x0), rowHeight * 0.64, color, 2);
                hit.Rect = new Rect(Math.Min(x0, x1), row - (rowHeight * 0.32), Math.Abs(x1 - x0), rowHeight * 0.64);
                hit.CX = x1;
                hit.CY = row;
            }
            else if (type is ChartType.Scatter or ChartType.Bubble)
            {
                double radius = type == ChartType.Bubble ? Math.Max(3, 22 * Math.Sqrt(point.Size / (maxSize == 0 ? 1 : maxSize))) : 4;
                dc.DrawEllipse(ModernTheme.Brush(VisualPaint.Alpha(color, 0.55)), VisualPaint.Pen(color, 1), new Point(x, y), radius, radius);
                hit.Rect = new Rect(x - radius, y - radius, radius * 2, radius * 2);
            }
            else
            {
                positions.Add(new Point(x, y));
                if (type == ChartType.RangeArea)
                {
                    upper.Add(new Point(x, ys.Map(point.High ?? value)));
                    lower.Add(new Point(x, ys.Map(point.Low ?? value)));
                }
            }

            if ((x >= p.Left && x <= p.Right && hit.CY >= p.Top && hit.CY <= p.Bottom) || type == ChartType.Bar)
            {
                _hits.Add(hit);
            }

            if (s.ShowLabels)
            {
                labels.Add((hit.CX, Math.Max(p.Top + 12, hit.CY - 7), PointLabel(s, point)));
            }
        }

        if (positions.Count > 0)
        {
            double opacity = s.FillOpacity;
            if (type == ChartType.RangeArea && upper.Count > 0)
            {
                List<Point> back = [.. lower];
                back.Reverse();
                dc.DrawGeometry(ModernTheme.Brush(VisualPaint.Alpha(color, opacity)), null, PolyPath(upper, s.Smooth, close: true, tail: back));
            }
            else if (type == ChartType.Area && s.Fill && positions.Count > 1)
            {
                double zeroY = ys.Map(0);
                dc.DrawGeometry(ModernTheme.Brush(VisualPaint.Alpha(color, opacity)), null,
                    PolyPath(positions, s.Smooth, close: true, tail: [new Point(positions[^1].X, zeroY), new Point(positions[0].X, zeroY)]));
            }

            if (positions.Count > 1)
            {
                dc.DrawGeometry(null, SeriesPen(color, 2, s.LineStyle), PolyPath(positions, s.Smooth));
            }

            if (s.Markers == ChartMarkers.Always || (s.Markers != ChartMarkers.None && positions.Count < 12))
            {
                Pen pen = VisualPaint.Pen(color, 2);
                foreach (Point v in positions)
                {
                    dc.DrawEllipse(ModernTheme.Brush(geo.Background), pen, v, 2.5, 2.5);
                }
            }
        }

        foreach ((double lx, double ly, string text) in labels)
        {
            DrawText(dc, lx, ly, text, color, 10, TextAlignment.Center);
        }
    }

    private static Geometry ArcPath(double cx, double cy, double radius, double inner, double from, double to)
    {
        to = Math.Min(to, from + (Math.PI * 2) - 0.000001);
        static Point At(double cx, double cy, double r, double a) => new(cx + (Math.Cos(a) * r), cy + (Math.Sin(a) * r));
        bool large = to - from > Math.PI;
        var g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(At(cx, cy, radius, from), true, true);
            c.ArcTo(At(cx, cy, radius, to), new Size(radius, radius), 0, large, SweepDirection.Clockwise, true, true);
            if (inner > 0)
            {
                c.LineTo(At(cx, cy, inner, to), true, true);
                c.ArcTo(At(cx, cy, inner, from), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, true);
            }
            else
            {
                c.LineTo(new Point(cx, cy), true, true);
            }
        }

        g.Freeze();
        return g;
    }

    private void PaintCircular(DrawingContext dc, ChartSeries s, int si, Geo geo)
    {
        Rect p = geo.Plot;
        double cx = (p.Left + p.Right) / 2, cy = (p.Top + p.Bottom) / 2, radius = Math.Max(1, (Math.Min(p.Width, p.Height) / 2) - 15);
        double from = -Math.PI / 2;
        ChartPoint[] points = Points(si);
        int shown = Enumerable.Range(0, points.Length).Count(i => !_hiddenSlices.Contains((si, i)));
        double total = Enumerable.Range(0, points.Length).Where(i => !_hiddenSlices.Contains((si, i))).Sum(i => Math.Max(0, points[i].Value));
        double max = points.Max(pt => Math.Max(0, pt.Value));
        if (total == 0)
        {
            DrawText(dc, cx, cy, ControlText.Get("ChartViewDefaultEmptyState", EmptyState), geo.Label, 12, TextAlignment.Center);
            return;
        }

        List<(double X, double Y, string Text)> labels = [];
        Pen separator = VisualPaint.Pen(geo.Background, 2);
        for (int index = 0; index < points.Length; index++)
        {
            if (_hiddenSlices.Contains((si, index)))
            {
                continue;
            }

            ChartPoint point = points[index];
            double value = Math.Max(0, point.Value);
            double sweep = s.ChartType == ChartType.PolarArea ? Math.PI * 2 / shown : Math.PI * 2 * value / total;
            double r = s.ChartType == ChartType.PolarArea ? radius * Math.Sqrt(value / (max == 0 ? 1 : max)) : radius;
            double inner = s.ChartType == ChartType.Donut ? r * s.InnerRadius : 0;
            double middle = from + (sweep / 2);
            double shift = _exploded.Contains((si, index)) ? 8 : 0;
            double x = cx + (Math.Cos(middle) * shift), y = cy + (Math.Sin(middle) * shift);
            if (value > 0)
            {
                dc.DrawGeometry(ModernTheme.Brush(SeriesColor(s, si, index)), separator, ArcPath(x, y, r, inner, from, from + sweep));
                _hits.Add(new Hit
                {
                    Series = si, Index = index, Kind = "slice", IsArc = true, ArcX = x, ArcY = y, From = from, Sweep = sweep, Radius = r, Inner = inner,
                    CX = x + (Math.Cos(middle) * (inner + r) / 2), CY = y + (Math.Sin(middle) * (inner + r) / 2),
                });
                if (s.ShowLabels)
                {
                    labels.Add((x + (Math.Cos(middle) * r * 0.75), y + (Math.Sin(middle) * r * 0.75) + 4, PointLabel(s, point)));
                }
            }

            from += sweep;
        }

        foreach ((double lx, double ly, string text) in labels)
        {
            DrawText(dc, lx, ly, text, Colors.White, 10, TextAlignment.Center);
        }

        if (s.ChartType == ChartType.Donut)
        {
            DrawText(dc, cx, cy + 5, s.CenterText.Length > 0 ? s.CenterText : FormatValue(total, YAxis), geo.Text, 18, TextAlignment.Center);
        }
    }

    private void PaintRadar(DrawingContext dc, ChartSeries s, int si, Geo geo, Color color)
    {
        Rect p = geo.Plot;
        double cx = (p.Left + p.Right) / 2, cy = (p.Top + p.Bottom) / 2, radius = Math.Max(1, (Math.Min(p.Width, p.Height) / 2) - 28);
        ChartPoint[] points = Points(si);
        int count = points.Length;
        double maximum = YAxis.Max ?? Math.Max(1, geo.Y.Max);
        Point Polar(double r, int i)
        {
            double angle = (-Math.PI / 2) + (i * Math.PI * 2 / count);
            return new Point(cx + (Math.Cos(angle) * r), cy + (Math.Sin(angle) * r));
        }

        Pen grid = VisualPaint.Pen(geo.Grid, 1);
        for (int ring = 1; ring <= 4; ring++)
        {
            if (s.GridShape == ChartGridShape.Circle)
            {
                double rr = radius * ring / 4;
                dc.DrawEllipse(null, grid, new Point(cx, cy), rr, rr);
            }
            else
            {
                dc.DrawGeometry(null, grid, PolyPath([.. Enumerable.Range(0, count).Select(i => Polar(radius * ring / 4, i))], false, close: true));
            }
        }

        List<Point> shape = [];
        for (int index = 0; index < count; index++)
        {
            Point edge = Polar(radius, index), at = Polar(radius * Math.Max(0, points[index].Value) / maximum, index), label = Polar(radius + 14, index);
            Line(dc, cx, cy, edge.X, edge.Y, geo.Grid);
            DrawText(dc, label.X, label.Y + 3, points[index].Category, geo.Label, 9, TextAlignment.Center);
            shape.Add(at);
            _hits.Add(new Hit { Series = si, Index = index, CX = at.X, CY = at.Y, Rect = new Rect(at.X - 8, at.Y - 8, 16, 16) });
        }

        Geometry path = PolyPath(shape, false, close: true);
        dc.DrawGeometry(s.Fill ? ModernTheme.Brush(VisualPaint.Alpha(color, s.FillOpacity)) : null, SeriesPen(color, 2, s.LineStyle), path);
    }

    private void PaintFunnel(DrawingContext dc, ChartSeries s, int si, Geo geo)
    {
        Rect p = geo.Plot;
        ChartPoint[] points = Points(si);
        double max = Math.Max(1, points.Max(v => Math.Max(0, v.Value)));
        double row = p.Height / points.Length;
        for (int index = 0; index < points.Length; index++)
        {
            ChartPoint point = points[index];
            double width = p.Width * Math.Max(s.Neck, Math.Max(0, point.Value) / max), x = p.Left + ((p.Width - width) / 2), y = p.Top + (index * row);
            double h = Math.Max(1, row - (s.ShowConversion ? 20 : 5));
            FillRect(dc, x, y, width, h, SeriesColor(s, si, index), 4);
            DrawText(dc, p.Left + (p.Width / 2), y + (h / 2) + 4, point.Category + "  " + PointLabel(s, point), Colors.White, 10, TextAlignment.Center);
            if (s.ShowConversion && index + 1 < points.Length)
            {
                string conversion = point.Value > 0 ? (points[index + 1].Value / point.Value * 100).ToString("0", CultureInfo.CurrentCulture) + "% →" : "—";
                DrawText(dc, p.Left + (p.Width / 2), y + h + 14, conversion, geo.Label, 9, TextAlignment.Center);
            }

            _hits.Add(new Hit { Series = si, Index = index, Kind = "stage", CX = x + (width / 2), CY = y + (h / 2), Rect = new Rect(x, y, width, h) });
        }
    }

    private void PaintTreemap(DrawingContext dc, ChartSeries s, int si, Geo geo)
    {
        ChartPoint[] points = Points(si);
        List<(ChartPoint Point, int Index, double Weight)> entries = [.. points.Select((pt, i) => (pt, i, Math.Max(0, pt.Size != 1 ? pt.Size : pt.Value))).Where(e => e.Item3 > 0).OrderByDescending(e => e.Item3)];

        void Split(List<(ChartPoint Point, int Index, double Weight)> items, double x, double y, double width, double height)
        {
            if (items.Count == 0)
            {
                return;
            }

            if (items.Count == 1)
            {
                (ChartPoint point, int index, _) = items[0];
                Color fill = point.ColorValue is double cv ? ToneColor(cv < 0 ? s.DownTone : s.UpTone) : SeriesColor(s, si, index);
                FillRect(dc, x + 1, y + 1, width - 2, height - 2, fill, 4);
                string text = TileLabel(s, point);
                if (text.Length == 0)
                {
                    text = point.Category;
                }

                int limit = Math.Max(0, (int)Math.Floor((width - 12) / 6));
                if (width > 24 && height > 20)
                {
                    DrawText(dc, x + 7, y + 17, text.Length > limit ? text[..Math.Max(0, limit - 1)] + "…" : text, Colors.White, 10);
                }

                if (width > 45 && height > 40)
                {
                    DrawText(dc, x + 7, y + 33, PointLabel(s, point), Colors.White, 10);
                }

                _hits.Add(new Hit { Series = si, Index = index, CX = x + (width / 2), CY = y + (height / 2), Rect = new Rect(x, y, Math.Max(0, width), Math.Max(0, height)) });
                return;
            }

            double total = items.Sum(e => e.Weight), sum = 0;
            int cut = 0;
            while (cut < items.Count - 1 && sum < total / 2)
            {
                sum += items[cut++].Weight;
            }

            double fraction = sum / total;
            if (width >= height)
            {
                Split(items[..cut], x, y, width * fraction, height);
                Split(items[cut..], x + (width * fraction), y, width * (1 - fraction), height);
            }
            else
            {
                Split(items[..cut], x, y, width, height * fraction);
                Split(items[cut..], x, y + (height * fraction), width, height * (1 - fraction));
            }
        }

        Split(entries, geo.Plot.Left, geo.Plot.Top, geo.Plot.Width, geo.Plot.Height);
    }

    private void PaintHeatmap(DrawingContext dc, ChartSeries s, int si, Geo geo, Color color)
    {
        Rect p = geo.Plot;
        ChartPoint[] points = Points(si);
        List<double> xs = [], ys = [];
        double max = 0;
        for (int index = 0; index < points.Length; index++)
        {
            double x = points[index].X ?? index, y = points[index].Y ?? 0;
            if (!xs.Contains(x))
            {
                xs.Add(x);
            }

            if (!ys.Contains(y))
            {
                ys.Add(y);
            }

            max = Math.Max(max, points[index].Value);
        }

        xs.Sort();
        ys.Sort();
        double width = (p.Width - 26) / Math.Max(1, xs.Count), height = (p.Height - 22) / Math.Max(1, ys.Count);
        for (int index = 0; index < points.Length; index++)
        {
            ChartPoint point = points[index];
            double x = p.Left + 26 + (xs.IndexOf(point.X ?? index) * width), y = p.Top + (ys.IndexOf(point.Y ?? 0) * height);
            int level = max > 0 ? (int)Math.Ceiling(Math.Max(0, point.Value) / max * (s.Levels - 1)) : 0;
            FillRect(dc, x + 1, y + 1, width - 2, height - 2, level > 0 ? VisualPaint.Alpha(color, 0.15 + (0.85 * level / Math.Max(1, s.Levels - 1))) : geo.Grid, 2);
            _hits.Add(new Hit { Series = si, Index = index, CX = x + (width / 2), CY = y + (height / 2), Rect = new Rect(x, y, Math.Max(0, width), Math.Max(0, height)) });
        }

        for (int i = 0; i < xs.Count; i++)
        {
            if (i % Math.Max(1, (int)Math.Ceiling(xs.Count / 8.0)) == 0)
            {
                DrawText(dc, p.Left + 26 + ((i + 0.5) * width), p.Bottom - 5, FormatValue(xs[i], XAxis), geo.Label, 9, TextAlignment.Center);
            }
        }

        for (int i = 0; i < ys.Count; i++)
        {
            DrawText(dc, p.Left + 20, p.Top + ((i + 0.5) * height) + 3, FormatValue(ys[i], YAxis), geo.Label, 9, TextAlignment.Right);
        }
    }

    /// <summary>The tooltip lines for the hovered point (category first), or null when no tooltip is shown.</summary>
    internal string[] TooltipLines
    {
        get
        {
            Hit hover = _hover;
            if (hover is null || hover.Kind is "legend" or "sliceLegend" || Tooltip == ChartTooltip.None || _tooltipText == "" || hover.Series >= Series.Count)
            {
                return null;
            }

            ChartSeries series = Series[hover.Series];
            ChartPoint[] points = Points(hover.Series);
            if (hover.Index < 0 || hover.Index >= points.Length)
            {
                return null;
            }

            ChartPoint point = points[hover.Index];
            if (_tooltipText is not null)
            {
                return _tooltipText.Split('\n');
            }

            List<string> lines = [point.Category];
            if (Tooltip == ChartTooltip.Shared)
            {
                for (int i = 0; i < Series.Count; i++)
                {
                    if (!Series[i].Visible)
                    {
                        continue;
                    }

                    ChartPoint match = Points(i).FirstOrDefault(sample => point.X.HasValue ? sample.X == point.X : sample.Category == point.Category);
                    if (match is not null)
                    {
                        lines.Add((Series[i].Name.Length > 0 ? Series[i].Name + ": " : "") + PointLabel(Series[i], match));
                    }
                }
            }
            else
            {
                lines.Add((series.Name.Length > 0 ? series.Name + ": " : "") + PointLabel(series, point));
            }

            return [.. lines];
        }
    }

    private void PaintOverlay(DrawingContext dc, Geo geo, double width, double height)
    {
        Rect p = geo.Plot;
        if (_drag is { } drag)
        {
            FillRect(dc, Math.Min(drag.X, drag.ToX), Math.Min(drag.Y, drag.ToY), Math.Abs(drag.ToX - drag.X), Math.Abs(drag.ToY - drag.Y), VisualPaint.Alpha(ToneColor(ChartTone.Primary), 0.13));
        }

        Hit hover = _hover;
        if (hover is null || hover.Kind is "legend" or "sliceLegend")
        {
            return;
        }

        if (Crosshair)
        {
            Line(dc, hover.CX, p.Top, hover.CX, p.Bottom, geo.Label, [3, 3]);
        }

        if (TooltipLines is not { } lines)
        {
            return;
        }

        VisualFont font = UIFont(11);
        double boxWidth = Math.Min(width - 10, Math.Max(85, lines.Max(l => VisualPaint.Measure(this, l, font).Width + 22)));
        double boxHeight = (lines.Length * 17) + 15;
        double left = Math.Min(width - boxWidth - 5, Math.Max(5, hover.CX + 12)), top = Math.Max(5, Math.Min(height - boxHeight - 5, hover.CY - boxHeight - 10));
        FillRect(dc, left, top, boxWidth, boxHeight, ModernTheme.Get(this, "ChartView.TooltipBack", "#172033", "#0B0F18"), 6);
        for (int i = 0; i < lines.Length; i++)
        {
            DrawText(dc, left + 10, top + 17 + (i * 17), lines[i], i == 0 ? ModernTheme.Get(this, "ChartView.TooltipTitle", "#B9C4D8", "#B9C4D8") : ModernTheme.Get(this, "ChartView.TooltipText", "#FFFFFF", "#FFFFFF"), 11);
        }
    }

    private Hit HitTest(double x, double y)
    {
        Hit nearest = null;
        double distance = 16;
        for (int i = _hits.Count - 1; i >= 0; i--)
        {
            Hit hit = _hits[i];
            if (hit.IsArc)
            {
                double dx = x - hit.ArcX, dy = y - hit.ArcY, r = Math.Sqrt((dx * dx) + (dy * dy));
                double angle = (((Math.Atan2(dy, dx) - hit.From) % (Math.PI * 2)) + (Math.PI * 4)) % (Math.PI * 2);
                if (r >= hit.Inner && r <= hit.Radius && angle <= hit.Sweep)
                {
                    return hit;
                }
            }
            else if (x >= hit.Rect.Left && x <= hit.Rect.Right && y >= hit.Rect.Top && y <= hit.Rect.Bottom)
            {
                return hit;
            }

            if (hit.Kind == "point")
            {
                double d = Math.Sqrt(((x - hit.CX) * (x - hit.CX)) + ((y - hit.CY) * (y - hit.CY)));
                if (d < distance)
                {
                    distance = d;
                    nearest = hit;
                }
            }
        }

        if (nearest is null && _geometry is { Cartesian: true } geo && geo.Plot.Contains(x, y))
        {
            double best = double.MaxValue;
            foreach (Hit hit in _hits)
            {
                if (hit.Index < 0 || hit.Series >= Series.Count || Series[hit.Series].ChartType is not (ChartType.Line or ChartType.Area or ChartType.RangeArea))
                {
                    continue;
                }

                double delta = Math.Abs(x - hit.CX);
                if (delta < best)
                {
                    best = delta;
                    nearest = hit;
                }
            }
        }

        return nearest;
    }

    private SeriesPointEventArgs ResolvePoint(Hit hit, bool legend = false)
    {
        int si = hit.Series;
        if (!IsEnabled || si < 0 || si >= Series.Count || si >= renderedPoints.Length)
        {
            return null;
        }

        if (legend && hit.Index < 0)
        {
            return new SeriesPointEventArgs(Series[si], si, -1, null);
        }

        if (hit.Index < 0 || hit.Index >= renderedPoints[si].Length || !Series[si].Visible)
        {
            return null;
        }

        return new SeriesPointEventArgs(Series[si], si, hit.Index, renderedPoints[si][hit.Index]);
    }

    private void SetHover(Hit hit)
    {
        Hit old = _hover;
        if ((old is not null && hit is not null && old.Series == hit.Series && old.Index == hit.Index && old.Kind == hit.Kind) || (old is null && hit is null))
        {
            return;
        }

        _hover = hit;
        _tooltipText = null;
        if (hit is not null && hit.Kind != "sliceLegend" && hit.Kind != "legend" && hit.Index >= 0 && Tooltip != ChartTooltip.None && ResolvePoint(hit) is { } point)
        {
            var args = new ChartTooltipEventArgs(point);
            OnTooltipShowing(args);
            if (args.Cancel || args.Text is not null)
            {
                _tooltipText = args.Cancel ? "" : args.Text;
            }
        }

        InvalidateVisual();
    }

    private void Activate(Hit hit)
    {
        if (hit is null)
        {
            return;
        }

        if (hit.Kind == "sliceLegend")
        {
            if (!_hiddenSlices.Remove((hit.Series, hit.Index)))
            {
                _hiddenSlices.Add((hit.Series, hit.Index));
            }

            _hover = null;
            InvalidateVisual();
        }

        if (hit.Kind == "slice" && hit.Series < Series.Count && Series[hit.Series].ExplodeOnClick)
        {
            if (!_exploded.Remove((hit.Series, hit.Index)))
            {
                _exploded.Add((hit.Series, hit.Index));
            }

            InvalidateVisual();
        }

        bool legend = hit.Kind is "legend" or "sliceLegend";
        if (ResolvePoint(hit, legend) is not { } point)
        {
            return;
        }

        switch (hit.Kind)
        {
            case "legend":
            case "sliceLegend":
                if (point.PointIndex < 0)
                {
                    point.Series.Visible = !point.Series.Visible;
                }

                OnLegendItemClick(point);
                break;
            case "slice":
                OnSliceClick(point);
                break;
            case "stage":
                OnStageClick(point);
                break;
            default:
                OnPointClick(point);
                break;
        }
    }

    private void ResetZoomCore()
    {
        if (_zoom is null)
        {
            return;
        }

        _zoom = null;
        _hover = null;
        InvalidateVisual();
        if (IsEnabled)
        {
            OnZoomChanged(new ChartZoomEventArgs(null, null, null, null));
        }
    }

    /// <summary>Applies a drag zoom rectangle given in local coordinates (as a completed mouse drag does).</summary>
    internal void ZoomTo(Rect rectangle)
    {
        if (_geometry is not { Cartesian: true } geo || ZoomMode == ChartZoomMode.Off)
        {
            return;
        }

        Zoom next = _zoom ?? new Zoom(null, null, null, null, null, null);
        if (ZoomMode != ChartZoomMode.Y && rectangle.Width > 4)
        {
            next = next with { XMin = geo.X.Inverse(rectangle.Left), XMax = geo.X.Inverse(rectangle.Right) };
        }

        if (ZoomMode != ChartZoomMode.X && rectangle.Height > 4)
        {
            next = next with
            {
                YMin = geo.Y.Inverse(rectangle.Bottom), YMax = geo.Y.Inverse(rectangle.Top),
                Y2Min = geo.Y2.Inverse(rectangle.Bottom), Y2Max = geo.Y2.Inverse(rectangle.Top),
            };
        }

        _zoom = next;
        _hover = null;
        InvalidateVisual();
        if (IsEnabled && !(next.XMin >= next.XMax) && !(next.YMin >= next.YMax))
        {
            OnZoomChanged(new ChartZoomEventArgs(next.XMin, next.XMax, next.YMin, next.YMax));
        }
    }

    /// <summary>Whether the chart is zoomed.</summary>
    internal bool IsZoomed => _zoom is not null;

    /// <summary>The plot area of the last rendering.</summary>
    internal Rect PlotBounds => _geometry?.Plot ?? Rect.Empty;

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsEnabled)
        {
            return;
        }

        Point position = e.GetPosition(this);
        if (_drag is { } drag && _geometry is { } geo)
        {
            Rect p = geo.Plot;
            drag.ToX = ZoomMode == ChartZoomMode.Y ? p.Right : Math.Clamp(position.X, p.Left, p.Right);
            drag.ToY = ZoomMode == ChartZoomMode.X ? p.Bottom : Math.Clamp(position.Y, p.Top, p.Bottom);
            InvalidateVisual();
        }
        else
        {
            SetHover(HitTest(position.X, position.Y));
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_drag is null)
        {
            SetHover(null);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
        {
            return;
        }

        Focus();
        e.Handled = true;
        if (e.ClickCount > 1)
        {
            ResetZoomCore();
            _down = null;
            return;
        }

        Point position = e.GetPosition(this);
        _down = position;
        CaptureMouse();
        if (ZoomMode != ChartZoomMode.Off && _geometry is { Cartesian: true } geo && geo.Plot.Contains(position))
        {
            Rect p = geo.Plot;
            _drag = new Drag { X = ZoomMode == ChartZoomMode.Y ? p.Left : position.X, Y = ZoomMode == ChartZoomMode.X ? p.Top : position.Y, ToX = position.X, ToY = position.Y };
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Drag drag = _drag;
        Point? start = _down;
        _drag = null;
        _down = null;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (!IsEnabled || start is not Point down)
        {
            InvalidateVisual();
            return;
        }

        e.Handled = true;
        Point position = e.GetPosition(this);
        double moved = Math.Sqrt(Math.Pow(position.X - down.X, 2) + Math.Pow(position.Y - down.Y, 2));
        if (drag is not null && moved > 6)
        {
            ZoomTo(new Rect(new Point(Math.Min(drag.X, drag.ToX), Math.Min(drag.Y, drag.ToY)), new Point(Math.Max(drag.X, drag.ToX), Math.Max(drag.Y, drag.ToY))));
        }
        else if (moved <= 6)
        {
            Activate(HitTest(position.X, position.Y));
            OnClick(EventArgs.Empty);
        }

        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag is not null)
        {
            _drag = null;
            _down = null;
            InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                ResetZoomCore();
                e.Handled = true;
                return;
            case Key.Enter:
            case Key.Space:
                Activate(_hover);
                e.Handled = true;
                return;
            case Key.Left:
            case Key.Right:
            case Key.Up:
            case Key.Down:
                if (_hits.Count == 0)
                {
                    return;
                }

                int current = _hover is null ? -1 : _hits.FindIndex(h => h.Series == _hover.Series && h.Index == _hover.Index && h.Kind == _hover.Kind);
                int delta = e.Key is Key.Left or Key.Up ? -1 : 1;
                SetHover(_hits[(current + delta + _hits.Count) % _hits.Count]);
                e.Handled = true;
                return;
        }
    }

    /// <summary>Renders the chart (without hover decorations) into a drawing of the control size.</summary>
    internal DrawingGroup RenderDrawing()
    {
        double width = Math.Max(1, ActualWidth > 0 ? ActualWidth : Width is double w && double.IsFinite(w) ? w : 520);
        double height = Math.Max(1, ActualHeight > 0 ? ActualHeight : Height is double h && double.IsFinite(h) ? h : 300);
        Hit hover = _hover;
        Drag drag = _drag;
        _hover = null;
        _drag = null;
        var drawing = new DrawingGroup();
        using (DrawingContext dc = drawing.Open())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            Render(dc, width, height);
            dc.Pop();
        }

        _hover = hover;
        _drag = drag;
        return drawing;
    }

    private void ExportImageCore(ChartImageFormat format, string fileName)
    {
        // Like the widget, replace the characters that are invalid in a download name (in the file name part only).
        string directory = IO.Path.GetDirectoryName(fileName) ?? "";
        string name = IO.Path.Combine(directory, string.Concat(IO.Path.GetFileName(fileName).Select(c => c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c)));
        DrawingGroup drawing = RenderDrawing();
        double width = Math.Max(1, ActualWidth > 0 ? ActualWidth : 520), height = Math.Max(1, ActualHeight > 0 ? ActualHeight : 300);
        if (format == ChartImageFormat.Png)
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawDrawing(drawing);
            }

            var bitmap = new Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(Media.Imaging.BitmapFrame.Create(bitmap));
            using IO.FileStream stream = IO.File.Create(name + ".png");
            encoder.Save(stream);
            return;
        }

        IO.File.WriteAllText(name + ".svg", VisualSvg.Write(drawing, width, height));
    }

    /// <summary>The hit regions (kind, series, index, center) of the last rendering.</summary>
    internal IReadOnlyList<(string Kind, int Series, int Index, Point Center)> HitRegions
        => [.. _hits.Select(h => (h.Kind, h.Series, h.Index, new Point(h.CX, h.CY)))];
}
