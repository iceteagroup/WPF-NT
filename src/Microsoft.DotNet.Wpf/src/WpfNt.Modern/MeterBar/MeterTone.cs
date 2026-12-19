// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Identifies a semantic color supplied by the MeterBar theme appearance.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="MeterTone.Neutral" />, <see cref="MeterTone.Primary" />, <see cref="MeterTone.Success" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum MeterTone
{

    /// <summary>
    /// A subdued, neutral tone.
    /// </summary>
    Neutral,

    /// <summary>
    /// The default accent tone.
    /// </summary>
    Primary,

    /// <summary>
    /// A healthy capacity level.
    /// </summary>
    Success,

    /// <summary>
    /// A capacity level requiring attention.
    /// </summary>
    Warning,

    /// <summary>
    /// A critical capacity level.
    /// </summary>
    Danger
}
