// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies the semantic theme color of a Sparkline.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SparklineTone.Neutral" />, <see cref="SparklineTone.Primary" />, <see cref="SparklineTone.Success" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SparklineTone
{

    /// <summary>
    /// A subdued, neutral color.
    /// </summary>
    Neutral,

    /// <summary>
    /// The primary accent color.
    /// </summary>
    Primary,

    /// <summary>
    /// A positive or healthy condition.
    /// </summary>
    Success,

    /// <summary>
    /// A condition requiring attention.
    /// </summary>
    Warning,

    /// <summary>
    /// A critical condition.
    /// </summary>
    Danger
}
