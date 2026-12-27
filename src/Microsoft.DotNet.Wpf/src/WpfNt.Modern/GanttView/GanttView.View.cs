// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

// Rendering and interaction of GanttView (the wisej.web.GanttView.js widget and its mixin): a fixed task list and
// timeline header, a scrolling chart drawn in OnRender (only the visible rows and days, so thousands of tasks stay
// fast), dependency arrows, mouse drags with capture to move, resize, change progress and link tasks, keyboard
// navigation and Ctrl+wheel time scale zoom (Days, Weeks, Months).
public partial class GanttView : WpfNt.Windows.Controls.IScrollAreaElement
{
    private const double HeaderHeight = 37;
    private const double RowHeight = 52;
    private const double BarOffset = 11;
    private const double BarHeight = 28;
    private const double SmallSize = 10.5;

    private sealed class Row
    {
        public GanttTask Task;
        public int Index;
        public int Depth;
        public bool HasChildren;
        public bool Expanded;
        public bool Critical;
    }

    private enum DragMode
    {
        Move,
        ResizeStart,
        ResizeEnd,
        Progress,
        Link,
    }

    private sealed class DragState
    {
        public Row Row;
        public DragMode Mode;
        public Point Origin;
        public Point Point;
        public bool Moved;
        public DateTime? Start;
        public DateTime? End;
        public double? Progress;
    }

    private readonly List<Row> _rows = new();
    private readonly Dictionary<string, Row> _rowById = new(StringComparer.Ordinal);
    private int _builtRevision = -1;
    private PlanningScrollBar _hScroll;
    private PlanningScrollBar _vScroll;
    private PlanningScrollBar _scrollTracking;
    private string _activeId;
    private DragState _drag;
    private DateTime _first;
    private int _days;

    private void InitializeView()
    {
        _hScroll = new PlanningScrollBar(this, vertical: false) { SmallChange = 40 };
        _vScroll = new PlanningScrollBar(this, vertical: true) { SmallChange = RowHeight };
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                ReleaseMouseCapture();
                CompleteEdit();
            }

