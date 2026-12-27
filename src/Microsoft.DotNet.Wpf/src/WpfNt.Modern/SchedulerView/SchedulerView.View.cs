// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

// Rendering and interaction of SchedulerView (the wisej.web.SchedulerView.js widget and its mixin): a toolbar
// (previous/today/next, the date, the view buttons), the day/week/work week time grid with an all-day row, the month
// grid, the agenda and the resource timeline, all drawn in OnRender. Appointments are dragged (mouse capture) to move
// them, dragged by their trailing edge to resize them, and empty slots are dragged to create appointments.
public partial class SchedulerView : WpfNt.Windows.Controls.IScrollAreaElement
{
    private const double ToolbarHeight = 50;
    private const double SlotHeight = 24;
    private const double GutterWidth = 54;
    private const double DayTitleHeight = 34;
    private const double ChipHeight = 22;
    private const double TimelineLabelWidth = 120;
    private const double TimelineLaneHeight = 46;
    private const double SmallSize = 10.5;

    private enum RegionKind
    {
        AllDay,
        Timed,
        MonthDay,
        AgendaDay,
        TimelineLane,
    }

    /// <summary>A day (or resource lane) area of the content that slots are located in.</summary>
    private sealed class DayRegion
    {
        public RegionKind Kind;
        public DateTime Day;
        public string Resource = "";
        public Rect Bounds;  // content coordinates
    }

    /// <summary>A drawn appointment occurrence.</summary>
    private sealed class Box
    {
        public SchedulerAppointmentEventArgs Occurrence;
        public Rect Bounds;       // content coordinates
        public bool Compact;      // single line (all-day row, month cells)
        public bool Horizontal;   // timeline: resized by the right edge
    }

    private sealed class ToolButton
    {
        public string Action;
        public string Text;
        public Rect Bounds;  // control coordinates
        public bool Pressed;
    }

    private struct Slot
    {
        public DateTime Start;
        public DateTime End;
        public string Resource;
        public bool AllDay;
    }

    private sealed class DragState
    {
        public Point Origin;
        public Slot Slot;
        public Slot Target;
        public SchedulerAppointmentEventArgs Item;
        public bool Resize;
        public bool Moved;
        public Point Location;
    }

    private readonly List<DayRegion> _regions = new();
    private readonly List<Box> _boxes = new();
    private readonly List<ToolButton> _buttons = new();
    private readonly List<(Rect Bounds, string Text, bool Today)> _labels = new();
    private readonly List<(double Y, string Text)> _hourLabels = new();
    private readonly List<(double Y, double X1, double X2)> _hLines = new();
    private readonly List<(double X, double Y1, double Y2)> _vLines = new();
    private readonly List<(Rect Bounds, bool Label)> _nowMarkers = new();
    private readonly List<(Rect Bounds, string Text)> _emptyTexts = new();
    private readonly List<Rect> _todayCells = new();
    private int _layoutRevision = -1;
    private Size _layoutSize;
    private double _contentWidth;
    private double _contentHeight;
    private PlanningScrollBar _vScroll;
    private PlanningScrollBar _hScroll;
    private PlanningScrollBar _scrollTracking;
    private DragState _drag;
    private bool _clickOnly;
    private ToolButton _pressedButton;
    private ToolButton _hoverButton;
    private Box _hoverBox;
    private (string Id, DateTime Start)? _focusAppointment;
    private Slot? _focusSlot;
    private DispatcherTimer _clock;

    private void InitializeView()
    {
        _vScroll = new PlanningScrollBar(this, vertical: true) { SmallChange = SlotHeight * 2 };
        _hScroll = new PlanningScrollBar(this, vertical: false) { SmallChange = 40 };
        _clock = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _clock.Tick += (_, _) =>
        {
            if (ShowCurrentTime && _drag is null)
            {
                InvalidateView();
            }
        };
        Loaded += (_, _) => _clock.Start();
        Unloaded += (_, _) => _clock.Stop();
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                ReleaseMouseCapture();
                CancelDrag();
            }

