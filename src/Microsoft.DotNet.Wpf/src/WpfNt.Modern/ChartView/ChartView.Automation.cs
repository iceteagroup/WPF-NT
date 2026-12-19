// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a chart and do with it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. The rows are the points of every series (data binding resolved, as drawn);
// click_point and click_legend are real clicks at the centre of the point's (bar's, slice's, tile's) hit region of the
// last rendering, so PointClick, SliceClick, StageClick and LegendItemClick run as for the user.
public partial class ChartView : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_chartSeries = PlatformAutomation.Parameter("series", typeof(object), "The series: its index or name (default: the first series that has the point).", required: false);
    private static readonly AutomationActionParameter s_chartPoint = PlatformAutomation.Parameter("point", typeof(object), "The point: its index in the series, or its category.");

    private static readonly AutomationActionTable s_chartActions = new(
        AutomationActionTable.Action<ChartView>("click_point", "A real click on a point (a marker, bar, slice, funnel stage, tile or cell): raises PointClick, SliceClick or StageClick.",
            [s_chartSeries, s_chartPoint], (c, a) => c.AutomationClickPoint(PlatformAutomation.TextArgument(a, "series") is null ? null : a["series"], PlatformAutomation.Required(a, "point"))),
        AutomationActionTable.Action<ChartView>("click_legend", "A real click on a legend item: shows or hides the series (or a pie slice) and raises LegendItemClick.",
            [PlatformAutomation.Parameter("series", typeof(object), "The series: its index or name."),
             PlatformAutomation.Parameter("point", typeof(object), "For a pie, donut or polar area: the slice (its index or category).", required: false)],
            (c, a) => c.AutomationClickLegend(PlatformAutomation.Required(a, "series"), PlatformAutomation.TextArgument(a, "point") is null ? null : a["point"])),
        AutomationActionTable.Action<ChartView>("zoom", "Zooms to a range of the axes, as a drag zoom does (ZoomMode must allow it): x_min/x_max (category positions 0..n-1 for a category axis), y_min/y_max.",
            [PlatformAutomation.Parameter("x_min", typeof(double), "The first X value.", required: false), PlatformAutomation.Parameter("x_max", typeof(double), "The last X value.", required: false),
             PlatformAutomation.Parameter("y_min", typeof(double), "The lowest Y value.", required: false), PlatformAutomation.Parameter("y_max", typeof(double), "The highest Y value.", required: false)],
            (c, a) => c.AutomationZoom(a)),
        AutomationActionTable.Action<ChartView>("reset_zoom", "Resets the zoom to the full data range (as a double click or Escape).", [], (c, _) =>
        {
            c.ResetZoomCore();
            return DrawnControlAutomation.Result(("zoomed", c.IsZoomed));
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_chartActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_chartActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        ChartPoint[][] points = RenderedPoints;
        var rows = new List<(int Series, int Index, ChartPoint Point)>();
        for (int s = 0; s < Series.Count && s < points.Length; s++)
        {
            for (int i = 0; i < points[s].Length; i++)
            {
                rows.Add((s, i, points[s][i]));
            }
        }

        object[] Row((int Series, int Index, ChartPoint Point) r, bool raw)
        {
            ChartSeries series = Series[r.Series];
            ChartAxis yAxis = series.SecondaryAxis ? Y2Axis : YAxis;
            ChartPoint p = r.Point;
            double y = p.Y ?? p.Value;
            bool visible = series.Visible && !_hiddenSlices.Contains((r.Series, r.Index));
            return raw
                ? [SeriesName(series, r.Series), r.Index, p.Category, p.X, y, p.Value, PointLabel(series, p), visible]
                : [SeriesName(series, r.Series), r.Index, p.Category, p.X is double x ? FormatValue(x, XAxis) : null, FormatValue(y, yAxis), p.Value, PointLabel(series, p), visible];
        }

        var details = new Dictionary<string, object>
        {
            ["kind"] = "chart",
            ["title"] = Title,
            ["series"] = Series.Select((s, i) => (object)new Dictionary<string, object>
            {
                ["index"] = i,
                ["name"] = SeriesName(s, i),
                ["type"] = s.ChartType.ToString(),
                ["visible"] = s.Visible,
                ["points"] = i < points.Length ? points[i].Length : 0,
                ["axis"] = s.SecondaryAxis ? "y2" : "y",
            }).ToArray(),
            ["x_axis"] = Axis(XAxis),
            ["y_axis"] = Axis(YAxis),
            ["y2_axis"] = Axis(Y2Axis),
            ["zoom_mode"] = ZoomMode.ToString(),
            ["zoomed"] = IsZoomed,
            ["zoom"] = _zoom is { } z ? new Dictionary<string, object> { ["x_min"] = z.XMin, ["x_max"] = z.XMax, ["y_min"] = z.YMin, ["y_max"] = z.YMax } : null,
            ["hidden_slices"] = _hiddenSlices.Select(h => (object)new Dictionary<string, object> { ["series"] = h.Item1, ["point"] = h.Item2 }).ToArray(),
            ["data_error"] = DataError,
            ["columns"] = new object[]
            {
                Column("Series", "the series' name"), Column("Index", "the point's index in its series"), Column("Category", "the category label"),
                Column("X", "the numeric X (scatter, bubble), formatted by the X axis"), Column("Y", "the Y (or the value), formatted by its Y axis"),
                Column("Value", "the sample value"), Column("Label", "the value label (the series' LabelFormat)"), Column("Visible", "whether it is shown (series and slice)"),
            },
        };

        return DrawnControlAutomation.Page(rows, offset, limit, options, ["Series", "Index", "Category", "X", "Y", "Value", "Label", "Visible"],
            r => Row(r, raw: false), r => Row(r, raw: true), details);

        static Dictionary<string, object> Axis(ChartAxis axis) => new() { ["title"] = axis.Title, ["format"] = axis.Format, ["min"] = axis.Min, ["max"] = axis.Max };
        static object Column(string name, string description) => new Dictionary<string, object> { ["name"] = name, ["description"] = description };
    }

    private int AutomationSeries(object what)
    {
        string[] names = [.. Series.Select((s, i) => SeriesName(s, i))];
        return PlatformAutomation.IndexIn(names, what, n => n, "series");
    }

    private int AutomationPoint(int series, object what)
    {
        ChartPoint[] points = RenderedPoints[series];
        return PlatformAutomation.IndexIn(points, what, p => p.Category, "point");
    }

    /// <summary>The hit region of the last rendering (laid out and rendered first).</summary>
    private Hit AutomationHit(Func<Hit, bool> match)
    {
        UpdateLayout();
        Hit hit = _hits.LastOrDefault(match);
        if (hit is null)
        {
            InvalidateVisual();
            UpdateLayout();
            hit = _hits.LastOrDefault(match);
        }

        return hit;
    }

    private static Rect HitArea(Hit hit) => !hit.IsArc && !hit.Rect.IsEmpty && hit.Rect.Width > 0 && hit.Rect.Height > 0
        ? hit.Rect
        : DrawnControlAutomation.Around(new Point(hit.CX, hit.CY));

    private object AutomationClickPoint(object seriesArgument, object pointArgument)
    {
        if (!IsEnabled)
        {
            throw new AutomationException("the chart is disabled");
        }

        int series = -1, index = -1;
        if (seriesArgument is not null)
        {
            series = AutomationSeries(seriesArgument);
            index = AutomationPoint(series, pointArgument);
        }
        else
        {
            AutomationException first = null;
            for (int s = 0; s < Series.Count && series < 0; s++)
            {
                try
                {
                    index = AutomationPoint(s, pointArgument);
                    series = s;
                }
                catch (AutomationException ex)
                {
                    first ??= ex;
                }
            }

            if (series < 0)
            {
                throw first ?? new AutomationException("the chart has no series");
            }
        }

        if (!Series[series].Visible)
        {
            throw new AutomationException($"the series '{SeriesName(Series[series], series)}' is hidden (click_legend shows it)");
        }

        Hit hit = AutomationHit(h => h.Series == series && h.Index == index && h.Kind is "point" or "slice" or "stage")
            ?? throw new AutomationException($"the point {index} of '{SeriesName(Series[series], series)}' is not drawn (hidden, zoomed away, or the chart is not shown)");
        ChartPoint point = RenderedPoints[series][index];
        return DrawnControlAutomation.With(PlatformAutomation.ClickAt(this, HitArea(hit), what: $"{SeriesName(Series[series], series)} {point.Category}".Trim()),
            ("series", SeriesName(Series[series], series)), ("index", index), ("category", point.Category), ("value", point.Value));
    }

    private object AutomationClickLegend(object seriesArgument, object pointArgument)
    {
        int series = AutomationSeries(seriesArgument);
        int index = pointArgument is null ? -1 : AutomationPoint(series, pointArgument);
        Hit hit = AutomationHit(h => h.Series == series && h.Index == index && h.Kind is "legend" or "sliceLegend")
            ?? throw new AutomationException($"the legend has no item for '{SeriesName(Series[series], series)}'{(index >= 0 ? " " + index : "")}");
        Dictionary<string, object> clicked = PlatformAutomation.ClickAt(this, hit.Rect, what: SeriesName(Series[series], series));
        return DrawnControlAutomation.With(clicked, ("visible", index < 0 ? Series[series].Visible : !_hiddenSlices.Contains((series, index))));
    }

    private object AutomationZoom(IReadOnlyDictionary<string, object> arguments)
    {
        if (ZoomMode == ChartZoomMode.Off)
        {
            throw new AutomationException("the chart does not zoom (ZoomMode is Off)");
        }

        UpdateLayout();
        if (_geometry is not { Cartesian: true } geo)
        {
            throw new AutomationException("only a cartesian chart zooms");
        }

        Rect plot = geo.Plot;
        double? xMin = DrawnControlAutomation.OptionalNumber(arguments, "x_min"), xMax = DrawnControlAutomation.OptionalNumber(arguments, "x_max");
        double? yMin = DrawnControlAutomation.OptionalNumber(arguments, "y_min"), yMax = DrawnControlAutomation.OptionalNumber(arguments, "y_max");
        if (xMin is null && xMax is null && yMin is null && yMax is null)
        {
            throw new AutomationException("give x_min/x_max and/or y_min/y_max");
        }

        double left = xMin is double a ? geo.X.Map(a) : plot.Left, right = xMax is double b ? geo.X.Map(b) : plot.Right;
        double bottom = yMin is double c ? geo.Y.Map(c) : plot.Bottom, top = yMax is double d ? geo.Y.Map(d) : plot.Top;
        ZoomTo(new Rect(new Point(Math.Min(left, right), Math.Min(top, bottom)), new Point(Math.Max(left, right), Math.Max(top, bottom))));
        return DrawnControlAutomation.Result(("zoomed", IsZoomed), ("x_min", _zoom?.XMin), ("x_max", _zoom?.XMax), ("y_min", _zoom?.YMin), ("y_max", _zoom?.YMax));
    }
}
