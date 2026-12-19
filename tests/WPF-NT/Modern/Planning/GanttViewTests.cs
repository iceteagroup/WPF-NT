// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;

namespace WpfNt.Modern.Tests.Planning;

/// <summary>GanttView: scheduling rules, drag move/resize/progress/link, expand, zoom, 3000 tasks, snapshots.</summary>
public sealed class GanttViewTests : ModernTest
{
    private static readonly DateTime s_monday = new(2026, 3, 2);

    private static GanttView CreateGantt()
    {
        GanttView gantt = new() { TimeScale = GanttTimeScale.Days, ShowToday = false };
        gantt.Tasks.Add(new GanttTask { Id = "project", Text = "Website relaunch", Start = s_monday, End = s_monday.AddDays(12), Progress = 40, Tone = MeterTone.Neutral });
        gantt.Tasks.Add(new GanttTask { Id = "design", ParentId = "project", Text = "Design", Start = s_monday, End = s_monday.AddDays(4), Progress = 100, Tone = MeterTone.Success });
        gantt.Tasks.Add(new GanttTask { Id = "build", ParentId = "project", Text = "Build", Start = s_monday.AddDays(7), End = s_monday.AddDays(11), Progress = 30, DependsOn = new[] { "design" } });
        gantt.Tasks.Add(new GanttTask { Id = "review", ParentId = "project", Text = "Review", Start = s_monday.AddDays(11), End = s_monday.AddDays(12), Tone = MeterTone.Warning, DependsOn = new[] { "build" } });
        gantt.Tasks.Add(new GanttTask { Id = "launch", Text = "Launch", Start = s_monday.AddDays(14), Milestone = true, Tone = MeterTone.Danger, DependsOn = new[] { "review" } });
        return gantt;
    }

    /// <summary>The gallery project (wisej gallery.js).</summary>
    private static GanttView CreateGalleryGantt()
    {
        GanttView gantt = new() { ShowToday = false };
        gantt.Tasks.Add(new GanttTask { Id = "plan", Text = "Plan release", Start = new DateTime(2026, 9, 21), End = new DateTime(2026, 10, 2), Progress = 100, Tone = MeterTone.Primary });
        gantt.Tasks.Add(new GanttTask { Id = "design", ParentId = "plan", Text = "Design", Start = new DateTime(2026, 9, 23), End = new DateTime(2026, 10, 6), Progress = 75, Tone = MeterTone.Success });
        gantt.Tasks.Add(new GanttTask { Id = "build", ParentId = "plan", Text = "Build", Start = new DateTime(2026, 10, 3), End = new DateTime(2026, 10, 18), Progress = 42, Tone = MeterTone.Warning, DependsOn = new[] { "design" } });
        gantt.Tasks.Add(new GanttTask { Id = "launch", Text = "Launch", Start = new DateTime(2026, 10, 20), End = new DateTime(2026, 10, 20), Milestone = true, Tone = MeterTone.Danger, DependsOn = new[] { "build" } });
        return gantt;
    }

    private static Point At(GanttView gantt, double x, double y) => PointIn(gantt, new Point(x, y));

    [Test]
    public void Defaults_AndValidation()
    {
        var gantt = new GanttView();
        Equal(GanttTimeScale.Weeks, gantt.TimeScale);
        Equal(260, gantt.TaskListWidth);
        True(gantt.ShowToday && gantt.ShowProgress && gantt.AllowDrag && gantt.AllowResize && gantt.AllowLink && !gantt.CriticalPath);
        Equal("Id", gantt.IdMember);
        Throws<ArgumentException>(() => gantt.TaskListWidth = 50);
        Throws<ArgumentException>(() => gantt.TimeScale = (GanttTimeScale)9);
        Throws<ArgumentException>(() => gantt.DataSource = 5);
        gantt.Tasks.Add(new GanttTask { Id = "a", Start = s_monday, End = s_monday.AddDays(1) });
        Throws<ArgumentException>(() => gantt.Tasks.Add(new GanttTask { Id = "a", Start = s_monday, End = s_monday.AddDays(1) }));
        gantt.Tasks.Add(new GanttTask { Id = "b", Start = s_monday, End = s_monday.AddDays(1), DependsOn = new[] { "a" } });
        Throws<ArgumentException>(() => gantt.Tasks[0].DependsOn = new[] { "b" });
        Throws<ArgumentException>(() => gantt.Tasks.Add(new GanttTask { Id = "c", DependsOn = new[] { "c" } }));
        Throws<ArgumentException>(() => gantt.Tasks.Add(new GanttTask { Id = "d", Start = s_monday, End = s_monday }));
    }

