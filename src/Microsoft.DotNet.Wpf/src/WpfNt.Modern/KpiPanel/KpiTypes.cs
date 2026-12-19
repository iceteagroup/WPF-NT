// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies the semantic theme color used by a KPI card's accent and visual.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="KpiTone.Neutral" />, <see cref="KpiTone.Primary" />, <see cref="KpiTone.Success" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum KpiTone
{

    /// <summary>
    /// A subdued neutral color.
    /// </summary>
    Neutral,

    /// <summary>
    /// The primary accent color.
    /// </summary>
    Primary,

    /// <summary>
    /// A successful or healthy state.
    /// </summary>
    Success,

    /// <summary>
    /// A state requiring attention.
    /// </summary>
    Warning,

    /// <summary>
    /// A critical state.
    /// </summary>
    Danger
}

/// <summary>
/// Specifies the position of a KPI card's colored accent.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="KpiAccentPosition.None" />, <see cref="KpiAccentPosition.Top" />, <see cref="KpiAccentPosition.Left" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum KpiAccentPosition
{

    /// <summary>
    /// Displays the standard border without a colored accent.
    /// </summary>
    None,

    /// <summary>
    /// Displays an accent along the top edge.
    /// </summary>
    Top,

    /// <summary>
    /// Displays an accent along the leading edge, mirrored in right-to-left layout.
    /// </summary>
    Left
}

/// <summary>
/// Specifies the optional compact visual inside a KPI card.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="KpiVisual.None" />, <see cref="KpiVisual.Sparkline" />, <see cref="KpiVisual.ProgressBar" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum KpiVisual
{

    /// <summary>
    /// Displays only the metric text and optional trend.
    /// </summary>
    None,

    /// <summary>
    /// Displays an area sparkline with its newest sample marked.
    /// </summary>
    Sparkline,

    /// <summary>
    /// Displays ProgressValue relative to Maximum as a thin bar.
    /// </summary>
    ProgressBar,

    /// <summary>
    /// Displays ProgressValue relative to Maximum as a compact radial gauge.
    /// </summary>
    Gauge
}
