// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>The mouse capture of a <see cref="Calendar"/> that stands in a window.</summary>
public sealed class CalendarCaptureTests : ModernTest
{
    [Test]
    public void AClickAfterASelection_ReachesItsTarget()
    {
        foreach (CalendarSelectionMode mode in new[] { CalendarSelectionMode.SingleDate, CalendarSelectionMode.SingleRange, CalendarSelectionMode.MultipleRange, CalendarSelectionMode.None })
        {
            int clicks = 0;
            var calendar = new Calendar { DisplayDate = new DateTime(2026, 8, 1), SelectionMode = mode };
            var button = new Button { Content = "Click", Height = 40 };
            button.Click += (_, _) => clicks++;
            HeadlessWindow window = Host(new StackPanel { Children = { calendar, button } }, 300, 300);
            Point day = CenterOf(calendar.FindDayButtonFromDay(new DateTime(2026, 8, 12)));
            window.MouseMove(day.X, day.Y);
            window.Click(day.X, day.Y);
            DoEvents();
            True(Mouse.Captured is null, $"{mode}: the mouse is still captured by {Mouse.Captured}");
            if (mode != CalendarSelectionMode.None)
            {
                Equal(new DateTime(2026, 8, 12), calendar.SelectedDate);
            }

            Point p = CenterOf(button);
            window.MouseMove(p.X, p.Y);
            window.Click(p.X, p.Y);
            DoEvents();
            Equal(1, clicks);
        }
    }

    /// <summary>A <see cref="CalendarItem"/> without a <see cref="Calendar"/> (a template on its own) takes clicks without an exception.</summary>
    [Test]
    public void ACalendarItemAlone_TakesClicks()
    {
        var item = new System.Windows.Controls.Primitives.CalendarItem();
        HeadlessWindow window = Host(new Grid { Children = { item } }, 300, 300);
        for (int x = 10; x < 300; x += 24)
        {
            for (int y = 10; y < 300; y += 24)
            {
                window.MouseMove(x, y);
                window.Click(x, y);
            }
        }

        DoEvents();
        True(Mouse.Captured is null, $"the mouse is still captured by {Mouse.Captured}");
    }
}
