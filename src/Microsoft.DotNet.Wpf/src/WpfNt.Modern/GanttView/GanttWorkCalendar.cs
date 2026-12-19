// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Linq;
using System.ComponentModel;

namespace System.Windows.Controls;
/// <summary>
/// Defines non-working weekdays and holiday dates for scheduling and critical-path duration.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	gantt.WorkCalendar.Holidays = new[] { new DateTime(2026, 12, 25) };
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <term><see cref="Weekends" /></term><description>
/// Gets or sets excluded weekdays. At least one day must remain working.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Holidays" /></term><description>
/// Gets or sets excluded dates; time components are ignored.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
public class GanttWorkCalendar
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets excluded weekdays. At least one day must remain working.
    /// </summary>
    [Category("Data"), Description("Gets or sets excluded weekdays. At least one day must remain working.")]
    public DayOfWeek[] Weekends
    {
        get => (DayOfWeek[])weekends.Clone();
        set { var days = (value ?? Array.Empty<DayOfWeek>()).Distinct().ToArray(); if (days.Length == 7 || days.Any(d => !Enum.IsDefined(d))) throw new ArgumentException("At least one valid working weekday is required."); weekends = days; Changed?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>
    /// Gets or sets excluded dates; time components are ignored.
    /// </summary>
    [Category("Data"), Description("Gets or sets excluded dates; time components are ignored.")]
    public DateTime[] Holidays
    {
        get => (DateTime[])holidays.Clone();
        set { holidays = (value ?? Array.Empty<DateTime>()).Select(d => d.Date).Distinct().ToArray(); Changed?.Invoke(this, EventArgs.Empty); }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Returns whether a date is neither a weekend nor a holiday.
    /// </summary>
    /// <param name="date">The date passed to the operation.</param>
    public bool IsWorkingDay(DateTime date) => !weekends.Contains(date.DayOfWeek) && !holidays.Contains(date.Date);

    /// <summary>
    /// Counts working dates in the half-open interval [start, end).
    /// </summary>
    /// <param name="start">The start passed to the operation.</param>
    /// <param name="end">The end passed to the operation.</param>
    public int WorkingDays(DateTime start, DateTime end)
    {
        int result = 0;
        for (var day = start.Date; day < end.Date; day = day.AddDays(1)) if (IsWorkingDay(day)) result++;
        return result;
    }

    /// <summary>
    /// Returns the first working date on or after the supplied date.
    /// </summary>
    /// <param name="date">The date passed to the operation.</param>
    public DateTime NextWorkingDay(DateTime date) { while (!IsWorkingDay(date)) date = date.AddDays(1); return date.Date; }

    /// <summary>
    /// Advances by working days, skipping weekends and holidays. Zero returns the supplied date.
    /// </summary>
    /// <param name="date">The date passed to the operation.</param>
    /// <param name="days">The days passed to the operation.</param>
    public DateTime AddWorkingDays(DateTime date, int days)
    {
        if (days < 0) throw new ArgumentOutOfRangeException(nameof(days));
        date = date.Date;
        while (days > 0) { if (IsWorkingDay(date)) days--; date = date.AddDays(1); }
        return date;
    }

    #endregion

    #region Implementation

    private DayOfWeek[] weekends = { DayOfWeek.Saturday, DayOfWeek.Sunday };
    private DateTime[] holidays = Array.Empty<DateTime>();

    #endregion

}