    [Test]
    public void DataSource_ProjectsRecords_AndWritesBack()
    {
        var records = new List<Dictionary<string, object>>
        {
            new() { ["Id"] = "a", ["Text"] = "Alpha", ["Start"] = s_monday, ["End"] = s_monday.AddDays(2), ["Progress"] = 10.0 },
            new() { ["Id"] = "b", ["Text"] = "Beta", ["Start"] = s_monday.AddDays(3), ["End"] = s_monday.AddDays(5), ["Tone"] = "Success" },
        };
        var gantt = new GanttView { DataSource = records };
        Equal(2, gantt.Tasks.Count);
        Equal(MeterTone.Success, gantt.Tasks[1].Tone);
        True(gantt.SetTaskProgress(gantt.Tasks[0], 70));
        Equal(70.0, (double)records[0]["Progress"]);
        True(gantt.AddDependency(gantt.Tasks[0], gantt.Tasks[1]));
        Equal("a", ((string[])records[1]["DependsOn"])[0]);
    }

    [Test]
    public void DragBar_MovesTaskByWorkingDays_AndCancelRejects()
    {
        GanttView gantt = CreateGantt();
        HeadlessWindow window = Host(gantt, 900, 360);
        GanttTask design = gantt.Tasks[1];
        List<string> log = new();
        gantt.TaskMoving += (s, e) => log.Add($"{e.Operation} {e.Start:MM-dd} {e.End:MM-dd}");
        gantt.TaskMoved += (s, e) => log.Add("moved");
        Rect bar = gantt.GetTaskBounds(design);

        // Design (Monday to Friday, four working days) + 1 day keeps four working days: Tuesday to Saturday (exclusive).
        Point from = At(gantt, bar.X + (bar.Width / 2), bar.Y + 10);
        window.MouseMove(from.X, from.Y);
        window.MouseDown(from.X, from.Y);
        window.MouseMove(from.X + 20, from.Y);
        window.MouseMove(from.X + 42, from.Y);
        DoEvents();
        True(gantt.IsMouseCaptured);
        SchedulerViewTests.SnapshotFresh(window, gantt, "GanttView.dragging");
        window.MouseUp(from.X + 42, from.Y);
        DoEvents();
        Equal("Move 03-03 03-07|moved", string.Join("|", log));
        Equal(new DateTime(2026, 3, 3), design.Start);

        // Moving "build" after its successor is rejected (dependency order).
        True(!gantt.RescheduleTask(gantt.Tasks[2], s_monday.AddDays(20), s_monday.AddDays(22), resize: true));

        gantt.TaskMoving += (s, e) => e.Cancel = true;
        True(!gantt.RescheduleTask(design, design.Start.AddDays(1), design.End.AddDays(1)));
        DoEvents();
    }

    [Test]
    public void ResizeEndAndProgress()
    {
        GanttView gantt = CreateGantt();
        HeadlessWindow window = Host(gantt, 900, 360);
        GanttTask design = gantt.Tasks[1];
        Rect bar = gantt.GetTaskBounds(design);
        int resized = 0, progressed = 0;
        gantt.TaskResized += (s, e) => resized++;
        gantt.ProgressChanged += (s, e) => progressed++;

        // Select it first (the handles act on the selected task), then drag the right edge one day back.
        Point select = At(gantt, bar.X + 20, bar.Y + 10);
        window.Click(select.X, select.Y);
        Point edge = At(gantt, bar.Right - 2, bar.Y + 10);
        window.Drag(edge.X, edge.Y, edge.X - 44, edge.Y, 4);
        DoEvents();
        Equal(1, resized);
        Equal(s_monday.AddDays(3), design.End);

        // Drag the progress handle (bottom edge at 100%) to the middle.
        bar = gantt.GetTaskBounds(design);
        Point handle = At(gantt, bar.Right, bar.Bottom);
        window.Drag(handle.X, handle.Y, handle.X - (bar.Width / 2), handle.Y, 4);
        DoEvents();
        Equal(1, progressed);
        Near(50, design.Progress, 2);

        True(gantt.SetTaskProgress(design, 20));
        Equal(20.0, design.Progress);
    }

