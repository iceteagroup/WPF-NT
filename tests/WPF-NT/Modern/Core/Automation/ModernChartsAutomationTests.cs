// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Mcp;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The automation API (IAutomationActions, IAutomationData) of the modern charts, gauges, calendars, schedulers, maps
/// and the media player: their rows, columns and details, and their actions, the click_* ones with real input (the
/// control's events run as for the user). Headless, in process.
/// </summary>
public sealed class ModernChartsAutomationTests : ModernTest
{
    private static readonly DateTime s_monday = new(2026, 3, 2);

    private static object Act(object control, string action, params (string Name, object Value)[] arguments)
        => ((IAutomationActions)control).Invoke(action, arguments.ToDictionary(a => a.Name, a => (object)a.Value));

    private static AutomationDataPage Data(object control, bool values = false, params string[] columns)
        => ((IAutomationData)control).GetData(0, 1000, new AutomationDataOptions(columns.Length == 0 ? null : columns, values));

    private static string Columns(AutomationDataPage page) => string.Join(",", page.Columns);

    private static string Actions(object control) => string.Join(",", ((IAutomationActions)control).GetActions().Select(a => a.Name));

    private static void Fails(Action action, string part)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex.GetType().Name == "AutomationException")
        {
            True(ex.Message.Contains(part, StringComparison.OrdinalIgnoreCase), ex.Message);
            return;
        }

        True(false, "an AutomationException with '" + part + "'");
    }

    [Test]
    public void ChartView_PointsDetailsAndRealClicks()
    {
        var chart = new ChartView { Name = "sales", Title = "Sales", Animated = false, Width = 480, Height = 300, ZoomMode = ChartZoomMode.X };
        chart.XAxis.Title = "Quarter";
        chart.YAxis.Title = "Revenue";
        var revenue = new ChartSeries { Name = "Revenue", ChartType = ChartType.Column };
        var cost = new ChartSeries { Name = "Cost", ChartType = ChartType.Line };
        string[] quarters = ["Q1", "Q2", "Q3", "Q4"];
        double[] values = [120, 180, 150, 210], costs = [80, 90, 95, 100];
        for (int i = 0; i < 4; i++)
        {
            revenue.Points.Add(new ChartPoint { Category = quarters[i], Value = values[i] });
            cost.Points.Add(new ChartPoint { Category = quarters[i], Value = costs[i] });
        }

        chart.Series.Add(revenue);
        chart.Series.Add(cost);
        var clicks = new List<SeriesPointEventArgs>();
        var legend = new List<SeriesPointEventArgs>();
        chart.PointClick += (_, e) => clicks.Add(e);
        chart.LegendItemClick += (_, e) => legend.Add(e);
        Host(chart, 520, 340);
        DoEvents();

        AutomationDataPage page = Data(chart, values: true);
        Equal("Series,Index,Category,X,Y,Value,Label,Visible", Columns(page));
        Equal(8, page.Count);
        Equal("Revenue", page.Rows[1][0]);
        Equal("Q2", page.Rows[1][2]);
        Equal(180.0, page.Rows[1][5]);
        Equal("180", page.Rows[1][6]);
        Equal("Cost", page.Rows[4][0]);
        Equal(180.0, page.Values![1][4]);
        Equal("chart", page.Details!["kind"]);
        Equal("Sales", page.Details["title"]);
        Equal("Quarter", ((Dictionary<string, object>)page.Details["x_axis"])["title"]);
        Equal(2, ((object[])page.Details["series"]).Length);
        Equal("Category,Value", Columns(Data(chart, false, "Category", "Value")));
        Equal("click_point,click_legend,zoom,reset_zoom", Actions(chart));

        Act(chart, "click_point", ("series", "Revenue"), ("point", "Q3"));
        DoEvents();
        Equal(1, clicks.Count);
        Equal(0, clicks[0].SeriesIndex);
        Equal(2, clicks[0].PointIndex);

        Act(chart, "click_point", ("series", 1), ("point", 3));
        DoEvents();
        Equal(2, clicks.Count);
        Equal("Cost", clicks[1].Series.Name);
        Equal(3, clicks[1].PointIndex);

        Act(chart, "click_legend", ("series", "Cost"));
        DoEvents();
        Equal(1, legend.Count);
        True(!cost.Visible, "the legend click hid the series");
        Fails(() => Act(chart, "click_point", ("series", "Cost"), ("point", 0)), "hidden");
        Fails(() => Act(chart, "click_point", ("series", "Revenue"), ("point", "Q9")), "no point");

        Act(chart, "zoom", ("x_min", 0.5), ("x_max", 2.5));
        True(chart.IsZoomed, "zoomed as a drag zoom does");
        Act(chart, "reset_zoom");
        True(!chart.IsZoomed, "reset");
    }

    [Test]
    public void Sparkline_SamplesAndHover()
    {
        var spark = new Sparkline { Width = 200, Height = 48, Values = [3, 8, 5, 12, 7] };
        var hovered = new List<int>();
        spark.PointHover += (_, e) => hovered.Add(e.Index);
        Host(spark, 240, 80);

        AutomationDataPage page = Data(spark);
        Equal("Index,Value,Text", Columns(page));
        Equal(5, page.Count);
        Equal(12.0, page.Rows[3][1]);
        Equal("sparkline", page.Details!["kind"]);
        Equal(7.0, page.Details["last"]);
        Equal(12.0, page.Details["high"]);

        Act(spark, "hover_point", ("index", 3));
        DoEvents();
        True(hovered.Contains(3), "PointHover for the sample under the pointer: " + string.Join(",", hovered));
        Fails(() => Act(spark, "hover_point", ("index", 9)), "out of range");
    }

    [Test]
    public void HeatmapCalendar_DaysClickAndRange()
    {
        var calendar = new HeatmapCalendar();
        calendar.SetDateRange(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30));
        var records = new List<object>();
        for (int i = 0; i < 92; i++)
        {
            records.Add(new { Date = new DateTime(2026, 7, 1).AddDays(i), Value = (double)(i % 10) });
        }

        calendar.DataSource = records;
        var clicked = new List<DateTime>();
        var ranges = new List<(DateTime, DateTime)>();
        calendar.CellClick += (_, e) => clicked.Add(e.Date);
        calendar.RangeSelected += (_, e) => ranges.Add((e.StartDate, e.EndDate));
        Host(calendar, 600, 200);

        AutomationDataPage page = Data(calendar, values: true);
        Equal("Date,Value,Level,Text", Columns(page));
        Equal(92, page.Count);
        Equal("2026-07-04", page.Rows[3][0]);
        Equal(3.0, page.Rows[3][1]);
        Equal(new DateTime(2026, 7, 4), page.Values![3][0]);
        Equal("heatmap", page.Details!["kind"]);
        Equal("2026-07-01", page.Details["start"]);
        Equal(9.0, page.Details["maximum"]);

        Act(calendar, "click_day", ("day", "2026-07-15"));
        DoEvents();
        Equal(1, clicked.Count);
        Equal(new DateTime(2026, 7, 15), clicked[0]);
        Act(calendar, "click_day", ("day", 90));
        DoEvents();
        Equal(new DateTime(2026, 9, 29), clicked[^1]);

        Act(calendar, "select_range", ("from", "2026-08-03"), ("to", "2026-08-12"));
        DoEvents();
        Equal(1, ranges.Count);
        Equal((new DateTime(2026, 8, 3), new DateTime(2026, 8, 12)), ranges[0]);
        Fails(() => Act(calendar, "click_day", ("day", "2027-01-01")), "not in the calendar");
    }

    [Test]
    public void MeterBar_RadialGauge_KpiPanel()
    {
        var meter = new MeterBar { Label = "Storage", Value = 70, Maximum = 100, Width = 300 };
        meter.Segments.Add(new MeterSegment("Photos", 40, MeterTone.Primary));
        meter.Segments.Add(new MeterSegment("Mail", 50, MeterTone.Warning));
        meter.Thresholds.Add(new MeterThreshold(80, MeterTone.Danger));
        var gauge = new RadialGauge { Label = "CPU", Value = 42, Minimum = 0, Maximum = 100, Width = 120, Height = 120 };
        gauge.Thresholds.Add(new MeterThreshold(90, MeterTone.Danger));
        var kpi = new KpiPanel { Title = "REVENUE", Value = "$440.6K", Trend = 12.5m, Caption = "vs last month", Clickable = true, Icon = "", Width = 260, Height = 140 };
        int clicks = 0, iconClicks = 0;
        kpi.Click += (_, _) => clicks++;
        kpi.IconClick += (_, _) => iconClicks++;
        Host(new StackPanel { Children = { meter, gauge, kpi } }, 320, 360);

        AutomationDataPage bar = Data(meter);
        Equal("Kind,Label,Value,Shown,Tone", Columns(bar));
        Equal(3, bar.Count);
        Equal("segment", bar.Rows[0][0]);
        Equal("Mail", bar.Rows[1][1]);
        Equal(30.0, bar.Rows[1][3]);
        Equal("threshold", bar.Rows[2][0]);
        Equal("meter", bar.Details!["kind"]);
        Equal(70.0, bar.Details["value"]);
        True(meter is not IAutomationActions, "a meter has no actions");

        AutomationDataPage dial = Data(gauge);
        Equal("Label,Value,Text,Minimum,Maximum,Tone", Columns(dial));
        Equal("CPU", dial.Rows[0][0]);
        Equal(42.0, dial.Rows[0][1]);
        Equal("gauge", dial.Details!["kind"]);
        True(gauge is not IAutomationActions, "a gauge has no actions");

        AutomationDataPage card = Data(kpi, values: true);
        Equal("Title,Value,Trend,Caption,Tone", Columns(card));
        Equal("$440.6K", card.Rows[0][1]);
        True(((string)card.Rows[0][2]).StartsWith("▲", StringComparison.Ordinal), "the trend as drawn: " + card.Rows[0][2]);
        Equal(12.5m, card.Values![0][2]);
        Equal("kpi", card.Details!["kind"]);

        Act(kpi, "click");
        DoEvents();
        Equal(1, clicks);
        Act(kpi, "click_icon");
        DoEvents();
        Equal(1, iconClicks);
        Equal(1, clicks);
        kpi.Clickable = false;
        Fails(() => Act(kpi, "click"), "not clickable");
    }

    private static GanttView CreateGantt()
    {
        var gantt = new GanttView { ShowToday = false, Width = 900, Height = 360 };
        gantt.Tasks.Add(new GanttTask { Id = "project", Text = "Website relaunch", Start = s_monday, End = s_monday.AddDays(12), Progress = 40 });
        gantt.Tasks.Add(new GanttTask { Id = "design", ParentId = "project", Text = "Design", Start = s_monday, End = s_monday.AddDays(4), Progress = 100 });
        gantt.Tasks.Add(new GanttTask { Id = "build", ParentId = "project", Text = "Build", Start = s_monday.AddDays(7), End = s_monday.AddDays(11), Progress = 30, DependsOn = ["design"] });
        gantt.Tasks.Add(new GanttTask { Id = "launch", Text = "Launch", Start = s_monday.AddDays(14), Milestone = true, DependsOn = ["build"] });
        return gantt;
    }

    [Test]
    public void GanttView_TasksClicksAndEdits()
    {
        GanttView gantt = CreateGantt();
        var clicks = new List<string>();
        var doubles = new List<string>();
        var moved = new List<string>();
        gantt.TaskClick += (_, e) => clicks.Add(e.Task.Id);
        gantt.TaskDoubleClick += (_, e) => doubles.Add(e.Task.Id);
        gantt.TaskMoved += (_, e) => moved.Add(e.Task.Id + " " + e.Start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Host(gantt, 940, 400);

        AutomationDataPage page = Data(gantt, values: true);
        Equal("Id,Text,Start,End,Progress,Milestone,Parent,Dependencies,Critical,Shown,Level,Tone", Columns(page));
        Equal(4, page.Count);
        Equal("build", page.Rows[2][0]);
        Equal("2026-03-09", page.Rows[2][2]);
        Equal(30.0, page.Rows[2][4]);
        Equal("project", page.Rows[2][6]);
        Equal("design", page.Rows[2][7]);
        Equal(1, page.Rows[2][10]);
        Equal(s_monday.AddDays(7), page.Values![2][2]);
        Equal("gantt", page.Details!["kind"]);

        Act(gantt, "click_task", ("task", "Build"));
        DoEvents();
        Equal("build", clicks.LastOrDefault());
        Act(gantt, "click_task", ("task", "launch"), ("double", true));
        DoEvents();
        Equal("launch", doubles.LastOrDefault());

        Act(gantt, "move_task", ("task", "build"), ("start", "2026-03-10"));
        Equal(s_monday.AddDays(8), gantt.Tasks[2].Start);
        Equal("build 2026-03-10", moved.LastOrDefault());
        Act(gantt, "set_progress", ("task", "build"), ("progress", 55));
        Equal(55.0, gantt.Tasks[2].Progress);

        Act(gantt, "collapse", ("task", "project"));
        AutomationDataPage collapsed = Data(gantt);
        Equal(false, collapsed.Rows.First(r => (string)r[0] == "design")[9]);
        Act(gantt, "click_task", ("task", "design"));
        DoEvents();
        Equal("design", clicks.LastOrDefault());

        gantt.AllowDrag = false;
        Fails(() => Act(gantt, "move_task", ("task", "build"), ("start", "2026-03-11")), "AllowDrag");
        Fails(() => Act(gantt, "click_task", ("task", "nothing")), "no task");
    }

    private static SchedulerView CreateScheduler()
    {
        var scheduler = new SchedulerView { Date = s_monday.AddDays(2), ShowCurrentTime = false, StartHour = 8, EndHour = 18, Width = 900, Height = 500 };
        scheduler.Resources.Add(new SchedulerResource { Id = "a", Text = "Room A" });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "review", Text = "Design review", Start = s_monday.AddDays(1).AddHours(14), End = s_monday.AddDays(1).AddHours(15), ResourceId = "a" });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "standup", Text = "Stand-up", Start = s_monday.AddDays(2).AddHours(9), End = s_monday.AddDays(2).AddHours(10) });
        return scheduler;
    }

    [Test]
    public void SchedulerView_OccurrencesClicksAndViews()
    {
        SchedulerView scheduler = CreateScheduler();
        var clicks = new List<string>();
        var slots = new List<DateTime>();
        var views = 0;
        scheduler.AppointmentClick += (_, e) => clicks.Add(e.Appointment.Id);
        scheduler.SlotDoubleClick += (_, e) => slots.Add(e.Start);
        scheduler.ViewChanged += (_, _) => views++;
        Host(scheduler, 940, 540);

        AutomationDataPage page = Data(scheduler, values: true);
        Equal("Id,Subject,Start,End,Resource,AllDay,Recurring,Tone", Columns(page));
        Equal(2, page.Count);
        Equal("Design review", page.Rows[0][1]);
        Equal("2026-03-03 14:00", page.Rows[0][2]);
        Equal("Room A", page.Rows[0][4]);
        Equal("a", page.Values![0][4]);
        Equal("scheduler", page.Details!["kind"]);
        Equal("Week", page.Details["view"]);
        Equal("2026-03-02", page.Details["range_start"]);

        Act(scheduler, "click_appointment", ("appointment", "Stand-up"));
        DoEvents();
        Equal("standup", clicks.LastOrDefault());
        Act(scheduler, "click_slot", ("start", "2026-03-05T11:00"), ("double", true));
        DoEvents();
        Equal(s_monday.AddDays(3).AddHours(11), slots.LastOrDefault());

        Act(scheduler, "move_appointment", ("appointment", "standup"), ("start", "2026-03-04T11:00"));
        Equal(s_monday.AddDays(2).AddHours(11), scheduler.Appointments[1].Start);
        Equal(s_monday.AddDays(2).AddHours(12), scheduler.Appointments[1].End);

        Act(scheduler, "set_view", ("view", "Day"));
        DoEvents();
        Equal(SchedulerViewMode.Day, scheduler.View);
        True(views >= 1, "ViewChanged");
        Act(scheduler, "navigate", ("direction", "next"));
        DoEvents();
        Equal(s_monday.AddDays(3), scheduler.Date);
        Act(scheduler, "go_to_date", ("date", "2026-04-01"));
        Equal(new DateTime(2026, 4, 1), scheduler.RangeStart);
        Fails(() => Act(scheduler, "click_slot", ("start", "2026-03-05T11:00")), "visible range");
    }

    private const string Regions = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "id": "north", "properties": { "name": "Northern territory", "value": 12 },
            "geometry": { "type": "Polygon", "coordinates": [[[8, 52], [11, 52], [11, 54.5], [8, 54.5], [8, 52]]] } },
          { "type": "Feature", "id": "south", "properties": { "name": "Southern territory", "value": 3 },
            "geometry": { "type": "Polygon", "coordinates": [[[10, 47.3], [13.2, 47.3], [13.2, 49.3], [10, 49.3], [10, 47.3]]] } }
        ] }
        """;

    [Test]
    public void MapView_MarkersRegionsAndView()
    {
        var map = new MapView { Center = new GeoPoint(51, 10), Zoom = 5, Regions = Regions, Width = 600, Height = 420 };
        map.Markers.Add(new MapMarker { Location = new GeoPoint(53.5511, 9.9937), Text = "Hamburg", Badge = "12" });
        map.Markers.Add(new MapMarker { Location = new GeoPoint(52.52, 13.40), Text = "Berlin" });
        map.Markers.Add(new MapMarker { Location = new GeoPoint(52.40, 13.06), Text = "Potsdam" });
        var markers = new List<string>();
        var regions = new List<string>();
        var places = new List<GeoPoint>();
        map.MarkerClick += (_, e) => markers.Add(e.Marker.Text);
        map.RegionClick += (_, e) => regions.Add(e.FeatureId);
        map.MapClick += (_, e) => places.Add(e.Location);
        Host(map, 640, 460);
        DoEvents();

        AutomationDataPage page = Data(map);
        Equal("Kind,Id,Text,Badge,Latitude,Longitude,Value,Shown,Tone", Columns(page));
        Equal(5, page.Count);
        Equal("marker", page.Rows[0][0]);
        Equal("Hamburg", page.Rows[0][2]);
        Equal("12", page.Rows[0][3]);
        Equal("region", page.Rows[3][0]);
        Equal("north", page.Rows[3][1]);
        Equal(12.0, page.Rows[3][6]);
        Equal("map", page.Details!["kind"]);
        Equal(5, page.Details["zoom"]);

        Act(map, "click_marker", ("marker", "Hamburg"));
        DoEvents();
        Equal("Hamburg", markers.LastOrDefault());
        Act(map, "click_marker", ("marker", "Potsdam"));
        DoEvents();
        Equal("Potsdam", markers.LastOrDefault());

        Act(map, "center", ("latitude", 51.0), ("longitude", 10.0), ("zoom", 5));
        DoEvents();
        Act(map, "click_region", ("region", "Southern territory"));
        DoEvents();
        Equal("south", regions.LastOrDefault());
        Act(map, "click_map", ("latitude", 50.5), ("longitude", 6.0));
        DoEvents();
        Equal(1, places.Count);
        True(Math.Abs(places[0].Latitude - 50.5) < 0.2 && Math.Abs(places[0].Longitude - 6.0) < 0.2, "MapClick at the location: " + places[0]);

        // The view changed and the map has not rendered since (an agent's actions in a row): the click still lands
        // inside the region, not where its outline was in the old view.
        Act(map, "center", ("latitude", 40.0), ("longitude", -20.0), ("zoom", 4));
        Act(map, "click_region", ("region", "Northern territory"));
        DoEvents();
        Equal("north", regions.LastOrDefault());
        // A small region under a marker chip at a low zoom (Hamburg's chip covers most of it): the map is zoomed in until
        // a point of the region is clear of the chips, and the click is the region's, not the chip's.
        Act(map, "center", ("latitude", 51.0), ("longitude", 10.0), ("zoom", 2));
        int markerClicks = markers.Count;
        Act(map, "click_region", ("region", "Northern territory"));
        DoEvents();
        Equal("north", regions.LastOrDefault());
        Equal(markerClicks, markers.Count);
        True(map.Zoom > 2, "zoomed in to reach the region: " + map.Zoom);

        Act(map, "center", ("latitude", 51.0), ("longitude", 10.0), ("zoom", 5));
        Act(map, "click_marker", ("marker", "Berlin"));
        DoEvents();
        Equal("Berlin", markers.LastOrDefault());

        int zoom = map.Zoom;
        Act(map, "zoom_in");
        DoEvents();
        Equal(zoom + 1, map.Zoom);
        Act(map, "zoom", ("level", 3));
        Equal(3, map.Zoom);
        Fails(() => Act(map, "click_marker", ("marker", "Paris")), "no marker");
    }

    [Test]
    public void MediaPlayerView_StateAndPlayback()
    {
        var player = new MediaPlayerView { Source = new Uri("headless://audio?duration=3"), Title = "Morning Tone", Width = 400 };
        Host(player, 440, 160);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (player.State is MediaPlayerViewState.Loading or MediaPlayerViewState.Closed && watch.ElapsedMilliseconds < 8000)
        {
            DoEvents();
            Thread.Sleep(5);
        }

        AutomationDataPage page = Data(player, values: true);
        Equal("Source,State,Position,Duration,Playing,Volume,Muted,Speed", Columns(page));
        Equal("headless://audio?duration=3", page.Rows[0][0]);
        Equal("0:03", page.Rows[0][3]);
        Equal(3.0, page.Values![0][3]);
        Equal("media", page.Details!["kind"]);
        Equal("Morning Tone", page.Details["title"]);

        Act(player, "set_volume", ("volume", 0.25));
        Equal(0.25, player.Volume);
        Act(player, "mute");
        True(player.IsMuted, "muted");
        Act(player, "set_speed", ("speed", 1.5));
        Equal(1.5, player.SpeedRatio);
        Fails(() => Act(player, "set_speed", ("speed", 3)), "no speed");
        Act(player, "seek", ("position", "0:02"));
        Equal(TimeSpan.FromSeconds(2), player.Position);

        Act(player, "click_button", ("button", "play"));
        DoEvents();
        True(player.IsPlaying, "the real click on the play button plays: " + player.State);
        Act(player, "pause");
        True(!player.IsPlaying, "paused");

        var empty = new MediaPlayerView();
        Fails(() => Act(empty, "play"), "no Source");
    }

    [Test]
    public void Mcp_DataAndInvokeErrors()
    {
        var calendar = new HeatmapCalendar { Name = "activity" };
        calendar.SetDateRange(new DateTime(2026, 7, 1), new DateTime(2026, 7, 31));
        Host(calendar, 600, 200);

        JsonObject data = McpTests.Call("data", new JsonObject { ["target"] = "activity", ["limit"] = 2 });
        Equal("heatmap", data["kind"]?.ToString());
        True(data["rows"]!.ToJsonString().StartsWith("[[\"2026-07-01\",0,0,", StringComparison.Ordinal), data["rows"]!.ToJsonString());
        Equal(31, global::WpfNt.Mcp.McpWire.Int(data["count"]));

        JsonObject actions = McpTests.Call("actions", new JsonObject { ["target"] = "activity" });
        True(actions.ToJsonString().Contains("click_day", StringComparison.Ordinal), actions.ToJsonString());

        int before = McpDiagnostics.Sequence;
        try
        {
            McpTests.Call("invoke", new JsonObject { ["target"] = "activity", ["action"] = "click_day", ["arguments"] = new JsonObject { ["day"] = "2026-08-15" } });
            True(false, "a day out of the calendar fails");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("not in the calendar", StringComparison.Ordinal), ex.Message);
        }

        Equal(before, McpDiagnostics.Sequence);
    }
}
