// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a Gantt chart and do with it (docs/MCP.md, "Actions", "Reading data"):
// explicit implementations, no new public members. The rows are the tasks in the order of the task list (the children
// of collapsed tasks last, not shown). click_task is a real click on the task's bar (scrolled into view; its row in the
// task list when the bar cannot be shown), so TaskClick and TaskDoubleClick run as for the user; move_task,
// resize_task, set_progress and link_tasks propose the change as a drag does (TaskMoving, then TaskMoved, TaskResized,
// ProgressChanged or DependencyCreated), within AllowDrag, AllowResize and AllowLink.
public partial class GanttView : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_ganttTask = PlatformAutomation.Parameter("task", typeof(object), "The task: its id, its text, or its index in Tasks.");

    private static readonly AutomationActionTable s_ganttActions = new(
        AutomationActionTable.Action<GanttView>("click_task", "A real click on a task's bar (scrolled into view): raises TaskClick (TaskDoubleClick with double).",
            [s_ganttTask, PlatformAutomation.Parameter("double", typeof(bool), "A double click.", required: false)],
            (g, a) => g.AutomationClickTask(g.AutomationTask(PlatformAutomation.Required(a, "task")), PlatformAutomation.Bool(a, "double", false))),
        AutomationActionTable.Action<GanttView>("select", "Makes a task the active one (scrolled into view), as the arrow keys do.", [s_ganttTask], (g, a) =>
        {
            GanttTask task = g.AutomationTask(PlatformAutomation.Required(a, "task"));
            g.AutomationRow(task);
            g.Activate(g._rowById[task.Id].Index);
            return DrawnControlAutomation.Result(("active", task.Id));
        }),
        AutomationActionTable.Action<GanttView>("move_task", "Moves a task to start on a date, keeping its working-day duration, as a drag of the bar does (AllowDrag).",
            [s_ganttTask, PlatformAutomation.Parameter("start", typeof(DateTime), "The new start date (yyyy-MM-dd).")], (g, a) =>
            {
                GanttTask task = g.AutomationTask(PlatformAutomation.Required(a, "task"));
                if (!g.AllowDrag || !g.IsEnabled)
                {
                    throw new AutomationException("the chart does not let tasks be dragged (AllowDrag is false, or it is disabled)");
                }

                return g.AutomationCommit(task, g.RescheduleTask(task, DrawnControlAutomation.Date(a, "start"), task.End, resize: false), "move");
            }),
        AutomationActionTable.Action<GanttView>("resize_task", "Changes a task's end (and start), as a drag of the bar's edges does (AllowResize).",
            [s_ganttTask, PlatformAutomation.Parameter("end", typeof(DateTime), "The new end date (exclusive, yyyy-MM-dd).", required: false),
             PlatformAutomation.Parameter("start", typeof(DateTime), "The new start date.", required: false)], (g, a) =>
            {
                GanttTask task = g.AutomationTask(PlatformAutomation.Required(a, "task"));
                if (!g.AllowResize || !g.IsEnabled || task.Milestone)
                {
                    throw new AutomationException(task.Milestone ? "a milestone has no duration to resize" : "the chart does not let tasks be resized (AllowResize is false, or it is disabled)");
                }

                DateTime start = DrawnControlAutomation.OptionalDate(a, "start") ?? task.Start;
                DateTime end = DrawnControlAutomation.OptionalDate(a, "end") ?? task.End;
                if (end <= start)
                {
                    throw new AutomationException("the end must follow the start");
                }

                return g.AutomationCommit(task, g.RescheduleTask(task, start, end, resize: true), "resize");
            }),
        AutomationActionTable.Action<GanttView>("set_progress", "Sets a task's completion (0 to 100), as a drag of its progress handle does (AllowResize, ShowProgress).",
            [s_ganttTask, PlatformAutomation.Parameter("progress", typeof(double), "The completion, 0 to 100.")], (g, a) =>
            {
                GanttTask task = g.AutomationTask(PlatformAutomation.Required(a, "task"));
                if (!g.AllowResize || !g.ShowProgress || !g.IsEnabled || task.Milestone)
                {
                    throw new AutomationException("the chart does not let the progress be dragged (AllowResize or ShowProgress is false, a milestone, or it is disabled)");
                }

                return g.AutomationCommit(task, g.SetTaskProgress(task, Math.Clamp(DrawnControlAutomation.Number(a, "progress"), 0, 100)), "progress change");
            }),
        AutomationActionTable.Action<GanttView>("link_tasks", "Adds a finish-to-start dependency, as a drag from a bar's link handle does (AllowLink): raises DependencyCreated.",
            [PlatformAutomation.Parameter("predecessor", typeof(object), "The task that must finish first."), PlatformAutomation.Parameter("successor", typeof(object), "The dependent task.")], (g, a) =>
            {
                GanttTask predecessor = g.AutomationTask(PlatformAutomation.Required(a, "predecessor"));
                GanttTask successor = g.AutomationTask(PlatformAutomation.Required(a, "successor"));
                if (!g.AllowLink || !g.IsEnabled)
                {
                    throw new AutomationException("the chart does not let tasks be linked (AllowLink is false, or it is disabled)");
                }

                bool added;
                try
                {
                    added = g.AddDependency(predecessor, successor);
                }
                catch (ArgumentException ex)
                {
                    throw new AutomationException("the link is refused: " + ex.Message);
                }

                g.InvalidateData();
                return added
                    ? DrawnControlAutomation.Result(("linked", true), ("depends_on", successor.DependsOn))
                    : throw new AutomationException("the link was not added (already there, the successor starts before the predecessor ends, or a handler cancelled it)");
            }),
        AutomationActionTable.Action<GanttView>("expand", "Shows the children of a summary task.", [s_ganttTask], (g, a) => g.AutomationExpand(g.AutomationTask(PlatformAutomation.Required(a, "task")), true)),
        AutomationActionTable.Action<GanttView>("collapse", "Hides the children of a summary task.", [s_ganttTask], (g, a) => g.AutomationExpand(g.AutomationTask(PlatformAutomation.Required(a, "task")), false)),
        AutomationActionTable.Action<GanttView>("scroll_to", "Scrolls the timeline to a date (at its left edge), or a task's bar into view.",
            [PlatformAutomation.Parameter("date", typeof(DateTime), "The date.", required: false), PlatformAutomation.Parameter("task", typeof(object), "Or the task.", required: false)], (g, a) =>
            {
                if (PlatformAutomation.TextArgument(a, "task") is not null)
                {
                    GanttTask task = g.AutomationTask(a["task"]);
                    g.AutomationReveal(g.AutomationRow(task));
                    return DrawnControlAutomation.Result(("task", task.Id));
                }

                DateTime date = DrawnControlAutomation.Date(a, "date");
                g.ScrollTo(date);
                g.InvalidateVisual();
                return DrawnControlAutomation.Result(("date", DrawnControlAutomation.DateText(date)));
            }),
        AutomationActionTable.Action<GanttView>("set_scale", "Changes the time scale (Days, Weeks or Months), as the zoom gesture does.",
            [PlatformAutomation.Parameter("scale", typeof(GanttTimeScale), "Days, Weeks or Months.")], (g, a) =>
            {
                string text = PlatformAutomation.RequiredText(a, "scale");
                if (!Enum.TryParse(text, ignoreCase: true, out GanttTimeScale scale) || !Enum.IsDefined(scale))
                {
                    throw new AutomationException($"no time scale '{text}' ({string.Join(", ", Enum.GetNames<GanttTimeScale>())})");
                }

                g.TimeScale = scale;
                return DrawnControlAutomation.Result(("scale", g.TimeScale.ToString()));
            }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_ganttActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_ganttActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        EnsureRows();
        HashSet<string> critical = new(GetCriticalTaskIds(), StringComparer.Ordinal);
        var tasks = new List<(GanttTask Task, int Level, bool Shown)>();
        foreach (Row row in _rows)
        {
            tasks.Add((row.Task, row.Depth, true));
        }

        foreach (GanttTask task in Tasks)
        {
            if (!_rowById.ContainsKey(task.Id))
            {
                tasks.Add((task, -1, false));
            }
        }

        object[] Cells((GanttTask Task, int Level, bool Shown) t, bool raw)
        {
            GanttTask task = t.Task;
            string[] links = task.DependsOn ?? [];
            return
            [
                task.Id, task.Text,
                raw ? task.Start : DrawnControlAutomation.DateText(task.Start),
                raw ? task.End : DrawnControlAutomation.DateText(task.End),
                task.Progress, task.Milestone, string.IsNullOrEmpty(task.ParentId) ? null : task.ParentId,
                raw ? links : string.Join(", ", links), critical.Contains(task.Id), t.Shown, t.Level, task.Tone.ToString(),
            ];
        }

        Rect viewport = ChartViewport;
        var details = new Dictionary<string, object>
        {
            ["kind"] = "gantt",
            ["time_scale"] = TimeScale.ToString(),
            ["visible_from"] = _rows.Count > 0 || _days > 0 ? DrawnControlAutomation.DateText(AutomationDateAt(viewport.Left)) : null,
            ["visible_to"] = _rows.Count > 0 || _days > 0 ? DrawnControlAutomation.DateText(AutomationDateAt(Math.Max(viewport.Left, viewport.Right - 1))) : null,
            ["timeline_start"] = DrawnControlAutomation.DateText(_first),
            ["active"] = _activeId,
            ["critical_path"] = CriticalPath ? critical.ToArray() : null,
            ["allow_drag"] = AllowDrag,
            ["allow_resize"] = AllowResize,
            ["allow_link"] = AllowLink,
            ["collapsed"] = collapsed.ToArray(),
            ["columns"] = new object[]
            {
                Column("Id"), Column("Text"), Column("Start", "the first day (yyyy-MM-dd)"), Column("End", "the day after the last (exclusive), as the task list shows it"),
                Column("Progress", "percent complete"), Column("Milestone"), Column("Parent", "the summary task's id"), Column("Dependencies", "the ids of the predecessors"),
                Column("Critical", "zero slack (on the critical path)"), Column("Shown", "false for the children of a collapsed task"), Column("Level", "the depth in the task list"), Column("Tone"),
            },
        };

        return DrawnControlAutomation.Page(tasks, offset, limit, options,
            ["Id", "Text", "Start", "End", "Progress", "Milestone", "Parent", "Dependencies", "Critical", "Shown", "Level", "Tone"],
            t => Cells(t, raw: false), t => Cells(t, raw: true), details);

        static object Column(string name, string description = null) => new Dictionary<string, object> { ["name"] = name, ["description"] = description };
    }

    private DateTime AutomationDateAt(double x) => _first.AddDays(Math.Floor((x - ListWidth + _hScroll.Value) / DayWidth));

    private GanttTask AutomationTask(object what)
    {
        GanttTask[] tasks = [.. Tasks];
        return tasks[DrawnControlAutomation.Find(tasks, what, t => t.Text, "task", t => t.Id)];
    }

    /// <summary>The row of a task, shown (its summary tasks expanded) and laid out.</summary>
    private Row AutomationRow(GanttTask task)
    {
        EnsureRows();
        if (!_rowById.ContainsKey(task.Id))
        {
            // A child of a collapsed task: its summary tasks expanded, as the user would.
            collapsed.RemoveWhere(id => IsAncestor(id, task));
            InvalidateData();
            UpdateLayout();
            EnsureRows();
        }

        return _rowById.TryGetValue(task.Id, out Row row) ? row : throw new AutomationException($"the task '{task.Id}' is not shown");

        bool IsAncestor(string id, GanttTask t)
        {
            for (GanttTask parent = Tasks.Find(t.ParentId); parent is not null; parent = Tasks.Find(parent.ParentId))
            {
                if (parent.Id == id)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Scrolls a row and its bar into view; the local area to click (the bar, else the row in the task list).</summary>
    private Rect AutomationReveal(Row row)
    {
        UpdateLayout();
        Activate(row.Index);
        Rect viewport = ChartViewport;
        Rect bar = BarBounds(row);
        double centre = bar.X + (bar.Width / 2);
        if (centre < viewport.Left + 4 || centre > viewport.Right - 4)
        {
            _hScroll.Value = Math.Max(0, (DayIndex(row.Task.Start) * DayWidth) - Math.Max(0, (viewport.Width - Math.Max(bar.Width, 24)) / 2));
            InvalidateVisual();
        }

        UpdateLayout();
        bar = BarBounds(row);
        if (row.Task.Milestone)
        {
            bar = new Rect(bar.X - 6, bar.Y, 12, bar.Height);
        }

        Rect shown = Rect.Intersect(bar, ChartViewport);
        if (!shown.IsEmpty && shown.Width >= 4 && shown.Height >= 4)
        {
            return shown;
        }

        // The bar cannot be shown (the chart is too narrow): the task's row in the task list.
        double textX = 15 + (row.Depth * 16) + 17;
        return Rect.Intersect(new Rect(textX, RowTop(row.Index), Math.Max(1, ListWidth - textX - 4), RowHeight - 2), new Rect(RenderSize));
    }

    private object AutomationClickTask(GanttTask task, bool twice)
    {
        Rect area = AutomationReveal(AutomationRow(task));
        return DrawnControlAutomation.With(PlatformAutomation.ClickAt(this, area, twice, what: task.Text), ("task", task.Id));
    }

    private object AutomationCommit(GanttTask task, bool committed, string what)
    {
        InvalidateData();
        return committed
            ? DrawnControlAutomation.Result(("task", task.Id), ("start", DrawnControlAutomation.DateText(task.Start)), ("end", DrawnControlAutomation.DateText(task.End)), ("progress", task.Progress))
            : throw new AutomationException($"the {what} of '{task.Id}' was not committed (a TaskMoving handler cancelled it, or the dates are invalid)");
    }

    private object AutomationExpand(GanttTask task, bool expanded)
    {
        SetExpanded(task, expanded);
        return DrawnControlAutomation.Result(("task", task.Id), ("expanded", expanded));
    }
}
