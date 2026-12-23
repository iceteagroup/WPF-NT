// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>Bindings of a <see cref="Calendar"/>'s dates.</summary>
public sealed class CalendarBindingTests : ModernTest
{
    private sealed class Model : DependencyObject
    {
        public static readonly DependencyProperty DateProperty = DependencyProperty.Register("Date", typeof(DateTime), typeof(Model), new PropertyMetadata(new DateTime(2026, 5, 5)));
    }

    [Test]
    public void OneWayBindingOfDisplayDate_SurvivesASelection()
    {
        var model = new Model();
        var calendar = new Calendar();
        calendar.SetBinding(Calendar.SelectedDateProperty, new Binding("Date") { Source = model, Mode = BindingMode.TwoWay });
        calendar.SetBinding(Calendar.DisplayDateProperty, new Binding("Date") { Source = model, Mode = BindingMode.OneWay });
        HeadlessWindow window = Host(calendar, 300, 300);
        void Click(DateTime date, CalendarMode mode)
        {
            Equal(mode, calendar.DisplayMode);
            Button button = mode == CalendarMode.Month ? calendar.FindDayButtonFromDay(date) : calendar.MonthControl.GetCalendarButton(date, mode);
            Point p = CenterOf(button);
            window.MouseMove(p.X, p.Y);
            window.Click(p.X, p.Y);
            DoEvents();
        }

        calendar.DisplayMode = CalendarMode.Decade;
        DoEvents();
        Click(new DateTime(2024, 1, 1), CalendarMode.Decade);
        Click(new DateTime(2024, 3, 1), CalendarMode.Year);
        Click(new DateTime(2024, 3, 19), CalendarMode.Month);
        Equal(new DateTime(2024, 3, 19), (DateTime)model.GetValue(Model.DateProperty));
        True(BindingOperations.GetBindingExpression(calendar, Calendar.DisplayDateProperty) is not null, "the binding of DisplayDate is gone");

        var today = new DateTime(2026, 12, 23);
        model.SetValue(Model.DateProperty, today);
        DoEvents();
        Equal(today, calendar.SelectedDate);
        Equal(today, calendar.DisplayDate);
    }
}
