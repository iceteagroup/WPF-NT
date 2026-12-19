// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System.ComponentModel;

namespace System.Windows.Controls;
/// <summary>
/// Specifies the major timeline scale.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="GanttTimeScale.Days" />, <see cref="GanttTimeScale.Weeks" />, <see cref="GanttTimeScale.Months" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum GanttTimeScale
{
    /// <summary>
    /// Individual calendar days.
    /// </summary>
    Days,

    /// <summary>
    /// ISO week numbers, beginning Monday.
    /// </summary>
    Weeks,

    /// <summary>
    /// Calendar months.
    /// </summary>
    Months,

}
