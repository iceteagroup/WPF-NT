// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Provides a snapshot of the sample under the pointer.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// var chart = new Sparkline { Values = new double[] { 10, 20, 15 } };
/// chart.PointHover += (sender, e) => MessageBox.Show($"Sample {e.Index}: {e.Value}");
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Index" />, <see cref="Value" /> to access the event data.
/// </para>
/// </remarks>
public sealed class SparklinePointEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes point event data.
    /// </summary>
    /// <param name="index">Zero-based index in the current rolling window.</param>
    /// <param name="value">Absolute sample value.</param>
    public SparklinePointEventArgs(int index, double value)
    {
        Index = index;
        Value = value;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the zero-based index in the displayed rolling window.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// Gets the server-side sample value at the time the event is accepted.
    /// </summary>
    public double Value { get; }

    #endregion

}
