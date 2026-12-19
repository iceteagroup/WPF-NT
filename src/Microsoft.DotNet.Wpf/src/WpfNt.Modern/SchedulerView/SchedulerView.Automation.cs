// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a scheduler and do with it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. The rows are the occurrences of the visible range (recurrences expanded), by
// start. click_appointment and click_slot are real clicks on the appointment's box and on a time slot (scrolled into
// view), set_view and navigate real clicks on the toolbar's buttons, so AppointmentClick, AppointmentDoubleClick,
// SlotDoubleClick, ViewChanged and RangeChanged run as for the user; move_appointment, resize_appointment and
// create_appointment propose the change as a drag does (AppointmentMoving/Resizing/Creating, then Moved/Resized).
public partial class SchedulerView : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_schedulerAppointment = PlatformAutomation.Parameter("appointment", typeof(object),
        "The occurrence: its index in the data rows (the visible range, by start), the appointment's id, or its text.");

    private static readonly AutomationActionParameter s_schedulerResource = PlatformAutomation.Parameter("resource", typeof(string), "The resource: its id or text (Timeline lanes; default: none).", required: false);

    private static readonly AutomationActionTable s_schedulerActions = new(
        AutomationActionTable.Action<SchedulerView>("click_appointment", "A real click on an appointment's box (scrolled into view): raises AppointmentClick (AppointmentDoubleClick with double).",
            [s_schedulerAppointment, PlatformAutomation.Parameter("double", typeof(bool), "A double click.", required: false)],
            (s, a) => s.AutomationClickAppointment(s.AutomationOccurrence(PlatformAutomation.Required(a, "appointment")), PlatformAutomation.Bool(a, "double", false))),
        AutomationActionTable.Action<SchedulerView>("click_slot", "A real click on the time slot (or day) at a start: focuses it; with double, raises SlotDoubleClick.",
            [PlatformAutomation.Parameter("start", typeof(DateTime), "The slot's start (yyyy-MM-ddTHH:mm; a day in Month view)."), s_schedulerResource,
             PlatformAutomation.Parameter("double", typeof(bool), "A double click (default: false).", required: false)],
            (s, a) => s.AutomationClickSlot(DrawnControlAutomation.Date(a, "start"), s.AutomationResource(PlatformAutomation.TextArgument(a, "resource")), PlatformAutomation.Bool(a, "double", false))),
        AutomationActionTable.Action<SchedulerView>("set_view", "A real click on a view button of the toolbar (Day, Week, WorkWeek, Month, Agenda, Timeline): raises ViewChanged.",
            [PlatformAutomation.Parameter("view", typeof(SchedulerViewMode), "Day, Week, WorkWeek, Month, Agenda or Timeline.")], (s, a) =>
            {
                string text = PlatformAutomation.RequiredText(a, "view").Replace(" ", "", StringComparison.Ordinal);
                if (!Enum.TryParse(text, ignoreCase: true, out SchedulerViewMode mode) || !Enum.IsDefined(mode))
                {
                    throw new AutomationException($"no view '{text}' ({string.Join(", ", Enum.GetNames<SchedulerViewMode>())})");
                }

                return DrawnControlAutomation.With(s.AutomationClickButton(mode.ToString()), ("view", s.View.ToString()));
            }),
        AutomationActionTable.Action<SchedulerView>("navigate", "A real click on the toolbar's previous, today or next button: raises RangeChanged.",
            [PlatformAutomation.Parameter("direction", typeof(string), "previous, today or next.")], (s, a) =>
            {
                string direction = PlatformAutomation.RequiredText(a, "direction").ToLowerInvariant() switch
                {
                    "previous" or "prev" or "back" or "-1" => "previous",
                    "next" or "forward" or "1" => "next",
                    "today" => "today",
                    var other => throw new AutomationException($"no direction '{other}' (previous, today, next)"),
                };
                return DrawnControlAutomation.With(s.AutomationClickButton(direction), ("range_start", DrawnControlAutomation.DateText(s.RangeStart)), ("range_end", DrawnControlAutomation.DateText(s.RangeEnd)));
            }),
        AutomationActionTable.Action<SchedulerView>("go_to_date", "Shows the period that contains a date.", [PlatformAutomation.Parameter("date", typeof(DateTime), "The date.")], (s, a) =>
        {
            s.Date = DrawnControlAutomation.Date(a, "date");
            return DrawnControlAutomation.Result(("range_start", DrawnControlAutomation.DateText(s.RangeStart)), ("range_end", DrawnControlAutomation.DateText(s.RangeEnd)));
        }),
        AutomationActionTable.Action<SchedulerView>("move_appointment", "Moves an occurrence to a new start (and resource), keeping its duration, as a drag does (AllowMove).",
            [s_schedulerAppointment, PlatformAutomation.Parameter("start", typeof(DateTime), "The new start (in the visible range)."), s_schedulerResource], (s, a) =>
            {
                SchedulerAppointmentEventArgs occurrence = s.AutomationOccurrence(PlatformAutomation.Required(a, "appointment"));
                DateTime start = DrawnControlAutomation.Date(a, "start");
                string resource = PlatformAutomation.TextArgument(a, "resource") is { } given ? s.AutomationResource(given) : occurrence.ResourceId;
                return s.AutomationChange(occurrence, start, start + (occurrence.End - occurrence.Start), resource, resize: false);
            }),
        AutomationActionTable.Action<SchedulerView>("resize_appointment", "Changes the end of an occurrence, as a drag of its edge does (AllowResize).",
            [s_schedulerAppointment, PlatformAutomation.Parameter("end", typeof(DateTime), "The new end.")], (s, a) =>
            {
                SchedulerAppointmentEventArgs occurrence = s.AutomationOccurrence(PlatformAutomation.Required(a, "appointment"));
                return s.AutomationChange(occurrence, occurrence.Start, DrawnControlAutomation.Date(a, "end"), occurrence.ResourceId, resize: true);
            }),
        AutomationActionTable.Action<SchedulerView>("create_appointment", "Creates an appointment over a range of slots, as a drag over empty slots does (AllowCreate): raises AppointmentCreating.",
            [PlatformAutomation.Parameter("start", typeof(DateTime), "The start (on a slot boundary, in the visible range)."), PlatformAutomation.Parameter("end", typeof(DateTime), "The end."), s_schedulerResource], (s, a) =>
            {
                if (!s.AllowCreate || !s.IsEnabled)
                {
                    throw new AutomationException("the scheduler does not create appointments (AllowCreate is false, or it is disabled)");
                }

                DateTime start = DrawnControlAutomation.Date(a, "start"), end = DrawnControlAutomation.Date(a, "end");
                int before = s.Appointments.Count;
                s.ProcessCreate(start, end, s.AutomationResource(PlatformAutomation.TextArgument(a, "resource")), allDay: false);
                return s.Appointments.Count > before
                    ? DrawnControlAutomation.Result(("created", s.Appointments[^1].Text), ("start", DrawnControlAutomation.DateText(start)), ("end", DrawnControlAutomation.DateText(end)))
                    : throw new AutomationException("no appointment was created (out of the visible range, not on slot boundaries, or an AppointmentCreating handler cancelled it)");
            }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_schedulerActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_schedulerActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        IReadOnlyList<SchedulerAppointmentEventArgs> occurrences = GetOccurrences();
        object[] Cells(SchedulerAppointmentEventArgs o, bool raw) =>
        [
            o.Appointment.Id, o.Appointment.Text,
            raw ? o.Start : DrawnControlAutomation.DateText(o.Start),
            raw ? o.End : DrawnControlAutomation.DateText(o.End),
            raw ? o.ResourceId : AutomationResourceText(o.ResourceId),
            o.Appointment.AllDay, o.Appointment.Recurrence is not null, o.Appointment.Tone.ToString(),
        ];

        var details = new Dictionary<string, object>
        {
            ["kind"] = "scheduler",
            ["view"] = View.ToString(),
            ["date"] = DrawnControlAutomation.DateText(Date),
            ["title"] = TitleText,
            ["range_start"] = DrawnControlAutomation.DateText(RangeStart),
            ["range_end"] = DrawnControlAutomation.DateText(RangeEnd),
            ["start_hour"] = StartHour,
            ["end_hour"] = EndHour,
            ["slot_minutes"] = SlotDuration,
            ["appointments"] = Appointments.Count,
            ["resources"] = Resources.Select(r => (object)new Dictionary<string, object> { ["id"] = r.Id, ["text"] = r.Text }).ToArray(),
            ["focused"] = _focusAppointment is { } focus ? new Dictionary<string, object> { ["id"] = focus.Id, ["start"] = DrawnControlAutomation.DateText(focus.Start) } : null,
            ["focused_slot"] = _focusSlot is { } slot ? DrawnControlAutomation.DateText(slot.Start) : null,
            ["allow_create"] = AllowCreate,
            ["allow_move"] = AllowMove,
            ["allow_resize"] = AllowResize,
        };

        return DrawnControlAutomation.Page(occurrences, offset, limit, options, ["Id", "Subject", "Start", "End", "Resource", "AllDay", "Recurring", "Tone"],
            o => Cells(o, raw: false), o => Cells(o, raw: true), details);
    }

    private string AutomationResourceText(string id)
        => string.IsNullOrEmpty(id) ? "" : Resources.FirstOrDefault(r => r.Id == id)?.Text ?? id;

    private string AutomationResource(string what)
    {
        if (string.IsNullOrEmpty(what))
        {
            return "";
        }

        SchedulerResource[] resources = [.. Resources];
        return resources[DrawnControlAutomation.Find(resources, what, r => r.Text, "resource", r => r.Id)].Id;
    }

    private SchedulerAppointmentEventArgs AutomationOccurrence(object what)
    {
        IReadOnlyList<SchedulerAppointmentEventArgs> occurrences = GetOccurrences();
        return occurrences[DrawnControlAutomation.Find(occurrences, what, o => o.Appointment.Text, "appointment", o => o.Appointment.Id)];
    }

    private object AutomationClickAppointment(SchedulerAppointmentEventArgs occurrence, bool twice)
    {
        UpdateLayout();
        EnsureLayout();
        Box box = _boxes.FirstOrDefault(b => b.Occurrence.Appointment == occurrence.Appointment && b.Occurrence.Start == occurrence.Start)
            ?? _boxes.FirstOrDefault(b => b.Occurrence.Appointment == occurrence.Appointment)
            ?? throw new AutomationException($"'{occurrence.Appointment.Text}' is not drawn in the {View} view");
        EnsureVisible(box.Bounds);
        UpdateLayout();
        Rect area = Rect.Intersect(ToClient(box.Bounds), Viewport);
        if (area.IsEmpty)
        {
            throw new AutomationException($"'{occurrence.Appointment.Text}' cannot be scrolled into view");
        }

        // Clear of the resize handle at the bottom (or right) edge.
        if (box.Horizontal && area.Width > 16)
        {
            area.Width -= 8;
        }
        else if (!box.Compact && area.Height > 14)
        {
            area.Height -= 7;
        }

        return DrawnControlAutomation.With(PlatformAutomation.ClickAt(this, area, twice, what: occurrence.Appointment.Text),
            ("appointment", occurrence.Appointment.Id), ("start", DrawnControlAutomation.DateText(occurrence.Start)));
    }

    private object AutomationClickSlot(DateTime start, string resource, bool twice)
    {
        UpdateLayout();
        EnsureLayout();
        if (start < RangeStart || start >= RangeEnd)
        {
            throw new AutomationException($"{DrawnControlAutomation.DateText(start)} is not in the visible range ({DrawnControlAutomation.DateText(RangeStart)} to {DrawnControlAutomation.DateText(RangeEnd)}): go_to_date first");
        }

        bool timed = start.TimeOfDay != TimeSpan.Zero || View is SchedulerViewMode.Day or SchedulerViewMode.Week or SchedulerViewMode.WorkWeek or SchedulerViewMode.Timeline;
        DayRegion region = _regions.FirstOrDefault(r => r.Day == start.Date && r.Resource == resource && (timed ? r.Kind is RegionKind.Timed or RegionKind.TimelineLane : r.Kind != RegionKind.Timed))
            ?? _regions.FirstOrDefault(r => r.Day == start.Date && r.Resource == resource)
            ?? throw new AutomationException($"no slot at {DrawnControlAutomation.DateText(start)}{(resource.Length > 0 ? " for " + resource : "")} in the {View} view");
        Rect r = region.Bounds;
        double minutes = (start - region.Day.AddHours(StartHour)).TotalMinutes;
        if (region.Kind is RegionKind.Timed or RegionKind.TimelineLane && (minutes < 0 || minutes >= (EndHour - StartHour) * 60))
        {
            throw new AutomationException($"{start:HH:mm} is outside the hours shown ({StartHour}:00 to {EndHour}:00)");
        }

        Rect slot = region.Kind switch
        {
            RegionKind.Timed => new Rect(r.X, r.Y + (Math.Floor(minutes / SlotMinutes) * SlotHeight), r.Width, SlotHeight),
            RegionKind.TimelineLane => new Rect(r.X + (Math.Floor(minutes / SlotMinutes) * SlotMinutes / ((EndHour - StartHour) * 60) * r.Width), r.Y, SlotMinutes / ((EndHour - StartHour) * 60.0) * r.Width, r.Height),
            // A day cell: its free part at the bottom, below the chips.
            _ => new Rect(r.X, r.Bottom - 12, r.Width, 8),
        };
        EnsureVisible(slot);
        UpdateLayout();
        Rect area = Rect.Intersect(ToClient(slot), Viewport);
        if (area.IsEmpty)
        {
            throw new AutomationException("the slot cannot be scrolled into view");
        }

        // Clear of the appointments drawn over the slot: its left edge (timed columns), as a click on free space.
        if (region.Kind == RegionKind.Timed && area.Width > 12)
        {
            area = new Rect(area.Right - 8, area.Y, 6, area.Height);
        }

        return DrawnControlAutomation.With(PlatformAutomation.ClickAt(this, area, twice, what: DrawnControlAutomation.DateText(start)), ("start", DrawnControlAutomation.DateText(start)));
    }

    private Dictionary<string, object> AutomationClickButton(string action)
    {
        UpdateLayout();
        Rect button = GetButtonBounds(action);
        if (button.IsEmpty)
        {
            throw new AutomationException($"the toolbar has no '{action}' button (is the scheduler shown?)");
        }

        return PlatformAutomation.ClickAt(this, button, what: action);
    }

    private object AutomationChange(SchedulerAppointmentEventArgs occurrence, DateTime start, DateTime end, string resource, bool resize)
    {
        if (!(resize ? AllowResize : AllowMove) || !IsEnabled)
        {
            throw new AutomationException($"the scheduler does not let appointments be {(resize ? "resized (AllowResize" : "moved (AllowMove")} is false, or it is disabled)");
        }

        int before = revision;
        ProcessChange(occurrence, start, end, resource, resize);
        if (before == revision)
        {
            throw new AutomationException($"the {(resize ? "resize" : "move")} was refused (outside the visible range, an all-day appointment off midnight, or a handler cancelled it)");
        }

        return DrawnControlAutomation.Result(("appointment", occurrence.Appointment.Id), ("start", DrawnControlAutomation.DateText(start)), ("end", DrawnControlAutomation.DateText(end)), ("resource", resource));
    }
}
