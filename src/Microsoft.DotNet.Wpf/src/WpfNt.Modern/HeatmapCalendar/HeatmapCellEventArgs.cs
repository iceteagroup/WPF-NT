// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Provides the date and authoritative summed value of a calendar cell.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// calendar.CellClick += (sender, e) => MessageBox.Show(e.Date.ToShortDateString());
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Date" />, <see cref="Value" /> to access the event data.
/// </para>
/// </remarks>
public class HeatmapCellEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes the event snapshot.
    /// </summary>
    /// <param name="date">Calendar date without a time component.</param>
    /// <param name="value">Summed value for the day.</param>
    public HeatmapCellEventArgs(DateTime date, double value)
    {
        Date = date.Date;
        Value = value;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the calendar date without a time component.
    /// </summary>
    public DateTime Date { get; }

    /// <summary>
    /// Gets the summed value for the day.
    /// </summary>
    public double Value { get; }

    #endregion

}
