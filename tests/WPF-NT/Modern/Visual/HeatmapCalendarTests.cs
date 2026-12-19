// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

public sealed class HeatmapCalendarTests : VisualTest
{
    private static HeatmapCalendar CreateHeatmap()
    {
        var calendar = new HeatmapCalendar();
        calendar.SetDateRange(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30));
        List<object> records = [];
        for (int i = 0; i < 92; i++)
        {
            records.Add(new { Date = new DateTime(2026, 7, 1).AddDays(i), Value = (double)((i * 7) % 23) });
        }

        records.Add(new { Date = new DateTime(2026, 7, 1), Value = 5d });
        calendar.DataSource = records;
        return calendar;
    }

    [Test]
    public void DataAndValidation()
    {
        HeatmapCalendar calendar = CreateHeatmap();
        Equal(new DateTime(2026, 7, 1), calendar.StartDate);
        Equal(5.0, calendar.Values[0]);
        Throws<ArgumentOutOfRangeException>(() => calendar.SetDateRange(new DateTime(2026, 1, 2), new DateTime(2026, 1, 1)));
        Throws<ArgumentException>(() => calendar.Levels = 1);
        Throws<ArgumentException>(() => calendar.CellSize = 100);
        Throws<ArgumentException>(() => calendar.DataSource = new[] { new { Day = DateTime.Today } });
        Equal(5.0, calendar.Values[0]);
        Equal(0, calendar.Level(0, 10));
        Equal(4, calendar.Level(10, 10));
        Equal(1, calendar.Level(0.1, 10));
        Equal("1.5K", HeatmapCalendar.Compact(1500));

        // Observable sources refresh the calendar.
        var live = new ObservableCollection<object> { new { Date = new DateTime(2026, 7, 2), Value = 3d } };
        calendar.DataSource = live;
        Equal(3.0, calendar.Values[1]);
        live.Add(new { Date = new DateTime(2026, 7, 2), Value = 4d });
        Equal(7.0, calendar.Values[1]);
    }

    [Test]
    public void ClickDragAndKeyboard()
    {
        HeatmapCalendar calendar = CreateHeatmap();
        var window = Host(new StackPanel { Children = { calendar } }, 400, 180);
        List<HeatmapCellEventArgs> clicks = [], hovers = [];
        List<HeatmapRangeEventArgs> ranges = [];
        calendar.CellClick += (_, e) => clicks.Add(e);
        calendar.CellHover += (_, e) => hovers.Add(e);
        calendar.RangeSelected += (_, e) => ranges.Add(e);

        // 2026-07-01 is a Wednesday: row 2 of the first column.
        Rect first = calendar.CellBounds(0);
        Near(calendar.GetGeometry().Top + (2 * 15), first.Y, 0.01);
        ClickAt(window, calendar, new Point(first.X + 5, first.Y + 5));
        Equal(1, clicks.Count);
        Equal(new DateTime(2026, 7, 1), clicks[0].Date);
        Equal(5.0, clicks[0].Value);
        True(hovers.Count > 0);
        True(calendar.IsKeyboardFocused);
        Equal(string.Format("{0:d}: {1:N0}", new DateTime(2026, 7, 1), 5d), calendar.ToolTip as string);

        Rect later = calendar.CellBounds(10);
        Point a = PointIn(calendar, new Point(first.X + 5, first.Y + 5)), b = PointIn(calendar, new Point(later.X + 5, later.Y + 5));
        window.MouseDown(a.X, a.Y);
        window.MouseMove(b.X, b.Y);
        window.MouseUp(b.X, b.Y);
        DoEvents();
        Equal(1, ranges.Count);
        Equal(new DateTime(2026, 7, 1), ranges[0].StartDate);
        Equal(new DateTime(2026, 7, 11), ranges[0].EndDate);

        Press(window, Key.Down);
        Equal(11, calendar.ActiveIndex);
        Press(window, Key.Right, KeyModifiers.Shift);
        Equal(18, calendar.ActiveIndex);
        Equal(2, ranges.Count);
        Press(window, Key.Enter);
        Equal(new DateTime(2026, 7, 19), clicks[^1].Date);
    }

    [Test]
    public void Snapshot()
    {
        Snap("HeatmapCalendar", 660, 560, () =>
        {
            // The gallery: July and August with 42 pixel cells.
            var gallery = new HeatmapCalendar { CellSize = 42, CellRadius = 5 };
            gallery.SetDateRange(new DateTime(2026, 7, 1), new DateTime(2026, 8, 31));
            gallery.DataSource = Enumerable.Range(0, 62).Select(i => new { Date = new DateTime(2026, 7, 1).AddDays(i), Value = i % 11 == 0 ? 0d : ((i * 7) + (i % 5)) % 23 }).ToArray();
            HeatmapCalendar primary = CreateHeatmap();
            primary.Tone = MeterTone.Primary;
            primary.CellSize = 10;
            primary.ShowDayLabels = false;
            return Column(12, gallery, primary);
        });
    }
}