    [Test]
    public void LinkDrag_AddsDependency_AndExpandCollapse()
    {
        GanttView gantt = CreateGantt();
        HeadlessWindow window = Host(gantt, 900, 360);
        GanttTask design = gantt.Tasks[1], launch = gantt.Tasks[4];
        Rect bar = gantt.GetTaskBounds(design);
        Point select = At(gantt, bar.X + 20, bar.Y + 10);
        window.Click(select.X, select.Y);
        Rect target = gantt.GetTaskBounds(launch);
        Point link = At(gantt, bar.Right + 9, bar.Y + 14);
        Point to = At(gantt, target.X, target.Y + 10);
        window.MouseMove(link.X, link.Y);
        window.MouseDown(link.X, link.Y);
        window.MouseMove(link.X + 30, link.Y + 30);
        window.MouseMove(to.X, to.Y);
        DoEvents();
        SchedulerViewTests.SnapshotFresh(window, gantt, "GanttView.linking");
        window.MouseUp(to.X, to.Y);
        DoEvents();
        True(launch.DependsOn.Contains("design"));

        // Collapsing the summary hides its children; Right expands again.
        int clicks = 0;
        gantt.TaskClick += (s, e) => clicks++;
        Rect project = gantt.GetTaskBounds(gantt.Tasks[0]);
        Point expander = At(gantt, 20, project.Y + 10);
        window.Click(expander.X, expander.Y);
        DoEvents();
        True(gantt.GetTaskBounds(design).IsEmpty);
        Equal(0, clicks);
        window.Key(OrgChartTests.VK_RIGHT);
        True(!gantt.GetTaskBounds(design).IsEmpty);
        window.Key(OrgChartTests.VK_RETURN);
        Equal(1, clicks);
        DoEvents();
    }

    [Test]
    public void CtrlWheel_ZoomsTheTimeScale_And3000TasksStayFast()
    {
        GanttView gantt = new() { TimeScale = GanttTimeScale.Weeks };
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 3000; i++)
        {
            gantt.Tasks.Add(new GanttTask { Id = "t" + i, Text = "Task " + i, Start = s_monday.AddDays(i % 60), End = s_monday.AddDays((i % 60) + 3), Progress = i % 100, DependsOn = i > 0 && i % 3 == 0 ? new[] { "t" + (i - 3) } : null, Tone = (MeterTone)(i % 5) });
        }

        long add = watch.ElapsedMilliseconds;
        watch.Restart();
        HeadlessWindow window = Host(gantt, 800, 400);
        long first = watch.ElapsedMilliseconds;
        True(gantt.RenderedRows < 12, $"virtualized: {gantt.RenderedRows} rows drawn");

        InputState.SetKey(OrgChartTests.VK_CONTROL, true);
        try
        {
            window.Wheel(500, 200, 1);
        }
        finally
        {
            InputState.SetKey(OrgChartTests.VK_CONTROL, false);
        }

        DoEvents();
        Equal(GanttTimeScale.Days, gantt.TimeScale);
        watch.Restart();
        for (int i = 0; i < 20; i++)
        {
            window.Wheel(500, 200, -10);
            DoEvents();
        }

        long scroll = watch.ElapsedMilliseconds;
        True(gantt.ScrollOffset.Y > 1000);

        // Drag a bar deep in the list.
        GanttTask task = gantt.Tasks.First(t => int.Parse(t.Id.Substring(1)) % 3 != 0 && gantt.GetTaskBounds(t) is { IsEmpty: false } r && r.Y > 80 && r.Bottom < 370);
        gantt.ScrollTo(task.Start.AddDays(-2));
        DoEvents();
        Rect bar = gantt.GetTaskBounds(task);
        DateTime start = task.Start;
        Point from = At(gantt, bar.X + (bar.Width / 2), bar.Y + 10);
        watch.Restart();
        window.Drag(from.X, from.Y, from.X + 84, from.Y, 6);
        DoEvents();
        long drag = watch.ElapsedMilliseconds;
        True(task.Start > start, $"the deep task moved: {task.Id} {start:MM-dd} -> {task.Start:MM-dd}, bar {bar}, active {gantt.IsMouseCaptured}");
        SchedulerViewTests.SnapshotFresh(window, gantt, "GanttView.many");
        True(add < 3000, $"adding 3000 tasks took {add}ms");
        True(first < Budget(5000), $"first render took {first}ms");
        True(scroll < Budget(5000), $"20 scrolls took {scroll}ms");
        True(drag < Budget(3000), $"drag took {drag}ms");
    }

    [Test]
    public void CriticalPath_FindsZeroSlackTasks()
    {
        GanttView gantt = CreateGantt();
        string[] critical = gantt.GetCriticalTaskIds();
        Equal("project", string.Join(",", critical));

        // Without the long summary task, the dependency chain is the critical path.
        gantt.Tasks.RemoveAt(0);
        Equal("design,build,review,launch", string.Join(",", gantt.GetCriticalTaskIds()));
    }

    [Test]
    public void Snapshots()
    {
        SnapshotThemes("Planning", "GanttView", 1280, 440, CreateGalleryGantt, interact: SchedulerViewTests.Settle);
        SnapshotThemes("Planning", "GanttView.days", 1000, 340, () =>
        {
            GanttView gantt = CreateGantt();
            gantt.CriticalPath = true;
            return gantt;
        }, interact: SchedulerViewTests.Settle);
    }
}