            InvalidateVisual();
        };
    }

    /// <summary>The Wisej client refresh: re-arranges and redraws with the current data.</summary>
    private void InvalidateView()
    {
        ArrangeScrollBars();
        InvalidateVisual();
    }

    #region Colors

    private Color BackgroundColor => ThemeColor("GanttView.Background", "#FFFFFF", "#1E2433");
    private Color TextColor => ThemeColor("GanttView.Text", "#14213A", "#E6E9F2");
    private Color BorderColor => ThemeColor("GanttView.Border", "#DFE4EF", "#363D50");
    private Color GridColor => ThemeColor("GanttView.Grid", "#EDF0F7", "#2C3345");
    private Color MutedColor => ThemeColor("GanttView.Muted", "#8491A8", "#8B95AB");
    private Color WeekendColor => ThemeColor("GanttView.Weekend", "#F8F9FD", "#232A3A");
    private Color MarkerColor => ThemeColor("GanttView.Marker", "#F32D43", "#F2606B");

    private Color BarColor(MeterTone tone) => tone switch
    {
        MeterTone.Primary => ThemeColor("GanttView.Bar.Primary", "#4F46E5", "#8B85FF"),
        MeterTone.Success => ThemeColor("GanttView.Bar.Success", "#00AE60", "#2BC47E"),
        MeterTone.Warning => ThemeColor("GanttView.Bar.Warning", "#F78D22", "#F7A04B"),
        MeterTone.Danger => ThemeColor("GanttView.Bar.Danger", "#ED2635", "#F2606B"),
        _ => ThemeColor("GanttView.Bar.Neutral", "#8B95A8", "#8B95AB"),
    };

    #endregion

    #region Layout

    private double DayWidth => TimeScale switch { GanttTimeScale.Days => 42, GanttTimeScale.Weeks => 20, _ => 7 };

    private double ListWidth => TaskListWidth;

    private Typeface SmallTypeface => ModernDraw.Typeface(this);

    /// <summary>The scrolling chart viewport (below the header, right of the task list).</summary>
    private Rect ChartViewport
    {
        get
        {
            Size size = RenderSize;
            double right = size.Width - (_vScroll.IsNeeded ? PlanningScrollBar.Thickness : 0);
            double bottom = size.Height - (_hScroll.IsNeeded ? PlanningScrollBar.Thickness : 0);
            return PlanningGraphics.LTRB(ListWidth, HeaderHeight + 1, Math.Max(ListWidth, right), Math.Max(HeaderHeight + 1, bottom));
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double w = double.IsInfinity(constraint.Width) ? 900 : Math.Min(constraint.Width, 900);
        double h = double.IsInfinity(constraint.Height) ? 320 : Math.Min(constraint.Height, 320);
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        Size result = base.ArrangeOverride(arrangeBounds);
        EnsureRows();
        ArrangeScrollBars(arrangeBounds);
        return result;
    }

    /// <summary>The visible rows in tree order (the BuildData snapshot of the web control).</summary>
    private void BuildRows()
    {
        _builtRevision = revision;
        _rows.Clear();
        _rowById.Clear();
        HashSet<string> critical = CriticalPath ? new HashSet<string>(GetCriticalTaskIds(), StringComparer.Ordinal) : new HashSet<string>();
        Dictionary<string, List<GanttTask>> children = new(StringComparer.Ordinal);
        foreach (GanttTask task in Tasks)
        {
            if (!string.IsNullOrEmpty(task.ParentId) && Tasks.Find(task.ParentId) is not null)
            {
                if (!children.TryGetValue(task.ParentId, out List<GanttTask> list))
                {
                    children[task.ParentId] = list = new List<GanttTask>();
                }

                list.Add(task);
            }
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        DateTime min = DateTime.MaxValue, max = DateTime.MinValue;
        void Add(GanttTask task, int depth)
        {
            if (!seen.Add(task.Id))
            {
                return;
            }

            bool hasChildren = children.TryGetValue(task.Id, out List<GanttTask> list);
            Row row = new() { Task = task, Index = _rows.Count, Depth = depth, HasChildren = hasChildren, Expanded = !collapsed.Contains(task.Id), Critical = critical.Contains(task.Id) };
            _rows.Add(row);
            _rowById[task.Id] = row;
            if (task.Start < min)
            {
                min = task.Start;
            }

            DateTime end = task.Milestone ? task.Start : task.End;
            if (end > max)
            {
                max = end;
            }

            if (hasChildren && row.Expanded)
            {
                foreach (GanttTask child in list)
                {
                    Add(child, depth + 1);
                }
            }
        }

        foreach (GanttTask task in Tasks)
        {
            if (string.IsNullOrEmpty(task.ParentId) || Tasks.Find(task.ParentId) is null)
            {
                Add(task, 0);
            }
        }

        // The date range: two days before the first start (back to Monday) to five days after the last end.
        DateTime today = DateTime.Today;
        DateTime first = _rows.Count > 0 ? min.Date.AddDays(-2) : today.AddDays(-2);
        first = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        DateTime last = _rows.Count > 0 ? max.Date.AddDays(5) : today.AddDays(28);
        _first = first;
        _days = Math.Max(1, (last - first).Days);
        if (_activeId is null || !_rowById.ContainsKey(_activeId))
        {
            // The web control starts with its first row active.
            _activeId = _rows.FirstOrDefault()?.Task.Id;
        }
    }

    private void EnsureRows()
    {
        if (_builtRevision != revision)
        {
            BuildRows();
            ArrangeScrollBars();
        }
    }

    private void ArrangeScrollBars() => ArrangeScrollBars(RenderSize);

    private void ArrangeScrollBars(Size size)
    {
        if (_builtRevision != revision)
        {
            BuildRows();
        }

        double thickness = PlanningScrollBar.Thickness;
        double contentWidth = (_days * DayWidth) + 2;
        double contentHeight = _rows.Count * RowHeight;
        bool v = false, h = false;
        for (int pass = 0; pass < 2; pass++)
        {
            v = contentHeight > size.Height - HeaderHeight - 1 - (h ? thickness : 0);
            h = contentWidth > size.Width - ListWidth - (v ? thickness : 0);
        }

        double viewWidth = Math.Max(0, size.Width - ListWidth - (v ? thickness : 0));
        double viewHeight = Math.Max(0, size.Height - HeaderHeight - 1 - (h ? thickness : 0));
        _hScroll.SetRange(h ? contentWidth : 0, viewWidth);
        _vScroll.SetRange(v ? contentHeight : 0, viewHeight);
        _hScroll.Bounds = h ? new Rect(ListWidth, size.Height - thickness, viewWidth, thickness) : Rect.Empty;
        _vScroll.Bounds = v ? new Rect(size.Width - thickness, HeaderHeight + 1, thickness, viewHeight) : Rect.Empty;
    }

    private int DayIndex(DateTime date) => (date.Date - _first).Days;

    /// <summary>The x coordinate of the start of a date.</summary>
    private double DateX(DateTime date) => ListWidth + (DayIndex(date) * DayWidth) - _hScroll.Value;

    private double RowTop(int index) => HeaderHeight + 1 + (index * RowHeight) - _vScroll.Value;

    /// <summary>The task with the drag proposal applied (dates and progress shown while dragging).</summary>
    private (DateTime Start, DateTime End, double Progress) Display(Row row)
    {
        GanttTask task = row.Task;
        if (_drag is { Moved: true } drag && drag.Row.Task == task && drag.Mode != DragMode.Link)
        {
            return (drag.Start ?? task.Start, drag.End ?? task.End, drag.Progress ?? task.Progress);
        }

        return (task.Start, task.End, task.Progress);
    }

    /// <summary>The bar rectangle of a row; width 0 for milestones.</summary>
    private Rect BarBounds(Row row)
    {
        (DateTime start, DateTime end, _) = Display(row);
        double x = DateX(start);
        double width = row.Task.Milestone ? 0 : Math.Max(6, (end.Date - start.Date).Days * DayWidth);
        return new Rect(x, RowTop(row.Index) + BarOffset, width, BarHeight);
    }

    private int RowAt(double y)
    {
        if (y <= HeaderHeight)
        {
            return -1;
        }

        int index = (int)Math.Floor((y - HeaderHeight - 1 + _vScroll.Value) / RowHeight);
        return index >= 0 && index < _rows.Count ? index : -1;
    }

    private void ScrollToDate(DateTime date)
    {
        EnsureRows();
        _hScroll.Value = Math.Max(0, DayIndex(date) * DayWidth);
    }

    /// <summary>The bounds of a task bar in control coordinates (tests); empty when the row is hidden.</summary>
    internal Rect GetTaskBounds(GanttTask task)
    {
        EnsureRows();
        return _rowById.TryGetValue(task.Id, out Row row) ? BarBounds(row) : Rect.Empty;
    }

    /// <summary>The scroll offsets (tests).</summary>
    internal Point ScrollOffset => new(_hScroll.Value, _vScroll.Value);

    /// <summary>The number of rows drawn by the last render (tests: virtualization).</summary>
    internal int RenderedRows { get; private set; }

    #endregion

    #region Rendering

    protected override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        EnsureRows();
        Size size = RenderSize;
        Rect frame = new(size);
        Color back = BackgroundColor;
        PlanningGraphics.FillRound(dc, back, frame, 9);
        dc.PushClip(new RectangleGeometry(frame, 9, 9));

        Rect viewport = ChartViewport;
        double dayWidth = DayWidth;
        int firstDay = Math.Max(0, (int)Math.Floor(_hScroll.Value / dayWidth));
        int lastDay = Math.Min(_days + (int)(viewport.Width / dayWidth) + 1, (int)((_hScroll.Value + viewport.Width) / dayWidth) + 1);
        int firstRow = Math.Max(0, (int)Math.Floor(_vScroll.Value / RowHeight));
        int lastRow = Math.Min(_rows.Count - 1, (int)((_vScroll.Value + viewport.Height) / RowHeight));
        Color grid = GridColor;
        Color muted = MutedColor;
        Typeface small = SmallTypeface;

        // Timeline: weekends, major lines and labels (header), clipped to the chart columns.
        dc.PushClip(new RectangleGeometry(PlanningGraphics.LTRB(viewport.Left, 0, viewport.Right, viewport.Bottom)));
        Color weekend = WeekendColor;
        double chartRight = ListWidth + (_days * dayWidth) - _hScroll.Value;
        for (int d = firstDay; d <= lastDay; d++)
        {
            DateTime date = _first.AddDays(d);
            double x = ListWidth + (d * dayWidth) - _hScroll.Value;
            if (d < _days && !WorkCalendar.IsWorkingDay(date))
            {
                PlanningGraphics.Fill(dc, weekend, new Rect(x, HeaderHeight, dayWidth, Math.Max(0, Math.Min(viewport.Bottom, RowTop(_rows.Count)) - HeaderHeight)));
            }

            bool major = TimeScale == GanttTimeScale.Days || (TimeScale == GanttTimeScale.Weeks && date.DayOfWeek == DayOfWeek.Monday) || (TimeScale == GanttTimeScale.Months && date.Day == 1);
            if (major && d <= _days)
            {
                PlanningGraphics.VLine(dc, grid, x, 0, Math.Min(viewport.Bottom, Math.Max(HeaderHeight, RowTop(_rows.Count))));
                string label = date.ToString(CultureInfo.CurrentCulture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM").Replace("dd", "d"), CultureInfo.CurrentCulture);
                if (TimeScale == GanttTimeScale.Days)
                {
                    label = date.Day == 1 ? label : date.Day.ToString(CultureInfo.CurrentCulture);
                }
                else if (TimeScale == GanttTimeScale.Weeks)
                {
                    string week = string.Format(CultureInfo.CurrentCulture, ControlText.Get("GanttViewDefaultWeekNumberText", WeekNumberText), ISOWeek.GetWeekOfYear(date));
                    label = week.Length > 0 ? week + " " + label : label;
                }
                else
                {
                    label = date.ToString("MMM yyyy", CultureInfo.CurrentCulture);
                }

                double width = TimeScale == GanttTimeScale.Days ? dayWidth : TimeScale == GanttTimeScale.Weeks ? 7 * dayWidth : 30 * dayWidth;
                PlanningGraphics.Text(dc, this, label, small, SmallSize, muted, new Rect(x + 8, 12, Math.Max(0, width - 10), 16));
            }
        }

        if (chartRight > viewport.Left && chartRight < viewport.Right)
        {
            PlanningGraphics.VLine(dc, grid, chartRight, 0, Math.Min(viewport.Bottom, Math.Max(HeaderHeight, RowTop(_rows.Count))));
        }

        dc.Pop();

        // Header caption and separators.
        string header = ControlText.Get("GanttViewDefaultTaskHeaderText", TaskHeaderText);
        PlanningGraphics.Text(dc, this, header, small, SmallSize, muted, new Rect(14, 12, Math.Max(0, ListWidth - 20), 16));
        double rowsBottom = Math.Min(viewport.Bottom, RowTop(_rows.Count));
        PlanningGraphics.HLine(dc, grid, 0, _rows.Count == 0 ? size.Width : Math.Min(viewport.Right, Math.Max(ListWidth, chartRight)), HeaderHeight);

        // Rows: selection, separators, task list.
        dc.PushClip(new RectangleGeometry(PlanningGraphics.LTRB(0, HeaderHeight + 1, viewport.Right, viewport.Bottom)));
        string milestoneText = ControlText.Get("GanttViewDefaultMilestoneText", MilestoneText);
        Typeface title = ModernDraw.Typeface(this);
        Color text = TextColor;
        double rowRight = Math.Min(viewport.Right, Math.Max(ListWidth, chartRight));
        for (int i = firstRow; i <= lastRow; i++)
        {
            Row row = _rows[i];
            double top = RowTop(i);
            Color tone = BarColor(row.Task.Tone);
            if (row.Task.Id == _activeId)
            {
                PlanningGraphics.Fill(dc, PlanningGraphics.WithAlpha(tone, IsKeyboardFocused ? 0.08 : 0.05), new Rect(1, top, ListWidth - 2, RowHeight - 1));
                if (IsKeyboardFocused)
                {
                    PlanningGraphics.Fill(dc, tone, new Rect(1, top + 1, 2, RowHeight - 3));
                }
            }

            PlanningGraphics.HLine(dc, grid, 0, rowRight, top + RowHeight - 1);
            double labelX = 15 + (row.Depth * 16);
            if (row.HasChildren)
            {
                DrawExpander(dc, new Rect(labelX, top + 15, 9, 9), row.Expanded, muted);
            }

            (DateTime start, DateTime end, _) = Display(row);
            double textX = labelX + 17;
            double textWidth = Math.Max(10, ListWidth - textX - 8);
            PlanningGraphics.Text(dc, this, row.Task.Text, title, FontSize, text, new Rect(textX, top + 11, textWidth, 16));
            string dates = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + (row.Task.Milestone
                ? (milestoneText.Length > 0 ? " · " + milestoneText : "")
                : " → " + end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            PlanningGraphics.Text(dc, this, dates, small, SmallSize, muted, new Rect(textX, top + 31, textWidth, 13));
        }

        dc.Pop();
        PlanningGraphics.VLine(dc, grid, ListWidth - 1, 0, _rows.Count == 0 ? viewport.Bottom : Math.Max(HeaderHeight, rowsBottom));

        // Chart: dependencies, bars, today marker.
        dc.PushClip(new RectangleGeometry(viewport));
        DrawDependencies(dc, firstRow, lastRow);
        for (int i = firstRow; i <= lastRow; i++)
        {
            DrawBar(dc, _rows[i]);
        }

        RenderedRows = Math.Max(0, lastRow - firstRow + 1);
        DateTime today = DateTime.Today;
        if (ShowToday && today >= _first && DayIndex(today) <= _days)
        {
            double x = DateX(today);
            Color marker = MarkerColor;
            PlanningGraphics.VLine(dc, marker, x, HeaderHeight, viewport.Bottom);
            PlanningGraphics.Text(dc, this, ControlText.Get("GanttViewDefaultTodayText", TodayText), small, SmallSize, marker, new Rect(x + 5, HeaderHeight + 3, 80, 14));
        }

        if (_drag is { Mode: DragMode.Link, Moved: true } link)
        {
            Rect from = BarBounds(link.Row);
            PlanningGraphics.Line(dc, MarkerColor, 2, from.Right, from.Y + 14, link.Point.X, link.Point.Y, dash: 1);
        }

        dc.Pop();

        if (_rows.Count == 0)
        {
            PlanningGraphics.Text(dc, this, ControlText.Get("GanttViewDefaultNoTasksText", NoTasksText), title, FontSize, muted, new Rect(ListWidth + 30, 64, Math.Max(0, viewport.Width - 40), 20));
        }

        _hScroll.Paint(dc);
        _vScroll.Paint(dc);
        dc.Pop();
        PlanningGraphics.DrawRound(dc, BorderColor, 1, frame, 9);
        if (!IsEnabled)
        {
            PlanningGraphics.FillRound(dc, PlanningGraphics.WithAlpha(back, 0.45), frame, 9);
        }
    }

    private static void DrawExpander(DrawingContext dc, Rect r, bool expanded, Color color)
    {
        if (expanded)
        {
            PlanningGraphics.Polygon(dc, color, new Point(r.X, r.Y + 2), new Point(r.Right, r.Y + 2), new Point(r.X + (r.Width / 2), r.Bottom - 1));
        }
        else
        {
            PlanningGraphics.Polygon(dc, color, new Point(r.X + 2, r.Y), new Point(r.Right - 1, r.Y + (r.Height / 2)), new Point(r.X + 2, r.Bottom));
        }
    }

    private void DrawDependencies(DrawingContext dc, int firstRow, int lastRow)
    {
        Pen pen = PlanningGraphics.Pen(MutedColor, 1.4);
        foreach (Row row in _rows)
        {
            foreach (string id in row.Task.Links)
            {
                if (!_rowById.TryGetValue(id, out Row predecessor))
                {
                    continue;
                }

                // Skip arrows entirely above or below the visible rows.
                int lo = Math.Min(row.Index, predecessor.Index), hi = Math.Max(row.Index, predecessor.Index);
                if (hi < firstRow || lo > lastRow)
                {
                    continue;
                }

                Rect start = BarBounds(predecessor), end = BarBounds(row);
                double x1 = start.Right + 3, y1 = start.Y + 14, x2 = end.X - (row.Task.Milestone ? 14 : 5), y2 = end.Y + 14;
                double middle = Math.Max(x1 + 12, x2 - 16);
                PlanningGraphics.Polyline(dc, pen, new Point(x1, y1), new Point(middle, y1), new Point(middle, y2), new Point(x2, y2));
                PlanningGraphics.Polyline(dc, pen, new Point(x2 - 5, y2 - 4), new Point(x2, y2), new Point(x2 - 5, y2 + 4));
            }
        }
    }

    private void DrawBar(DrawingContext dc, Row row)
    {
        GanttTask task = row.Task;
        Rect r = BarBounds(row);
        (_, _, double progress) = Display(row);
        Color tone = BarColor(task.Tone);
        bool selected = task.Id == _activeId;
        bool dragging = _drag is { Moved: true } && _drag.Row == row && _drag.Mode != DragMode.Link;
        if (dragging)
        {
            PlanningGraphics.Shadow(dc, task.Milestone ? new Rect(r.X - 9, r.Y + 5, 18, 18) : r, 7, Colors.Black, 4, 0.04);
        }

        if (task.Milestone)
        {
            double cx = r.X, cy = r.Y + 14;
            PlanningGraphics.Polygon(dc, tone, new Point(cx, cy - 12), new Point(cx + 12, cy), new Point(cx, cy + 12), new Point(cx - 12, cy));
        }
        else
        {
            Color background = BackgroundColor;
            PlanningGraphics.FillRound(dc, PlanningGraphics.Blend(tone, background, 0.2), r, 7);
            double fill = ShowProgress ? progress / 100 : 1;
            Rect done = new(r.X, r.Y, r.Width * fill, r.Height);
            if (fill > 0)
            {
                dc.PushClip(new RectangleGeometry(done));
                PlanningGraphics.FillRound(dc, tone, r, 7);
                dc.Pop();
            }

            if (ShowProgress && r.Width > 42)
            {
                // The label is white over the completed part and in the tone color over the remaining part.
                string label = Math.Round(progress).ToString(CultureInfo.CurrentCulture) + "%";
                Rect bounds = new(r.X + 8, r.Y, Math.Max(0, r.Width - 10), r.Height);
                Typeface small = SmallTypeface;
                if (done.Width > 0)
                {
                    dc.PushClip(new RectangleGeometry(done));
                    PlanningGraphics.Text(dc, this, label, small, SmallSize, Colors.White, bounds);
                    dc.Pop();
                }

                Rect rest = PlanningGraphics.LTRB(done.Right, r.Y, r.Right, r.Bottom);
                if (rest.Width > 0)
                {
                    dc.PushClip(new RectangleGeometry(rest));
                    PlanningGraphics.Text(dc, this, label, small, SmallSize, tone, bounds);
                    dc.Pop();
                }
            }

            if (selected && AllowResize && IsEnabled)
            {
                if (IsKeyboardFocused)
                {
                    // Resize grips (the web widget shows them on the focused bar).
                    PlanningGraphics.Line(dc, PlanningGraphics.Blend(Colors.White, tone, 0.7), 2, r.X + 4, r.Y + 8, r.X + 4, r.Y + 20);
                    PlanningGraphics.Line(dc, PlanningGraphics.Blend(Colors.White, tone, 0.7), 2, r.Right - 4, r.Y + 8, r.Right - 4, r.Y + 20);
                }

                if (ShowProgress)
                {
                    Point handle = new(r.X + (r.Width * progress / 100), r.Bottom);
                    dc.DrawEllipse(PlanningGraphics.Brush(background), PlanningGraphics.Pen(tone, 1), handle, 4, 4);
                }
            }
        }

        if (row.Critical)
        {
            PlanningGraphics.Line(dc, MarkerColor, 2, r.X, r.Y + 33, r.X + Math.Max(8, r.Width), r.Y + 33);
        }

        if (selected && AllowLink && IsEnabled)
        {
            dc.DrawEllipse(PlanningGraphics.Brush(BackgroundColor), PlanningGraphics.Pen(tone, 1), new Point(r.Right + 9, r.Y + 14), 4, 4);
        }
    }

    #endregion

    #region Mouse

    private PlanningScrollBar ScrollBarAt(Point p) => _hScroll.Contains(p) ? _hScroll : _vScroll.Contains(p) ? _vScroll : null;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        EnsureRows();
        Point p = e.GetPosition(this);
        if (Focusable && !IsKeyboardFocusWithin)
        {
            Focus();
        }

        if (ScrollBarAt(p) is PlanningScrollBar bar)
        {
            _scrollTracking = bar;
            bar.OnMouseDown(p);
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || _drag is not null)
        {
            return;
        }

        int index = RowAt(p.Y);
        if (index < 0)
        {
            return;
        }

        e.Handled = true;
        Row row = _rows[index];
        _activeId = row.Task.Id;
        InvalidateVisual();
        if (e.ClickCount >= 2)
        {
            OnTaskDoubleClick(new GanttTaskEventArgs(row.Task));
            return;
        }

        if (p.X < ListWidth)
        {
            if (row.HasChildren && p.X < 36 + (row.Depth * 16))
            {
                SetExpanded(row.Task, !row.Expanded);
            }
            else
            {
                OnTaskClick(new GanttTaskEventArgs(row.Task));
            }

            return;
        }

        Rect r = BarBounds(row);
        GanttTask task = row.Task;
        DragMode? mode = null;
        if (AllowLink && Math.Abs(p.X - (r.Right + 9)) < 7 && Math.Abs(p.Y - (r.Y + 14)) < 9)
        {
            mode = DragMode.Link;
        }
        else if (AllowResize && !task.Milestone && ShowProgress && Math.Abs(p.X - (r.X + (r.Width * task.Progress / 100))) < 7 && Math.Abs(p.Y - r.Bottom) < 7)
        {
            mode = DragMode.Progress;
        }
        else if (p.Y >= r.Y && p.Y <= r.Bottom && p.X >= r.X - (task.Milestone ? 12 : 0) && p.X <= r.X + Math.Max(r.Width, 12))
        {
            if (!task.Milestone && AllowResize && Math.Abs(p.X - r.X) < 7)
            {
                mode = DragMode.ResizeStart;
            }
            else if (!task.Milestone && AllowResize && Math.Abs(p.X - r.Right) < 7)
            {
                mode = DragMode.ResizeEnd;
            }
            else if (AllowDrag)
            {
                mode = DragMode.Move;
            }
        }

        if (mode is DragMode m)
        {
            _drag = new DragState { Row = row, Mode = m, Origin = p, Point = p };
            CaptureMouse();
        }
        else
        {
            OnTaskClick(new GanttTaskEventArgs(task));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (_scrollTracking is not null)
        {
            _scrollTracking.OnMouseMove(p);
            return;
        }

        _hScroll.OnMouseMove(p);
        _vScroll.OnMouseMove(p);
        DragState drag = _drag;
        if (drag is null)
        {
            UpdateCursor(p);
            return;
        }

        drag.Point = p;
        if (Math.Abs(p.X - drag.Origin.X) + Math.Abs(p.Y - drag.Origin.Y) > 3)
        {
            drag.Moved = true;
        }

        GanttTask task = drag.Row.Task;
        int delta = (int)Math.Round((p.X - drag.Origin.X) / DayWidth);
        switch (drag.Mode)
        {
            case DragMode.Move:
                (drag.Start, drag.End) = MoveDates(task, delta);
                break;
            case DragMode.ResizeStart:
                drag.Start = Min(task.End.AddDays(-1), task.Start.AddDays(delta));
                break;
            case DragMode.ResizeEnd:
                drag.End = Max(task.Start.AddDays(1), task.End.AddDays(delta));
                break;
            case DragMode.Progress:
                Rect r = BarBounds(drag.Row);
                drag.Progress = Math.Clamp(Math.Round((p.X - r.X) / r.Width * 100), 0, 100);
                break;
        }

        InvalidateVisual();

        static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    }

    private void UpdateCursor(Point p)
    {
        Cursor cursor = null;
        int index = IsEnabled ? RowAt(p.Y) : -1;
        if (index >= 0 && p.X >= ListWidth && _activeId == _rows[index].Task.Id)
        {
            Rect r = BarBounds(_rows[index]);
            if (!_rows[index].Task.Milestone && AllowResize && p.Y >= r.Y && p.Y <= r.Bottom && (Math.Abs(p.X - r.X) < 7 || Math.Abs(p.X - r.Right) < 7))
            {
                cursor = Cursors.SizeWE;
            }
            else if (AllowDrag && r.Contains(p))
            {
                cursor = Cursors.SizeAll;
            }
        }

        if (Cursor != cursor)
        {
            Cursor = cursor;
        }
    }

    /// <summary>Moves a task by whole days keeping its working-day duration (the _moveDates proposal).</summary>
    private (DateTime Start, DateTime End) MoveDates(GanttTask task, int delta)
    {
        DateTime start = WorkCalendar.NextWorkingDay(task.Start.AddDays(delta));
        if (task.Milestone)
        {
            return (start, start);
        }

        return (start, WorkCalendar.AddWorkingDays(start, Math.Max(1, WorkCalendar.WorkingDays(task.Start, task.End))));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        Point p = e.GetPosition(this);
        if (_scrollTracking is not null)
        {
            _scrollTracking.OnMouseUp();
            _scrollTracking = null;
            ReleaseMouseCapture();
            return;
        }

        DragState drag = _drag;
        if (drag is null || e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        _drag = null;
        ReleaseMouseCapture();
        GanttTask task = drag.Row.Task;
        InvalidateVisual();
        if (!drag.Moved)
        {
            OnTaskClick(new GanttTaskEventArgs(task));
            return;
        }

        if (!IsEnabled || task.Owner != Tasks)
        {
            return;
        }

        if (drag.Mode == DragMode.Link)
        {
            int index = RowAt(p.Y);
            if (AllowLink && index >= 0 && _rows[index].Task != task)
            {
                try
                {
                    AddDependency(task, _rows[index].Task);
                }
                catch (ArgumentException)
                {
                    // A cycle: the link is not added.
                }
            }
        }
        else if (drag.Mode == DragMode.Progress)
        {
            if (AllowResize && ShowProgress && drag.Progress is double progress)
            {
                SetTaskProgress(task, progress);
            }
        }
        else
        {
            bool resize = drag.Mode != DragMode.Move;
            if (resize ? AllowResize : AllowDrag)
            {
                RescheduleTask(task, drag.Start ?? task.Start, drag.End ?? task.End, resize);
            }
        }

        InvalidateData();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _scrollTracking?.Cancel();
        _scrollTracking = null;
        CompleteEdit();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hScroll.OnMouseLeave();
        _vScroll.OnMouseLeave();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        EnsureRows();
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            Zoom(e.Delta > 0 ? 1 : -1, e.GetPosition(this).X);
        }
        else
        {
            // A notch the view cannot use goes to the scrollable element around it (scroll chaining).
            PlanningScrollBar bar = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? _hScroll : _vScroll;
            if (WpfNt.Windows.Controls.ScrollChaining.ShouldPassWheel(this, e, bar.CanScroll(-e.Delta)))
            {
                return;
            }

            bar.OnWheel(e.Delta);
            WpfNt.Windows.Controls.ScrollChaining.OnWheelScrolled(this, e);
        }

        e.Handled = true;
    }

    /// <summary>What the page of the remote backend moves before the server answers.</summary>
    void WpfNt.Windows.Controls.IScrollAreaElement.GetScrollAreas(IList<WpfNt.Windows.Controls.ScrollArea> areas)
    {
        EnsureRows();
        if (!_hScroll.IsNeeded && !_vScroll.IsNeeded)
        {
            return;
        }

        // The time scale above the bars moves sideways, the task list beside them up and down.
        Rect chart = ChartViewport;
        areas.Add(new WpfNt.Windows.Controls.ScrollArea
        {
            Key = this,
            Bounds = PlanningGraphics.LTRB(1, 1, chart.Right, chart.Bottom),
            Position = new Point(_hScroll.Value, _vScroll.Value),
            Maximum = new Point(_hScroll.IsNeeded ? _hScroll.MaxValue : 0, _vScroll.IsNeeded ? _vScroll.MaxValue : 0),
            Wheel = _vScroll.IsNeeded ? _vScroll.SmallChange : 0,
            Bars = [_hScroll.DragParts, _vScroll.DragParts],
            Parts =
            [
                (chart, true, true),
                (PlanningGraphics.LTRB(1, chart.Top, chart.Left, chart.Bottom), false, true),
                (PlanningGraphics.LTRB(chart.Left, 1, chart.Right, chart.Top - 1), true, false),
            ],
        });
    }

    // Scroll chaining (WpfNt.Windows.Controls.ScrollChaining): a finger pans the view through its bars, and a pan or a
    // wheel notch it cannot use goes on to the scrollable element around it.
    bool WpfNt.Windows.Controls.IScrollChainElement.CanScroll(Orientation axis, double delta, Point position)
    {
        EnsureRows();
        return (axis == Orientation.Vertical ? _vScroll : _hScroll).CanScroll(delta);
    }

    double WpfNt.Windows.Controls.IScrollChainElement.ScrollBy(Orientation axis, double delta, Point position)
    {
        EnsureRows();
        return (axis == Orientation.Vertical ? _vScroll : _hScroll).ScrollBy(delta);
    }

    /// <summary>Zooms the time scale in (Months → Weeks → Days) or out, keeping the date under <paramref name="x"/>.</summary>
    private void Zoom(int direction, double x)
    {
        GanttTimeScale scale = (GanttTimeScale)Math.Clamp((int)TimeScale - direction, (int)GanttTimeScale.Days, (int)GanttTimeScale.Months);
        if (scale == TimeScale)
        {
            return;
        }

        double day = (x - ListWidth + _hScroll.Value) / DayWidth;
        TimeScale = scale;
        ArrangeScrollBars();
        _hScroll.Value = (day * DayWidth) - (x - ListWidth);
    }

    private void CompleteEdit()
    {
        if (_drag is not null)
        {
            _drag = null;
            InvalidateVisual();
        }
    }

    #endregion

    #region Keyboard

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        EnsureRows();
        _activeId ??= _rows.FirstOrDefault()?.Task.Id;
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        EnsureRows();
        int active = _activeId is not null && _rowById.TryGetValue(_activeId, out Row current) ? current.Index : -1;
        Row row = active >= 0 ? _rows[active] : null;
        int page = Math.Max(1, (int)(ChartViewport.Height / RowHeight) - 1);
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                if (_drag is null)
                {
                    return;
                }

                ReleaseMouseCapture();
                CompleteEdit();
                break;
            case Key.Up:
            case Key.Down:
            case Key.PageUp:
            case Key.PageDown:
            case Key.Home:
            case Key.End:
                if (_rows.Count == 0)
                {
                    break;
                }

                int next = e.Key switch
                {
                    Key.Up => active - 1,
                    Key.Down => active + 1,
                    Key.PageUp => active - page,
                    Key.PageDown => active + page,
                    Key.Home => 0,
                    _ => _rows.Count - 1,
                };
                Activate(Math.Clamp(next, 0, _rows.Count - 1));
                break;
            case Key.Enter:
            case Key.Space:
                if (row is null)
                {
                    return;
                }

                OnTaskClick(new GanttTaskEventArgs(row.Task));
                break;
            case Key.Left:
            case Key.Right:
                if (row is null || !row.HasChildren)
                {
                    return;
                }

                SetExpanded(row.Task, e.Key == Key.Right);
                break;
            case Key.Add:
            case Key.OemPlus:
                if (!ctrl)
                {
                    return;
                }

                Zoom(1, ChartViewport.X + (ChartViewport.Width / 2));
                break;
            case Key.Subtract:
            case Key.OemMinus:
                if (!ctrl)
                {
                    return;
                }

                Zoom(-1, ChartViewport.X + (ChartViewport.Width / 2));
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Activate(int index)
    {
        Row row = _rows[index];
        _activeId = row.Task.Id;
        double top = index * RowHeight;
        Rect viewport = ChartViewport;
        if (top < _vScroll.Value)
        {
            _vScroll.Value = top;
        }
        else if (top + RowHeight > _vScroll.Value + viewport.Height)
        {
            _vScroll.Value = top + RowHeight - viewport.Height;
        }

        InvalidateVisual();
    }

    #endregion
}
