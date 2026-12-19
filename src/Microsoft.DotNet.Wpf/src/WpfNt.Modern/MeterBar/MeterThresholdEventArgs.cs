// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Describes one absolute threshold boundary crossed because MeterBar.Value changed.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// var meter = new MeterBar();
/// meter.Thresholds.Add(new MeterThreshold(75, MeterTone.Warning));
/// meter.ThresholdCrossed += (sender, e) =>
///  MessageBox.Show($"Boundary {e.From}: {e.OldValue} to {e.NewValue}; upward: {e.IsIncreasing}");
/// meter.Value = 80;
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="From" />, <see cref="Tone" />, <see cref="OldValue" /> to access the event data.
/// </para>
/// </remarks>
public class MeterThresholdEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes immutable information about a threshold crossing.
    /// </summary>
    /// <param name="from">Absolute boundary that was crossed.</param>
    /// <param name="tone">Tone associated with that boundary at the time of crossing.</param>
    /// <param name="oldValue">Usage before the change, in the meter's units.</param>
    /// <param name="newValue">Usage after the change, in the meter's units.</param>
    public MeterThresholdEventArgs(double from, MeterTone tone, double oldValue, double newValue)
    {
        From = from;
        Tone = tone;
        OldValue = oldValue;
        NewValue = newValue;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the absolute boundary crossed, in the meter's units.
    /// </summary>
    public double From { get; }

    /// <summary>
    /// Gets the boundary's tone, which is not necessarily the final active tone.
    /// </summary>
    public MeterTone Tone { get; }

    /// <summary>
    /// Gets usage before the change.
    /// </summary>
    public double OldValue { get; }

    /// <summary>
    /// Gets usage after the change.
    /// </summary>
    public double NewValue { get; }

    /// <summary>
    /// Gets whether usage crossed upward into the threshold.
    /// </summary>
    public bool IsIncreasing => NewValue > OldValue;

    #endregion

}
