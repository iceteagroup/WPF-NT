// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;
/// <summary>
/// Specifies the scheduler calendar layout.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SchedulerViewMode.Day" />, <see cref="SchedulerViewMode.Week" />, <see cref="SchedulerViewMode.WorkWeek" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SchedulerViewMode
{
    /// <summary>
    /// Displays day appointments.
    /// </summary>
    Day,

    /// <summary>
    /// Displays week appointments.
    /// </summary>
    Week,

    /// <summary>
    /// Displays workweek appointments.
    /// </summary>
    WorkWeek,

    /// <summary>
    /// Displays month appointments.
    /// </summary>
    Month,

    /// <summary>
    /// Displays agenda appointments.
    /// </summary>
    Agenda,

    /// <summary>
    /// Displays timeline appointments.
    /// </summary>
    Timeline
}

/// <summary>
/// Specifies the interval unit for repeating appointments.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SchedulerRecurrenceFrequency.Daily" />, <see cref="SchedulerRecurrenceFrequency.Weekly" />, <see cref="SchedulerRecurrenceFrequency.Monthly" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SchedulerRecurrenceFrequency
{
    /// <summary>
    /// Repeats every specified number of daily intervals.
    /// </summary>
    Daily,

    /// <summary>
    /// Repeats every specified number of weekly intervals.
    /// </summary>
    Weekly,

    /// <summary>
    /// Repeats every specified number of monthly intervals.
    /// </summary>
    Monthly,

    /// <summary>
    /// Repeats every specified number of yearly intervals.
    /// </summary>
    Yearly
}
