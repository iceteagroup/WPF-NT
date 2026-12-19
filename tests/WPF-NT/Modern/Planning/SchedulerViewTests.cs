// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests.Planning;

/// <summary>SchedulerView: occurrences, drag to move/resize/create, toolbar and keyboard, views, snapshots.</summary>
public sealed class SchedulerViewTests : ModernTest
{
    private const int VK_PRIOR = 0x21, VK_NEXT = 0x22;
    private static readonly DateTime s_monday = new(2026, 3, 2);

    private static SchedulerView CreateScheduler()
    {
        SchedulerView scheduler = new() { Date = s_monday.AddDays(2), ShowCurrentTime = false, StartHour = 8, EndHour = 18 };
        scheduler.Resources.Add(new SchedulerResource { Id = "a", Text = "Room A" });
        scheduler.Resources.Add(new SchedulerResource { Id = "b", Text = "Design studio", Tone = MeterTone.Success });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "planning", Text = "Planning", Start = s_monday.AddHours(9), End = s_monday.AddHours(10.5), ResourceId = "a", Recurrence = new SchedulerRecurrence { Frequency = SchedulerRecurrenceFrequency.Daily, Count = 5 } });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "review", Text = "Design review", Start = s_monday.AddDays(1).AddHours(14), End = s_monday.AddDays(1).AddHours(15), Tone = MeterTone.Success, ResourceId = "b" });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "standup", Text = "Stand-up", Start = s_monday.AddDays(2).AddHours(9.5), End = s_monday.AddDays(2).AddHours(10), Tone = MeterTone.Warning });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "offsite", Text = "Offsite", Start = s_monday.AddDays(3), End = s_monday.AddDays(4), AllDay = true, Tone = MeterTone.Danger });
        return scheduler;
    }

    /// <summary>The gallery week (wisej gallery.js): two daily appointments in two rooms.</summary>
    private static SchedulerView CreateGalleryScheduler()
    {
        DateTime anchor = new(2026, 11, 14);
        DateTime monday = new(2026, 11, 9);
        SchedulerView scheduler = new() { Date = anchor, ShowCurrentTime = false };
        scheduler.Resources.Add(new SchedulerResource { Id = "room-a", Text = "Room A" });
        scheduler.Resources.Add(new SchedulerResource { Id = "room-b", Text = "Design studio" });
        var daily = new SchedulerRecurrence { Frequency = SchedulerRecurrenceFrequency.Daily };
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "planning", Text = "Planning", Start = monday.AddHours(9), End = monday.AddHours(10.5), ResourceId = "room-a", Recurrence = daily });
        scheduler.Appointments.Add(new SchedulerAppointment { Id = "review", Text = "Design review", Start = monday.AddHours(14), End = monday.AddHours(15), ResourceId = "room-b", Tone = MeterTone.Success, Recurrence = new SchedulerRecurrence { Frequency = SchedulerRecurrenceFrequency.Daily } });
        return scheduler;
    }

    /// <summary>Waits for the first frame (the harness's DoEvents can return before a heavy first frame is presented).</summary>
    internal static void Settle(HeadlessWindow window, FrameworkElement content)
    {
        for (int i = 0; i < 40 && window.FrameCount == 0; i++)
        {
            Wait(25);
        }
    }

    /// <summary>
    /// Snapshots after the window presented a frame of the current state (the harness's DoEvents can return before
    /// WPF NT presents the frame of the latest change).
    /// </summary>
    internal static void SnapshotFresh(HeadlessWindow window, UIElement element, string name)
    {
        int frames = window.FrameCount;
        element.InvalidateVisual();
        for (int i = 0; i < 40 && window.FrameCount == frames; i++)
        {
            Wait(25);
        }

        Snapshot(window, "Planning", name);
    }

    private static Point Local(SchedulerView s, Rect r, double dx, double dy) => PointIn(s, new Point(r.X + dx, r.Y + dy));

    private static Point Slot(SchedulerView s, DateTime start, string resource = "") => PointIn(s, s.GetSlotPoint(start, resource).Value);

    [Test]
    public void Defaults_Validation_AndOccurrences()
    {
        var scheduler = new SchedulerView();
        Equal(SchedulerViewMode.Week, scheduler.View);
        Equal(DateTime.Today, scheduler.Date);
        Equal(8, scheduler.StartHour);
        Equal(18, scheduler.EndHour);
        Equal(30, scheduler.SlotDuration);
        Throws<ArgumentException>(() => scheduler.SlotDuration = 7);
        Throws<ArgumentOutOfRangeException>(() => scheduler.StartHour = 18);
        Throws<ArgumentOutOfRangeException>(() => scheduler.EndHour = 8);
        Throws<ArgumentException>(() => scheduler.View = (SchedulerViewMode)42);

        scheduler = CreateScheduler();
        int ranges = 0, views = 0;
        scheduler.RangeChanged += (s, e) => ranges++;
        scheduler.ViewChanged += (s, e) => views++;
        Equal(s_monday, scheduler.RangeStart);
        Equal(5 + 1 + 1 + 1, scheduler.GetOccurrences().Count);
        scheduler.View = SchedulerViewMode.Day;
        Equal(2, scheduler.GetOccurrences().Count);
        scheduler.Navigate(1);
        Equal(s_monday.AddDays(3), scheduler.Date);
        Equal(1, views);
        Equal(2, ranges);
    }

    [Test]
    public void DragAppointment_MovesIt_AndResizeExtendsIt()
    {
        SchedulerView scheduler = CreateScheduler();
        HeadlessWindow window = Host(scheduler, 1000, 640);
        SchedulerAppointment review = scheduler.Appointments[1];
        List<string> log = new();
        scheduler.AppointmentMoving += (s, e) => log.Add($"moving {e.Start:ddd HH:mm}-{e.End:HH:mm}");
        scheduler.AppointmentMoved += (s, e) => log.Add("moved");
        Rect box = scheduler.GetAppointmentBounds(review);
        Point from = Local(scheduler, box, 20, 8);
        Point target = Slot(scheduler, s_monday.AddDays(3).AddHours(15));
        window.MouseMove(from.X, from.Y);
        window.MouseDown(from.X, from.Y);
        window.MouseMove(from.X + 10, from.Y + 12);
        window.MouseMove(target.X, target.Y - 4);
        DoEvents();
        True(scheduler.IsMouseCaptured);
        SnapshotFresh(window, scheduler, "SchedulerView.dragging");
        window.MouseUp(target.X, target.Y - 4);
        DoEvents();
        Equal("moving Thu 15:00-16:00|moved", string.Join("|", log));
        Equal(s_monday.AddDays(3).AddHours(15), review.Start);

        // Resize from the bottom edge by one hour.
        int resized = 0;
        scheduler.AppointmentResized += (s, e) => resized++;
        box = scheduler.GetAppointmentBounds(review);
        Point edge = Local(scheduler, box, 20, box.Height - 3);
        window.Drag(edge.X, edge.Y, edge.X, edge.Y + 48, 4);
        DoEvents();
        Equal(1, resized);
        Equal(s_monday.AddDays(3).AddHours(17), review.End);

        // A recurring occurrence moved detaches into a new appointment.
        int count = scheduler.Appointments.Count;
        box = scheduler.GetAppointmentBounds(scheduler.Appointments[0]);
        Point p = Local(scheduler, box, 20, 8);
        window.Drag(p.X, p.Y, p.X, p.Y + 56, 4);
        DoEvents();
        Equal(count + 1, scheduler.Appointments.Count);
    }

    [Test]
    public void DragEmptySlots_CreatesAppointment_AndCancelRejects()
    {
        SchedulerView scheduler = CreateScheduler();
        HeadlessWindow window = Host(scheduler, 1000, 640);
        SchedulerAppointment created = null;
        scheduler.AppointmentCreating += (s, e) => created = e.Appointment;
        Point from = Slot(scheduler, s_monday.AddDays(4).AddHours(11));
        Point to = Slot(scheduler, s_monday.AddDays(4).AddHours(12.5));
        window.MouseMove(from.X, from.Y);
        window.MouseDown(from.X, from.Y);
        window.MouseMove(from.X, from.Y + 10);
        window.MouseMove(to.X, to.Y);
        DoEvents();
        SnapshotFresh(window, scheduler, "SchedulerView.creating");
        window.MouseUp(to.X, to.Y);
        DoEvents();
        True(created is not null);
        Equal(s_monday.AddDays(4).AddHours(11), created.Start);
        Equal(s_monday.AddDays(4).AddHours(13), created.End);
        True(scheduler.Appointments.Contains(created));

        scheduler.AppointmentCreating += (s, e) => e.Cancel = true;
        int count = scheduler.Appointments.Count;
        window.Drag(from.X, from.Y, from.X, from.Y + 30, 3);
        DoEvents();
        Equal(count, scheduler.Appointments.Count);
    }

    [Test]
    public void ToolbarNavigation_ClicksAndKeyboard()
    {
        SchedulerView scheduler = CreateScheduler();
        HeadlessWindow window = Host(scheduler, 1000, 640);
        List<string> log = new();
        scheduler.AppointmentClick += (s, e) => log.Add("click " + e.Appointment.Text);
        scheduler.AppointmentDoubleClick += (s, e) => log.Add("double " + e.Appointment.Text);
        scheduler.SlotDoubleClick += (s, e) => log.Add($"slot {e.Start:ddd HH:mm}");
        Point box = Local(scheduler, scheduler.GetAppointmentBounds(scheduler.Appointments[2]), 10, 5);
        window.Click(box.X, box.Y);
        window.DoubleClick(box.X, box.Y);
        Point slot = Slot(scheduler, s_monday.AddHours(16));
        window.DoubleClick(slot.X, slot.Y);
        DoEvents();
        Equal("click Stand-up|double Stand-up|slot Mon 16:00", string.Join("|", log.Distinct()));

        // Keyboard: Down then Enter on the focused slot.
        log.Clear();
        window.Key(OrgChartTests.VK_DOWN);
        window.Key(OrgChartTests.VK_RETURN);
        Equal("slot Mon 16:30", string.Join("|", log));

        // Navigation: next week (Page Down), the toolbar's next and Month buttons.
        DateTime date = scheduler.Date;
        window.Key(VK_NEXT);
        Equal(date.AddDays(7), scheduler.Date);
        Point next = Local(scheduler, scheduler.GetButtonBounds("next"), 8, 8);
        window.Click(next.X, next.Y);
        DoEvents();
        Equal(date.AddDays(14), scheduler.Date);
        Point month = Local(scheduler, scheduler.GetButtonBounds("Month"), 8, 8);
        window.Click(month.X, month.Y);
        DoEvents();
        Equal(SchedulerViewMode.Month, scheduler.View);
        Equal(42, (scheduler.RangeEnd - scheduler.RangeStart).Days);
    }

    [Test]
    public void ManyAppointments_RenderFast()
    {
        SchedulerView scheduler = new() { Date = s_monday, ShowCurrentTime = false, StartHour = 0, EndHour = 24 };
        for (int i = 0; i < 1500; i++)
        {
            DateTime start = s_monday.AddDays(i % 7).AddMinutes(30 * (i % 46));
            scheduler.Appointments.Add(new SchedulerAppointment { Id = "a" + i, Text = "Item " + i, Start = start, End = start.AddMinutes(60), Tone = (MeterTone)(i % 5) });
        }

        var watch = Stopwatch.StartNew();
        HeadlessWindow window = Host(scheduler, 1000, 600);
        long first = watch.ElapsedMilliseconds;
        watch.Restart();
        for (int i = 0; i < 10; i++)
        {
            window.Wheel(500, 300, -3);
            DoEvents();
        }

        True(first < Budget(6000), $"first render {first}ms");
        True(watch.ElapsedMilliseconds < Budget(6000), $"scrolling {watch.ElapsedMilliseconds}ms");
    }

    [Test]
    public void Snapshots()
    {
        // The gallery runs in en-US (month names, 12-hour times).
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US");
        try
        {
            SnapshotThemes("Planning", "SchedulerView", 1280, 818, CreateGalleryScheduler, interact: Settle);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }

        foreach (SchedulerViewMode mode in new[] { SchedulerViewMode.Month, SchedulerViewMode.Agenda, SchedulerViewMode.Timeline, SchedulerViewMode.Day })
        {
            SnapshotThemes("Planning", "SchedulerView." + mode, 1000, 600, () =>
            {
                SchedulerView scheduler = CreateScheduler();
                scheduler.View = mode;
                return scheduler;
            }, interact: Settle);
        }
    }
}
