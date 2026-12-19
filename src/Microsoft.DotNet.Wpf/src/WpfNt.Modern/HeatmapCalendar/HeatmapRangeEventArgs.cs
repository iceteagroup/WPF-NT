// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Provides an inclusive, chronologically ordered date selection.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// calendar.RangeSelected += (sender, e) => MessageBox.Show(e.StartDate.ToShortDateString());
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="StartDate" />, <see cref="EndDate" /> to access the event data.
/// </para>
/// </remarks>
public class HeatmapRangeEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes the event snapshot.
    /// </summary>
    /// <param name="startDate">First date in the selection.</param>
    /// <param name="endDate">Last date in the selection.</param>
    public HeatmapRangeEventArgs(DateTime startDate, DateTime endDate)
    {
        StartDate = startDate.Date;
        EndDate = endDate.Date;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the first date in the selection.
    /// </summary>
    public DateTime StartDate { get; }

    /// <summary>
    /// Gets the last date in the selection.
    /// </summary>
    public DateTime EndDate { get; }

    #endregion

}