            InvalidateVisual();
        };
    }

    /// <summary>The Wisej client refresh: lays out and redraws.</summary>
    private void InvalidateView()
    {
        _layoutRevision = -1;
        InvalidateVisual();
    }

    #region Colors

    private Color BackgroundColor => ThemeColor("SchedulerView.Background", "#FFFFFF", "#1E2433");
    private Color BorderColor => ThemeColor("SchedulerView.Border", "#E8ECF5", "#363D50");
    private Color TextColor => ThemeColor("SchedulerView.Text", "#14213A", "#E6E9F2");
    private Color MutedColor => ThemeColor("SchedulerView.Muted", "#8491A8", "#8B95AB");
    private Color PrimaryColor => ThemeColor("SchedulerView.Primary", "#4F46E5", "#8B85FF");
    private Color SoftColor => ThemeColor("SchedulerView.Soft", "#F5F6FF", "#272E46");
    private Color DangerColor => ToneColor(MeterTone.Danger);

    private Color ToneColor(MeterTone tone) => tone switch
    {
        MeterTone.Primary => PrimaryColor,
        MeterTone.Success => ThemeColor("SchedulerView.Success", "#00AD62", "#2BC47E"),
        MeterTone.Warning => ThemeColor("SchedulerView.Warning", "#F68B22", "#F7A04B"),
        MeterTone.Danger => ThemeColor("SchedulerView.Danger", "#EF3340", "#F2606B"),
        _ => ThemeColor("SchedulerView.Neutral", "#8491A8", "#8B95AB"),
    };

    #endregion

    #region Layout

    private Typeface Regular => ModernDraw.Typeface(this);

    private Typeface Bold => ModernDraw.Typeface(this, FontWeights.SemiBold);

    /// <summary>The content viewport (below the toolbar, inside the frame and the scroll bars).</summary>
    private Rect Viewport
    {
        get
        {
            Size size = RenderSize;
            return PlanningGraphics.LTRB(1, ToolbarHeight + 1,
                Math.Max(1, size.Width - 1 - (_vScroll.IsNeeded ? PlanningScrollBar.Thickness : 0)),
                Math.Max(ToolbarHeight + 1, size.Height - 1 - (_hScroll.IsNeeded ? PlanningScrollBar.Thickness : 0)));
        }
    }

    private Point ToClient(Point content) => new(content.X - _hScroll.Value + 1, content.Y - _vScroll.Value + ToolbarHeight + 1);

    private Rect ToClient(Rect content) => new(ToClient(content.TopLeft), content.Size);

    private Point ToContent(Point client) => new(client.X - 1 + _hScroll.Value, client.Y - ToolbarHeight - 1 + _vScroll.Value);

    private int SlotMinutes => SlotDuration;

    protected override Size MeasureOverride(Size constraint)
    {
        double w = double.IsInfinity(constraint.Width) ? 900 : Math.Min(constraint.Width, 900);
        double h = double.IsInfinity(constraint.Height) ? 500 : Math.Min(constraint.Height, 500);
        return new Size(w, h);
    }

    private void EnsureLayout()
    {
        if (_layoutRevision != revision || _layoutSize != RenderSize)
        {
            ArrangeContent();
        }
    }

    private void ArrangeContent()
    {
        _layoutRevision = revision;
        _layoutSize = RenderSize;
        LayoutToolbar();

        IReadOnlyList<SchedulerAppointmentEventArgs> items;
        try
        {
            items = GetOccurrences();
        }
        catch (InvalidOperationException)
        {
            items = Array.Empty<SchedulerAppointmentEventArgs>();
        }

        // Two passes: the width depends on the vertical scroll bar, which depends on the height.
        for (int pass = 0; pass < 2; pass++)
        {
            _regions.Clear();
            _boxes.Clear();
            _labels.Clear();
            _hourLabels.Clear();
            _hLines.Clear();
            _vLines.Clear();
            _nowMarkers.Clear();
            _emptyTexts.Clear();
            _todayCells.Clear();
            Size size = RenderSize;
            double width = Math.Max(0, size.Width - 2 - (_vScroll.IsNeeded ? PlanningScrollBar.Thickness : 0));
            switch (View)
            {
                case SchedulerViewMode.Month:
                    LayoutDays(items, month: true, width);
                    break;
                case SchedulerViewMode.Agenda:
                    LayoutDays(items, month: false, width);
                    break;
                case SchedulerViewMode.Timeline:
                    LayoutTimeline(items, width);
                    break;
                default:
                    LayoutTimed(items, View == SchedulerViewMode.Day ? 1 : View == SchedulerViewMode.WorkWeek ? 5 : 7, width);
                    break;
            }

            double thickness = PlanningScrollBar.Thickness;
            double viewHeight = Math.Max(0, size.Height - ToolbarHeight - 2);
            double viewWidth = Math.Max(0, size.Width - 2);
            bool v = _contentHeight > viewHeight;
            bool h = _contentWidth > viewWidth - (v ? thickness : 0) + 0.5;
            v = _contentHeight > viewHeight - (h ? thickness : 0);
            _vScroll.SetRange(v ? _contentHeight : 0, viewHeight - (h ? thickness : 0));
            _hScroll.SetRange(h ? _contentWidth : 0, viewWidth - (v ? thickness : 0));
            _vScroll.Bounds = v ? new Rect(size.Width - 1 - thickness, ToolbarHeight + 1, thickness, Math.Max(0, viewHeight - (h ? thickness : 0))) : Rect.Empty;
            _hScroll.Bounds = h ? new Rect(1, size.Height - 1 - thickness, Math.Max(0, viewWidth - (v ? thickness : 0)), thickness) : Rect.Empty;
        }
    }

    private void LayoutToolbar()
    {
        _buttons.Clear();
        double x = 14;
        double y = (ToolbarHeight - 26) / 2;
        void Add(string action, string text)
        {
            double width = Math.Max(26, Math.Ceiling(PlanningGraphics.Measure(this, text, Regular, FontSize)) + 16);
            _buttons.Add(new ToolButton { Action = action, Text = text, Bounds = new Rect(x, y, width, 26), Pressed = action == View.ToString() });
            x += width + 6;
        }

        Add("previous", "‹");
        Add("today", ControlText.Get("SchedulerViewDefaultTodayText", TodayText));
        Add("next", "›");

        (string Action, string Text)[] views =
        {
            (nameof(SchedulerViewMode.Day), ControlText.Get("SchedulerViewDefaultDayText", DayText)),
            (nameof(SchedulerViewMode.Week), ControlText.Get("SchedulerViewDefaultWeekText", WeekText)),
            (nameof(SchedulerViewMode.WorkWeek), ControlText.Get("SchedulerViewDefaultWorkWeekText", WorkWeekText)),
            (nameof(SchedulerViewMode.Month), ControlText.Get("SchedulerViewDefaultMonthText", MonthText)),
            (nameof(SchedulerViewMode.Agenda), ControlText.Get("SchedulerViewDefaultAgendaText", AgendaText)),
            (nameof(SchedulerViewMode.Timeline), ControlText.Get("SchedulerViewDefaultTimelineText", TimelineText)),
        };
        double total = views.Sum(v => Math.Max(26, Math.Ceiling(PlanningGraphics.Measure(this, v.Text, Regular, FontSize)) + 16) + 6) - 6;
        double titleEnd = x + PlanningGraphics.Measure(this, TitleText, Bold, FontSize) + 16;
        x = Math.Max(titleEnd, RenderSize.Width - 14 - total);
        foreach ((string action, string text) in views)
        {
            Add(action, text);
        }
    }

    private string TitleText
    {
        get
        {
            string pattern = CultureInfo.CurrentCulture.DateTimeFormat.LongDatePattern.Replace("dddd,", "").Replace("dddd", "").Trim(' ', ',');
            return Date.ToString(pattern, CultureInfo.CurrentCulture);
        }
    }

    private static List<(SchedulerAppointmentEventArgs Item, int Lane, int Lanes)> Pack(IEnumerable<SchedulerAppointmentEventArgs> entries)
    {
        // The pack() of the web widget: overlapping clusters share the width in lanes.
        List<SchedulerAppointmentEventArgs> sorted = entries.OrderBy(e => e.Start).ThenByDescending(e => e.End).ToList();
        List<(SchedulerAppointmentEventArgs Item, int Lane, int Lanes)> result = new();
        List<int> cluster = new();
        List<DateTime> ends = new();
        DateTime edge = DateTime.MinValue;
        void Flush()
        {
            foreach (int i in cluster)
            {
                result[i] = (result[i].Item, result[i].Lane, ends.Count);
            }

            cluster.Clear();
            ends.Clear();
        }

        foreach (SchedulerAppointmentEventArgs entry in sorted)
        {
            if (entry.Start >= edge)
            {
                Flush();
            }

            int lane = ends.FindIndex(end => end <= entry.Start);
            if (lane < 0)
            {
                lane = ends.Count;
                ends.Add(entry.End);
            }
            else
            {
                ends[lane] = entry.End;
            }

            result.Add((entry, lane, 1));
            cluster.Add(result.Count - 1);
            if (entry.End > edge)
            {
                edge = entry.End;
            }
        }

        Flush();
        return result;
    }

    private static IEnumerable<SchedulerAppointmentEventArgs> DayItems(IEnumerable<SchedulerAppointmentEventArgs> items, DateTime day)
        => items.Where(x => x.Start < day.AddDays(1) && x.End > day);

    private void LayoutTimed(IReadOnlyList<SchedulerAppointmentEventArgs> items, int days, double width)
    {
        DateTime start = RangeStart;
        _contentWidth = Math.Max(width, Math.Max(520, GutterWidth + (days * 90)));
        double column = (_contentWidth - GutterWidth) / days;
        double Col(int d) => GutterWidth + Math.Round(d * column);
        DateTime now = DateTime.Now;

        // Day titles and all-day row.
        int allDayCount = 0;
        for (int d = 0; d < days; d++)
        {
            DateTime day = start.AddDays(d);
            _labels.Add((new Rect(Col(d), 0, Col(d + 1) - Col(d), DayTitleHeight), day.Day.ToString(CultureInfo.CurrentCulture) + " " + day.ToString("ddd", CultureInfo.CurrentCulture), day == DateTime.Today));
            allDayCount = Math.Max(allDayCount, DayItems(items, day).Count(x => x.Appointment.AllDay));
        }

        _hLines.Add((DayTitleHeight, GutterWidth, _contentWidth));
        double allDayHeight = Math.Max(46, 8 + (allDayCount * (ChipHeight + 3)));
        double gridTop = DayTitleHeight + allDayHeight;
        _hLines.Add((gridTop, 0, _contentWidth));
        _labels.Add((new Rect(8, DayTitleHeight + 6, GutterWidth - 10, 32), ControlText.Get("SchedulerViewDefaultAllDayText", AllDayText), false));
        int minutes = (EndHour - StartHour) * 60;
        double height = minutes / SlotMinutes * SlotHeight;
        for (int h = StartHour; h < EndHour; h++)
        {
            _hourLabels.Add((gridTop + ((h - StartHour) * 60 / SlotMinutes * SlotHeight), h.ToString("00", CultureInfo.InvariantCulture) + ":00"));
        }

        for (int s = 1; s <= minutes / SlotMinutes; s++)
        {
            _hLines.Add((gridTop + (s * SlotHeight), GutterWidth, _contentWidth));
        }

        _vLines.Add((GutterWidth, DayTitleHeight, gridTop + height));
        for (int d = 0; d < days; d++)
        {
            DateTime day = start.AddDays(d);
            double x = Col(d), w = Col(d + 1) - x;
            if (d > 0)
            {
                _vLines.Add((x, DayTitleHeight, gridTop + height));
            }

            Rect allDay = new(x, DayTitleHeight, w, allDayHeight);
            _regions.Add(new DayRegion { Kind = RegionKind.AllDay, Day = day, Bounds = allDay });
            double y = allDay.Y + 4;
            foreach (SchedulerAppointmentEventArgs item in DayItems(items, day).Where(x => x.Appointment.AllDay))
            {
                _boxes.Add(new Box { Occurrence = item, Bounds = new Rect(x + 3, y, Math.Max(0, w - 6), ChipHeight), Compact = true });
                y += ChipHeight + 3;
            }

            Rect lane = new(x, gridTop, w, height);
            _regions.Add(new DayRegion { Kind = RegionKind.Timed, Day = day, Bounds = lane });
            DateTime lo = day.AddHours(StartHour), hi = day.AddHours(EndHour);
            foreach ((SchedulerAppointmentEventArgs item, int laneIndex, int lanes) in Pack(DayItems(items, day).Where(x => !x.Appointment.AllDay && x.End > lo && x.Start < hi)))
            {
                DateTime from = item.Start > lo ? item.Start : lo, to = item.End < hi ? item.End : hi;
                double top = Math.Round((from - lo).TotalMinutes / SlotMinutes * SlotHeight);
                double boxHeight = Math.Round((to - from).TotalMinutes / SlotMinutes * SlotHeight);
                double laneWidth = w / lanes;
                _boxes.Add(new Box
                {
                    Occurrence = item,
                    Bounds = new Rect(x + Math.Floor(laneIndex * laneWidth) + 2, gridTop + top + 1, Math.Max(0, Math.Floor(laneWidth) - 4), Math.Max(22, boxHeight - 2)),
                });
            }

            if (ShowCurrentTime && now >= lo && now < hi)
            {
                double y2 = gridTop + Math.Round((now - lo).TotalMinutes / SlotMinutes * SlotHeight);
                _nowMarkers.Add((new Rect(x, y2, w, 1), false));
            }
        }

        _vLines.Add((_contentWidth - 1, DayTitleHeight, gridTop + height));
        _contentHeight = gridTop + height + 1;
    }

    private void LayoutDays(IReadOnlyList<SchedulerAppointmentEventArgs> items, bool month, double width)
    {
        DateTime start = RangeStart;
        DateTime today = DateTime.Today;
        DateTime now = DateTime.Now;
        if (month)
        {
            _contentWidth = Math.Max(width, 700);
            double column = _contentWidth / 7;
            double y = 0;
            for (int week = 0; week < 6; week++)
            {
                double rowHeight = 110;
                for (int d = 0; d < 7; d++)
                {
                    int count = DayItems(items, start.AddDays((week * 7) + d)).Count();
                    rowHeight = Math.Max(rowHeight, 26 + (count * (ChipHeight + 3)) + (ShowCurrentTime && start.AddDays((week * 7) + d) == today ? 20 : 0) + 6);
                }

                for (int d = 0; d < 7; d++)
                {
                    DateTime day = start.AddDays((week * 7) + d);
                    double x = Math.Round(d * column), w = Math.Round((d + 1) * column) - x;
                    Rect cell = new(x, y, w, rowHeight);
                    _regions.Add(new DayRegion { Kind = RegionKind.MonthDay, Day = day, Bounds = cell });
                    if (day == today)
                    {
                        _todayCells.Add(cell);
                    }

                    _labels.Add((new Rect(x + 6, y + 4, Math.Max(0, w - 10), 18), day.ToString("ddd, MMM d", CultureInfo.CurrentCulture), day == today));
                    double itemY = y + 26;
                    if (ShowCurrentTime && day == today)
                    {
                        _nowMarkers.Add((new Rect(x + 6, itemY, Math.Max(0, w - 12), 16), true));
                        itemY += 20;
                    }

                    foreach (SchedulerAppointmentEventArgs item in DayItems(items, day))
                    {
                        _boxes.Add(new Box { Occurrence = item, Bounds = new Rect(x + 5, itemY, Math.Max(0, w - 10), ChipHeight), Compact = true });
                        itemY += ChipHeight + 3;
                    }

                    if (d < 6)
                    {
                        _vLines.Add((x + w - 1, y, y + rowHeight));
                    }
                }

                y += rowHeight;
                _hLines.Add((y - 1, 0, _contentWidth));
            }

            _contentHeight = y;
            return;
        }

        // Agenda: seven day sections.
        _contentWidth = width;
        double top = 0;
        double boxWidth = Math.Min(600, Math.Max(100, width - 24));
        for (int d = 0; d < 7; d++)
        {
            DateTime day = start.AddDays(d);
            List<SchedulerAppointmentEventArgs> dayItems = DayItems(items, day).ToList();
            double y = top + 12;
            _labels.Add((new Rect(12, y, Math.Max(0, width - 24), 18), day.ToString("ddd, MMM d", CultureInfo.CurrentCulture), day == today));
            y += 26;
            bool nowShown = !(ShowCurrentTime && now.Date == day);
            foreach (SchedulerAppointmentEventArgs item in dayItems)
            {
                if (!nowShown && !item.Appointment.AllDay && item.Start > now)
                {
                    _nowMarkers.Add((new Rect(12, y, boxWidth, 16), true));
                    y += 22;
                    nowShown = true;
                }

                _boxes.Add(new Box { Occurrence = item, Bounds = new Rect(12, y, boxWidth, 40) });
                y += 44;
            }

            if (!nowShown)
            {
                _nowMarkers.Add((new Rect(12, y, boxWidth, 16), true));
                y += 22;
            }

            if (dayItems.Count == 0)
            {
                _emptyTexts.Add((new Rect(20, y, Math.Max(0, width - 32), 22), ControlText.Get("SchedulerViewDefaultNoAppointmentsText", NoAppointmentsText)));
                y += 26;
            }

            y += 8;
            Rect section = new(0, top, width, y - top);
            _regions.Add(new DayRegion { Kind = RegionKind.AgendaDay, Day = day, Bounds = section });
            if (day == today)
            {
                _todayCells.Add(section);
            }

            _hLines.Add((y - 1, 0, width));
            top = y;
        }

        _contentHeight = top;
    }

    private void LayoutTimeline(IReadOnlyList<SchedulerAppointmentEventArgs> items, double width)
    {
        DateTime day = RangeStart;
        DateTime lo = day.AddHours(StartHour), hi = day.AddHours(EndHour);
        _contentWidth = Math.Max(width, 700);
        double laneWidth = _contentWidth - TimelineLabelWidth;
        int hours = EndHour - StartHour;
        _labels.Add((new Rect(14, 0, TimelineLabelWidth - 20, 30), ControlText.Get("SchedulerViewDefaultResourceText", ResourceText), false));
        for (int h = 0; h < hours; h++)
        {
            double x = TimelineLabelWidth + Math.Round(h * laneWidth / hours);
            _vLines.Add((x, 0, 30));
            _hourLabels.Add((x, (StartHour + h).ToString(CultureInfo.InvariantCulture) + ":00"));
        }

        _hLines.Add((30, 0, _contentWidth));
        double y = 31;
        DateTime now = DateTime.Now;
        IEnumerable<(string Id, string Text)> rows = new[] { ("", ControlText.Get("SchedulerViewDefaultUnassignedText", UnassignedText)) }
            .Concat(Resources.Select(r => (r.Id, r.Text)));
        foreach ((string id, string text) in rows)
        {
            var entries = Pack(DayItems(items, day).Where(e => (e.ResourceId ?? "") == id && e.End > lo && e.Start < hi));
            int lanes = Math.Max(1, entries.Count == 0 ? 1 : entries.Max(e => e.Lanes));
            double height = lanes * TimelineLaneHeight;
            _labels.Add((new Rect(14, y, TimelineLabelWidth - 20, height), text, false));
            Rect lane = new(TimelineLabelWidth, y, laneWidth, height);
            _regions.Add(new DayRegion { Kind = RegionKind.TimelineLane, Day = day, Resource = id, Bounds = lane });
            foreach ((SchedulerAppointmentEventArgs item, int laneIndex, _) in entries)
            {
                DateTime from = item.Start > lo ? item.Start : lo, to = item.End < hi ? item.End : hi;
                double x1 = TimelineLabelWidth + Math.Round((from - lo).TotalMinutes / (hi - lo).TotalMinutes * laneWidth);
                double x2 = TimelineLabelWidth + Math.Round((to - lo).TotalMinutes / (hi - lo).TotalMinutes * laneWidth);
                _boxes.Add(new Box { Occurrence = item, Bounds = new Rect(x1, y + (laneIndex * TimelineLaneHeight) + 3, Math.Max(8, x2 - x1 - 2), 40), Horizontal = true });
            }

            if (ShowCurrentTime && now >= lo && now < hi)
            {
                double x = TimelineLabelWidth + Math.Round((now - lo).TotalMinutes / (hi - lo).TotalMinutes * laneWidth);
                _nowMarkers.Add((new Rect(x, y, 1, height), false));
            }

            y += height;
            _hLines.Add((y, 0, _contentWidth));
            y++;
        }

        _vLines.Add((TimelineLabelWidth, 0, y));
        _contentHeight = y;
    }

    /// <summary>The slot under a content point (the _locate of the web widget).</summary>
    private Slot? Locate(Point content)
    {
        foreach (DayRegion region in _regions)
        {
            if (region.Bounds.Contains(content))
            {
                return LocateIn(region, content);
            }
        }

        return null;
    }

    private Slot LocateIn(DayRegion region, Point content)
    {
        DateTime day = region.Day;
        if (region.Kind is RegionKind.AllDay or RegionKind.MonthDay or RegionKind.AgendaDay)
        {
            return new Slot { Start = day, End = day.AddDays(1), Resource = region.Resource, AllDay = true };
        }

        int minute = StartHour * 60;
        Rect r = region.Bounds;
        if (region.Kind == RegionKind.TimelineLane)
        {
            double fraction = Math.Clamp((content.X - r.X) / r.Width, 0, 0.99999);
            minute += (int)Math.Floor(fraction * (EndHour - StartHour) * 60 / SlotMinutes) * SlotMinutes;
        }
        else
        {
            minute += (int)Math.Floor(Math.Clamp(content.Y - r.Y, 0, r.Height - 1) / SlotHeight) * SlotMinutes;
        }

        return new Slot { Start = day.AddMinutes(minute), End = day.AddMinutes(minute + SlotMinutes), Resource = region.Resource, AllDay = false };
    }

    /// <summary>The nearest region to a content point (used while dragging outside the regions).</summary>
    private Slot? LocateNearest(Point content)
    {
        DayRegion best = null;
        double distance = double.MaxValue;
        foreach (DayRegion region in _regions)
        {
            Rect r = region.Bounds;
            double dx = content.X < r.Left ? r.Left - content.X : content.X > r.Right ? content.X - r.Right : 0;
            double dy = content.Y < r.Top ? r.Top - content.Y : content.Y > r.Bottom ? content.Y - r.Bottom : 0;
            bool kind = (_drag?.Slot.AllDay ?? false) == (region.Kind is RegionKind.AllDay or RegionKind.MonthDay or RegionKind.AgendaDay);
            if (((dx * dx) + (dy * dy) < distance && kind) || (dx == 0 && dy == 0))
            {
                distance = (dx * dx) + (dy * dy);
                best = region;
            }
        }

        return best is null ? null : LocateIn(best, new Point(Math.Clamp(content.X, best.Bounds.Left, best.Bounds.Right - 1), Math.Clamp(content.Y, best.Bounds.Top, best.Bounds.Bottom - 1)));
    }

    private Box BoxAt(Point content)
    {
        for (int i = _boxes.Count - 1; i >= 0; i--)
        {
            if (_boxes[i].Bounds.Contains(content))
            {
                return _boxes[i];
            }
        }

        return null;
    }

    private bool IsResizeHandle(Box box, Point content)
        => AllowResize && (box.Horizontal ? content.X >= box.Bounds.Right - 8 : !box.Compact && content.Y >= box.Bounds.Bottom - 7);

    /// <summary>The bounds of the first drawn box of an appointment, in control coordinates (tests).</summary>
    internal Rect GetAppointmentBounds(SchedulerAppointment appointment)
    {
        EnsureLayout();
        Box box = _boxes.FirstOrDefault(b => b.Occurrence.Appointment == appointment);
        return box is null ? Rect.Empty : ToClient(box.Bounds);
    }

    /// <summary>The bounds of a toolbar button ("previous", "today", "next" or a view name) in control coordinates (tests).</summary>
    internal Rect GetButtonBounds(string action)
    {
        EnsureLayout();
        return _buttons.FirstOrDefault(b => b.Action == action)?.Bounds ?? Rect.Empty;
    }

    /// <summary>The control point of the slot starting at <paramref name="start"/> (tests).</summary>
    internal Point? GetSlotPoint(DateTime start, string resource = "")
    {
        EnsureLayout();
        foreach (DayRegion region in _regions)
        {
            if (region.Day != start.Date || region.Resource != resource || region.Kind == RegionKind.AllDay)
            {
                continue;
            }

            Rect r = region.Bounds;
            double minutes = (start - region.Day.AddHours(StartHour)).TotalMinutes;
            Point p = region.Kind switch
            {
                RegionKind.Timed => new Point(r.X + (r.Width / 2), r.Y + (Math.Floor(minutes / SlotMinutes) * SlotHeight) + (SlotHeight / 2)),
                RegionKind.TimelineLane => new Point(r.X + ((minutes + (SlotMinutes / 2.0)) / ((EndHour - StartHour) * 60) * r.Width), r.Y + (r.Height / 2)),
                _ => new Point(r.X + (r.Width / 2), r.Bottom - 8),
            };
            return ToClient(p);
        }

        return null;
    }

    #endregion

    #region Rendering

    protected override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        EnsureLayout();
        Size size = RenderSize;
        Rect frame = new(size);
        PlanningGraphics.FillRound(dc, BackgroundColor, frame, 10);
        DrawToolbar(dc);
        Rect viewport = Viewport;
        dc.PushClip(new RectangleGeometry(viewport));
        DrawContent(dc, viewport);
        dc.Pop();
        _vScroll.Paint(dc);
        _hScroll.Paint(dc);
        PlanningGraphics.DrawRound(dc, BorderColor, 1, frame, 10);
        if (_drag is { Moved: true })
        {
            DrawPreview(dc);
        }

        if (!IsEnabled)
        {
            PlanningGraphics.FillRound(dc, PlanningGraphics.WithAlpha(BackgroundColor, 0.45), frame, 10);
        }
    }

    private void DrawToolbar(DrawingContext dc)
    {
        Color text = TextColor, soft = SoftColor;
        foreach (ToolButton button in _buttons)
        {
            if (button.Pressed)
            {
                PlanningGraphics.FillRound(dc, soft, button.Bounds, 5);
            }
            else if (button == _hoverButton || button == _pressedButton)
            {
                PlanningGraphics.FillRound(dc, PlanningGraphics.WithAlpha(soft, 0.8), button.Bounds, 5);
            }

            PlanningGraphics.Text(dc, this, button.Text, Regular, button.Action is "previous" or "next" ? FontSize + 3 : FontSize, button.Pressed ? PrimaryColor : text, button.Bounds, TextAlignment.Center);
        }

        ToolButton next = _buttons.First(b => b.Action == "next");
        ToolButton firstView = _buttons.First(b => b.Action == nameof(SchedulerViewMode.Day));
        PlanningGraphics.Text(dc, this, TitleText, Bold, FontSize, text, PlanningGraphics.LTRB(next.Bounds.Right + 4, 0, firstView.Bounds.Left - 8, ToolbarHeight));
        PlanningGraphics.HLine(dc, BorderColor, 1, RenderSize.Width - 1, ToolbarHeight);
    }

    private void DrawContent(DrawingContext dc, Rect viewport)
    {
        Rect visible = new(ToContent(viewport.TopLeft), viewport.Size);
        Color border = BorderColor, muted = MutedColor, soft = SoftColor;
        foreach (Rect cell in _todayCells)
        {
            if (cell.IntersectsWith(visible))
            {
                PlanningGraphics.Fill(dc, soft, ToClient(cell));
            }
        }

        if (_drag is { Moved: true, Item: null } create)
        {
            DrawCreateRange(dc, create);
        }

        foreach ((double y, double x1, double x2) in _hLines)
        {
            if (y >= visible.Top - 1 && y <= visible.Bottom)
            {
                Point a = ToClient(new Point(x1, y)), b = ToClient(new Point(x2, y));
                PlanningGraphics.HLine(dc, border, a.X, b.X, a.Y);
            }
        }

        foreach ((double x, double y1, double y2) in _vLines)
        {
            if (x >= visible.Left - 1 && x <= visible.Right && y2 >= visible.Top && y1 <= visible.Bottom)
            {
                Point a = ToClient(new Point(x, y1)), b = ToClient(new Point(x, y2));
                PlanningGraphics.VLine(dc, border, a.X, a.Y, b.Y);
            }
        }

        Typeface regular = Regular, bold = Bold;
        foreach ((Rect bounds, string text, bool today) in _labels)
        {
            if (!bounds.IntersectsWith(visible))
            {
                continue;
            }

            bool title = View is SchedulerViewMode.Day or SchedulerViewMode.Week or SchedulerViewMode.WorkWeek && bounds.Y == 0;
            bool gutter = bounds.X < GutterWidth && View is not SchedulerViewMode.Month and not SchedulerViewMode.Agenda and not SchedulerViewMode.Timeline && !title;
            Typeface font = View == SchedulerViewMode.Agenda ? bold : regular;
            double fontSize = View == SchedulerViewMode.Month ? SmallSize : FontSize;
            Color color = (View == SchedulerViewMode.Month && !today) || gutter ? muted : TextColor;
            if (today && title)
            {
                color = PrimaryColor;
            }

            Rect r = ToClient(bounds);
            if (bounds.Height > 24 && !title && View != SchedulerViewMode.Agenda)
            {
                // Wrapped (the "All day" gutter caption, timeline resource names).
                int lines = Math.Max(1, (int)(r.Height / (fontSize * 1.25)));
                double height = PlanningGraphics.DrawWrapped(null, this, text, font, fontSize, color, r.TopLeft, r.Width, lines, measureOnly: true);
                double y = View == SchedulerViewMode.Timeline ? r.Y + Math.Max(0, (r.Height - height) / 2) : r.Y;
                PlanningGraphics.DrawWrapped(dc, this, text, font, fontSize, color, new Point(r.X, y), r.Width, lines);
            }
            else
            {
                PlanningGraphics.Text(dc, this, text, font, fontSize, color, r, title ? TextAlignment.Center : TextAlignment.Left);
            }
        }

        foreach ((double pos, string text) in _hourLabels)
        {
            if (View == SchedulerViewMode.Timeline)
            {
                PlanningGraphics.Text(dc, this, text, regular, SmallSize, muted, ToClient(new Rect(pos + 7, 0, 60, 30)));
            }
            else if (pos >= visible.Top - 10 && pos <= visible.Bottom + 10)
            {
                PlanningGraphics.Text(dc, this, text, regular, SmallSize, muted, ToClient(new Rect(0, pos - 4, GutterWidth - 16, 14)), TextAlignment.Right);
            }
        }

        foreach ((Rect bounds, string text) in _emptyTexts)
        {
            if (bounds.IntersectsWith(visible))
            {
                PlanningGraphics.Text(dc, this, text, regular, SmallSize, muted, ToClient(bounds));
            }
        }

        foreach (Box box in _boxes)
        {
            if (box.Bounds.IntersectsWith(visible))
            {
                DrawBox(dc, box);
            }
        }

        if (IsKeyboardFocused && _focusSlot is Slot focus && _drag is null)
        {
            foreach (Rect area in RangeAreas(focus))
            {
                PlanningGraphics.DrawRound(dc, PrimaryColor, 2, ToClient(area), 3);
            }
        }

        Color danger = DangerColor;
        foreach ((Rect bounds, bool label) in _nowMarkers)
        {
            Rect r = ToClient(bounds);
            if (label)
            {
                PlanningGraphics.HLine(dc, danger, r.X, r.Right, r.Y);
                PlanningGraphics.Text(dc, this, "● " + DateTime.Now.ToString("t", CultureInfo.CurrentCulture), regular, SmallSize, danger, new Rect(r.X, r.Y + 2, r.Width, Math.Max(0, r.Height - 2)));
            }
            else if (bounds.Height == 1)
            {
                PlanningGraphics.HLine(dc, danger, r.X, r.Right, r.Y);
                PlanningGraphics.FillCircle(dc, danger, new Point(r.X + 3.5, r.Y + 0.5), 3.5);
            }
            else
            {
                PlanningGraphics.VLine(dc, danger, r.X, r.Y, r.Bottom);
            }
        }
    }

    private void DrawBox(DrawingContext dc, Box box)
    {
        SchedulerAppointmentEventArgs item = box.Occurrence;
        Rect r = ToClient(box.Bounds);
        if (r.Width <= 0 || r.Height <= 0)
        {
            return;
        }

        Color tone = ToneColor(item.Appointment.Tone);
        Color back = PlanningGraphics.WithAlpha(tone, IsDark ? 0.22 : 0.13);
        bool dragged = _drag is { Moved: true } && _drag.Item is not null && _drag.Item.Appointment == item.Appointment && _drag.Item.Start == item.Start;
        if (dragged)
        {
            back = PlanningGraphics.WithAlpha(back, 0.5);
        }

        PlanningGraphics.FillRound(dc, back, r, 5);
        dc.PushClip(new RectangleGeometry(new Rect(r.X, r.Y, 3, r.Height)));
        PlanningGraphics.FillRound(dc, tone, r, 5);
        dc.Pop();
        bool focused = IsKeyboardFocused && _focusAppointment is (string id, DateTime start) && id == item.Appointment.Id && start == item.Start;
        if (focused || box == _hoverBox)
        {
            PlanningGraphics.DrawRound(dc, focused ? PrimaryColor : PlanningGraphics.WithAlpha(tone, 0.5), focused ? 2 : 1, r, 5);
        }

        Color text = IsDark ? PlanningGraphics.Blend(tone, Colors.White, 0.75) : PlanningGraphics.Blend(tone, Colors.Black, 0.85);
        string resource = string.IsNullOrEmpty(item.ResourceId) ? "" : " · " + (Resources.FirstOrDefault(x => x.Id == item.ResourceId)?.Text ?? item.ResourceId);
        string detail = (item.Appointment.AllDay ? ControlText.Get("SchedulerViewDefaultAllDayText", AllDayText)
            : item.Start.ToString("t", CultureInfo.CurrentCulture) + " – " + item.End.ToString("t", CultureInfo.CurrentCulture))
            + (item.Appointment.Recurrence != null ? " ↻" : "") + resource;
        Rect inner = PlanningGraphics.LTRB(r.X + 8, r.Y + 3, r.Right - 5, r.Bottom - 2);
        dc.PushClip(new RectangleGeometry(r));
        if (box.Compact || r.Height < 34)
        {
            PlanningGraphics.Text(dc, this, item.Appointment.Text, Regular, SmallSize, text, new Rect(inner.X, r.Y, inner.Width, Math.Min(r.Height, ChipHeight)));
        }
        else
        {
            // Title and up to two detail lines, centered vertically like the flex box of the web widget.
            double detailHeight = PlanningGraphics.DrawWrapped(null, this, detail, Regular, SmallSize, text, default, inner.Width, 2, measureOnly: true);
            double content = 17 + 1 + detailHeight;
            double top = Math.Round(r.Y + Math.Max(3, (r.Height - content) / 2));
            PlanningGraphics.Text(dc, this, item.Appointment.Text, Regular, FontSize, text, new Rect(inner.X, top, inner.Width, 17));
            PlanningGraphics.DrawWrapped(dc, this, detail, Regular, SmallSize, text, new Point(inner.X, top + 18), inner.Width, 2);
        }

        dc.Pop();
    }

    private void DrawCreateRange(DrawingContext dc, DragState drag)
    {
        Color fill = PlanningGraphics.WithAlpha(PrimaryColor, 0.12);
        foreach (Rect area in RangeAreas(Proposal(drag)))
        {
            PlanningGraphics.FillRound(dc, fill, ToClient(area), 4);
        }
    }

    /// <summary>The content rectangles covered by a slot range (one per day/resource region).</summary>
    private IEnumerable<Rect> RangeAreas(Slot range)
    {
        foreach (DayRegion region in _regions)
        {
            bool allDayRegion = region.Kind is RegionKind.AllDay or RegionKind.MonthDay or RegionKind.AgendaDay;
            if (region.Resource != (range.Resource ?? "") || allDayRegion != (range.AllDay || View == SchedulerViewMode.Agenda))
            {
                continue;
            }

            DateTime lo = allDayRegion ? region.Day : region.Day.AddHours(StartHour);
            DateTime hi = allDayRegion ? region.Day.AddDays(1) : region.Day.AddHours(EndHour);
            DateTime from = range.Start > lo ? range.Start : lo, to = range.End < hi ? range.End : hi;
            if (to <= from)
            {
                continue;
            }

            Rect r = region.Bounds;
            Rect inset = r;
            inset.Inflate(-1, -1);
            yield return region.Kind switch
            {
                RegionKind.Timed => new Rect(r.X + 1, r.Y + ((from - lo).TotalMinutes / SlotMinutes * SlotHeight), Math.Max(0, r.Width - 2), (to - from).TotalMinutes / SlotMinutes * SlotHeight),
                RegionKind.TimelineLane => new Rect(r.X + ((from - lo).TotalMinutes / (hi - lo).TotalMinutes * r.Width), r.Y + 1, (to - from).TotalMinutes / (hi - lo).TotalMinutes * r.Width, Math.Max(0, r.Height - 2)),
                _ => inset,
            };
        }
    }

    private void DrawPreview(DrawingContext dc)
    {
        Slot proposal = Proposal(_drag);
        string text = (_drag.Item?.Appointment.Text ?? ControlText.Get("SchedulerViewDefaultNewAppointmentText", NewAppointmentText)) + " · "
            + proposal.Start.ToString("MMM d, t", CultureInfo.CurrentCulture) + " – " + proposal.End.ToString("t", CultureInfo.CurrentCulture);
        double width = PlanningGraphics.Measure(this, text, Regular, FontSize);
        Rect r = new(_drag.Location.X + 12, _drag.Location.Y + 12, Math.Min(300, width + 20), 32);
        Size size = RenderSize;
        if (r.Right > size.Width - 2)
        {
            r.X = Math.Max(2, _drag.Location.X - 12 - r.Width);
        }

        if (r.Bottom > size.Height - 2)
        {
            r.Y = Math.Max(2, _drag.Location.Y - 12 - r.Height);
        }

        PlanningGraphics.Shadow(dc, r, 6, Colors.Black, 6, 0.03);
        PlanningGraphics.FillRound(dc, BackgroundColor, r, 6);
        PlanningGraphics.DrawRound(dc, PrimaryColor, 1, r, 6);
        Rect label = r;
        label.Inflate(-10, 0);
        PlanningGraphics.Text(dc, this, text, Regular, FontSize, TextColor, label);
    }

    #endregion

    #region Mouse

    private PlanningScrollBar ScrollBarAt(Point p) => _vScroll.Contains(p) ? _vScroll : _hScroll.Contains(p) ? _hScroll : null;

    private ToolButton ButtonAt(Point p) => _buttons.FirstOrDefault(b => b.Bounds.Contains(p));

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        EnsureLayout();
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

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        e.Handled = true;
        if (ButtonAt(p) is ToolButton button)
        {
            _pressedButton = button;
            CaptureMouse();
            InvalidateVisual();
            return;
        }

        if (!Viewport.Contains(p))
        {
            return;
        }

        Point content = ToContent(p);
        Box box = BoxAt(content);
        if (e.ClickCount >= 2)
        {
            _drag = null;
            if (box is not null)
            {
                OnAppointmentDoubleClick(box.Occurrence);
            }
            else if (Locate(content) is Slot slot)
            {
                ProcessSlotDoubleClick(slot.Start, slot.End, slot.Resource);
            }

            return;
        }

        if (box is not null)
        {
            _focusAppointment = (box.Occurrence.Appointment.Id, box.Occurrence.Start);
            _focusSlot = null;
            InvalidateVisual();
        }

        Slot? located = Locate(content);
        if (located is null)
        {
            return;
        }

        if (box is null)
        {
            _focusSlot = located;
            _focusAppointment = null;
            InvalidateVisual();
        }

        bool resize = box is not null && IsResizeHandle(box, content);
        _clickOnly = box is not null ? !(resize ? AllowResize : AllowMove) : !AllowCreate;
        _drag = new DragState { Origin = p, Slot = located.Value, Target = located.Value, Item = box?.Occurrence, Resize = resize, Location = p };
        CaptureMouse();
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

        _vScroll.OnMouseMove(p);
        _hScroll.OnMouseMove(p);
        DragState drag = _drag;
        if (drag is null || _clickOnly)
        {
            UpdateHover(p);
            return;
        }

        if (!drag.Moved && Math.Sqrt(Math.Pow(p.X - drag.Origin.X, 2) + Math.Pow(p.Y - drag.Origin.Y, 2)) < 5)
        {
            return;
        }

        drag.Moved = true;
        drag.Location = p;
        Rect viewport = Viewport;
        if (p.Y > viewport.Bottom - 28)
        {
            _vScroll.Value += 20;
        }
        else if (p.Y < viewport.Top + 28)
        {
            _vScroll.Value -= 20;
        }

        Point content = ToContent(p);
        if ((Locate(content) ?? LocateNearest(content)) is Slot target)
        {
            drag.Target = target;
        }

        InvalidateVisual();
    }

    private void UpdateHover(Point p)
    {
        EnsureLayout();
        ToolButton button = ButtonAt(p);
        Box box = Viewport.Contains(p) ? BoxAt(ToContent(p)) : null;
        if (button != _hoverButton || box != _hoverBox)
        {
            _hoverButton = button;
            _hoverBox = box;
            InvalidateVisual();
        }

        Cursor cursor = box is not null && IsEnabled && IsResizeHandle(box, ToContent(p)) ? (box.Horizontal ? Cursors.SizeWE : Cursors.SizeNS) : button is not null ? Cursors.Hand : null;
        if (Cursor != cursor)
        {
            Cursor = cursor;
        }
    }

    /// <summary>The range a drag proposes (the _proposal of the web widget).</summary>
    private Slot Proposal(DragState d)
    {
        if (d.Item is null)
        {
            return new Slot
            {
                Start = d.Slot.Start < d.Target.Start ? d.Slot.Start : d.Target.Start,
                End = d.Slot.End > d.Target.End ? d.Slot.End : d.Target.End,
                Resource = d.Slot.Resource,
                AllDay = d.Slot.AllDay,
            };
        }

        DateTime start = d.Item.Start, end = d.Item.End;
        bool allDay = d.Item.Appointment.AllDay;
        if (d.Resize)
        {
            DateTime minimum = start + (allDay ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(SlotMinutes));
            DateTime target = allDay ? d.Target.End.AddTicks(-1).Date.AddDays(1) : d.Target.End;
            end = target > minimum ? target : minimum;
        }
        else
        {
            TimeSpan delta = allDay ? TimeSpan.FromDays((d.Target.Start.Date - d.Slot.Start.Date).Days) : d.Target.Start - d.Slot.Start;
            start += delta;
            end += delta;
        }

        return new Slot { Start = start, End = end, Resource = d.Resize ? d.Item.ResourceId : d.Target.Resource, AllDay = allDay };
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

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (_pressedButton is ToolButton pressed)
        {
            _pressedButton = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (ButtonAt(p) == pressed)
            {
                ProcessNavigate(pressed.Action);
            }

            return;
        }

        DragState drag = _drag;
        bool clickOnly = _clickOnly;
        _drag = null;
        _clickOnly = false;
        ReleaseMouseCapture();
        if (drag is null)
        {
            return;
        }

        InvalidateVisual();
        if (!drag.Moved || clickOnly)
        {
            if (drag.Item is not null && IsEnabled)
            {
                OnAppointmentClick(drag.Item);
            }

            return;
        }

        Slot proposal = Proposal(drag);
        if (drag.Item is null)
        {
            ProcessCreate(proposal.Start, proposal.End, proposal.Resource, proposal.AllDay);
        }
        else
        {
            ProcessChange(drag.Item, proposal.Start, proposal.End, proposal.Resource, drag.Resize);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _scrollTracking?.Cancel();
        _scrollTracking = null;
        _pressedButton = null;
        CancelDrag();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _vScroll.OnMouseLeave();
        _hScroll.OnMouseLeave();
        if (_hoverBox is not null || _hoverButton is not null)
        {
            _hoverBox = null;
            _hoverButton = null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        EnsureLayout();

        // A notch the view cannot use goes to the scrollable element around it (scroll chaining).
        PlanningScrollBar bar = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? _hScroll : _vScroll;
        if (WpfNt.Windows.Controls.ScrollChaining.ShouldPassWheel(this, e, bar.CanScroll(-e.Delta)))
        {
            return;
        }

        bar.OnWheel(e.Delta);
        WpfNt.Windows.Controls.ScrollChaining.OnWheelScrolled(this, e);
        e.Handled = true;
    }

    /// <summary>What the page of the remote backend moves before the server answers.</summary>
    void WpfNt.Windows.Controls.IScrollAreaElement.GetScrollAreas(IList<WpfNt.Windows.Controls.ScrollArea> areas)
    {
        EnsureLayout();
        if (!_hScroll.IsNeeded && !_vScroll.IsNeeded)
        {
            return;
        }

        areas.Add(new WpfNt.Windows.Controls.ScrollArea
        {
            Key = this,
            Bounds = Viewport,
            Position = new Point(_hScroll.Value, _vScroll.Value),
            Maximum = new Point(_hScroll.IsNeeded ? _hScroll.MaxValue : 0, _vScroll.IsNeeded ? _vScroll.MaxValue : 0),
            Wheel = _vScroll.IsNeeded ? _vScroll.SmallChange : 0,
            Bars = [_hScroll.DragParts, _vScroll.DragParts],
        });
    }

    // Scroll chaining (WpfNt.Windows.Controls.ScrollChaining): a finger pans the view through its bars, and a pan or a
    // wheel notch it cannot use goes on to the scrollable element around it.
    bool WpfNt.Windows.Controls.IScrollChainElement.CanScroll(Orientation axis, double delta, Point position)
    {
        EnsureLayout();
        return (axis == Orientation.Vertical ? _vScroll : _hScroll).CanScroll(delta);
    }

    double WpfNt.Windows.Controls.IScrollChainElement.ScrollBy(Orientation axis, double delta, Point position)
    {
        EnsureLayout();
        return (axis == Orientation.Vertical ? _vScroll : _hScroll).ScrollBy(delta);
    }

    private void CancelDrag()
    {
        if (_drag is not null)
        {
            _drag = null;
            _clickOnly = false;
            InvalidateVisual();
        }
    }

    #endregion

    #region Keyboard

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    private SchedulerAppointmentEventArgs FocusedOccurrence()
    {
        EnsureLayout();
        return _focusAppointment is (string id, DateTime start)
            ? _boxes.Select(b => b.Occurrence).FirstOrDefault(o => o.Appointment.Id == id && o.Start == start) ?? _boxes.Select(b => b.Occurrence).FirstOrDefault(o => o.Appointment.Id == id)
            : null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        EnsureLayout();
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        // Alt+arrows move the focused appointment, Alt+Shift+arrows resize it.
        if ((modifiers & ModifierKeys.Alt) != 0 && key is Key.Left or Key.Right or Key.Up or Key.Down && FocusedOccurrence() is SchedulerAppointmentEventArgs moving)
        {
            bool resize = (modifiers & ModifierKeys.Shift) != 0;
            TimeSpan delta = (key is Key.Up or Key.Left ? -1 : 1) * (key is Key.Left or Key.Right || moving.Appointment.AllDay ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(SlotMinutes));
            if (resize ? AllowResize : AllowMove)
            {
                DateTime start = moving.Start + (resize ? TimeSpan.Zero : delta);
                ProcessChange(moving, start, moving.End + delta, moving.ResourceId, resize);
                _focusAppointment = (moving.Appointment.Id, start);
            }

            e.Handled = true;
            return;
        }

        // Tab moves between the appointments (the focusable buttons of the web control).
        if (key == Key.Tab && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            List<SchedulerAppointmentEventArgs> order = _boxes.Select(b => b.Occurrence).ToList();
            SchedulerAppointmentEventArgs current = FocusedOccurrence();
            int index = current is null ? -1 : order.IndexOf(current);
            int next = (modifiers & ModifierKeys.Shift) != 0 ? (index < 0 ? order.Count - 1 : index - 1) : index + 1;
            if (next >= 0 && next < order.Count)
            {
                _focusAppointment = (order[next].Appointment.Id, order[next].Start);
                _focusSlot = null;
                EnsureVisible(_boxes[next].Bounds);
                InvalidateVisual();
                e.Handled = true;
            }

            return;
        }

        if (key == Key.Escape)
        {
            if (_drag is not null)
            {
                ReleaseMouseCapture();
                CancelDrag();
                e.Handled = true;
            }

            return;
        }

        if (key is Key.PageUp or Key.PageDown)
        {
            ProcessNavigate(key == Key.PageDown ? "next" : "previous");
            e.Handled = true;
            return;
        }

        if (FocusedOccurrence() is SchedulerAppointmentEventArgs item && _focusSlot is null)
        {
            if (key is Key.Enter or Key.Space)
            {
                OnAppointmentClick(item);
                e.Handled = true;
                return;
            }

            if (key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                // Arrows leave the appointment for the slot it starts in.
                _focusSlot = new Slot { Start = item.Start, End = item.Start.AddMinutes(SlotMinutes), Resource = item.ResourceId, AllDay = item.Appointment.AllDay };
                _focusAppointment = null;
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        Slot slot = _focusSlot ?? DefaultSlot();
        switch (key)
        {
            case Key.Enter:
                ProcessSlotDoubleClick(slot.Start, slot.End, slot.Resource);
                break;
            case Key.Insert:
                if (AllowCreate)
                {
                    ProcessCreate(slot.Start, slot.End, slot.Resource, slot.AllDay);
                }

                break;
            case Key.Left:
            case Key.Right:
            case Key.Up:
            case Key.Down:
                MoveFocusSlot(slot, key);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private Slot DefaultSlot()
    {
        bool allDay = View is SchedulerViewMode.Month or SchedulerViewMode.Agenda;
        DateTime start = RangeStart.AddHours(allDay ? 0 : StartHour);
        return new Slot { Start = start, End = allDay ? start.AddDays(1) : start.AddMinutes(SlotMinutes), AllDay = allDay, Resource = "" };
    }

    private void MoveFocusSlot(Slot slot, Key key)
    {
        int sign = key is Key.Left or Key.Up ? -1 : 1;
        bool vertical = key is Key.Up or Key.Down;
        Slot next = slot;
        switch (View)
        {
            case SchedulerViewMode.Month:
                next.Start = slot.Start.AddDays(sign * (vertical ? 7 : 1));
                break;
            case SchedulerViewMode.Agenda:
                next.Start = slot.Start.AddDays(sign);
                break;
            case SchedulerViewMode.Timeline:
                if (vertical)
                {
                    List<string> ids = new[] { "" }.Concat(Resources.Select(r => r.Id)).ToList();
                    int index = Math.Clamp(ids.IndexOf(slot.Resource ?? "") + sign, 0, ids.Count - 1);
                    next.Resource = ids[index];
                }
                else
                {
                    next.Start = slot.Start.AddMinutes(sign * SlotMinutes);
                }

                break;
            default:
                next.Start = vertical ? slot.Start.AddMinutes(sign * SlotMinutes) : slot.Start.AddDays(sign);
                break;
        }

        next.End = slot.AllDay ? next.Start.AddDays(1) : next.Start.AddMinutes(SlotMinutes);
        bool inRange = next.Start >= RangeStart && next.Start < RangeEnd
            && (slot.AllDay || (next.Start.TimeOfDay >= TimeSpan.FromHours(StartHour) && next.Start.TimeOfDay < TimeSpan.FromHours(EndHour)));
        if (inRange)
        {
            _focusSlot = next;
            _focusAppointment = null;
            if (GetSlotPoint(next.Start, next.Resource ?? "") is Point p)
            {
                Point c = ToContent(p);
                EnsureVisible(new Rect(c.X - 5, c.Y - SlotHeight, 10, SlotHeight * 2));
            }

            InvalidateVisual();
        }
    }

    private void EnsureVisible(Rect content)
    {
        Rect viewport = Viewport;
        if (content.Top < _vScroll.Value)
        {
            _vScroll.Value = content.Top;
        }
        else if (content.Bottom > _vScroll.Value + viewport.Height)
        {
            _vScroll.Value = content.Bottom - viewport.Height;
        }
    }

    #endregion
}
