// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Selects the geometry used by an individual series.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartType.Line" />, <see cref="ChartType.Area" />, <see cref="ChartType.Column" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartType
{

    /// <summary>
    /// Uses Line presentation.
    /// </summary>
    Line,

    /// <summary>
    /// Uses Area presentation.
    /// </summary>
    Area,

    /// <summary>
    /// Uses Column presentation.
    /// </summary>
    Column,

    /// <summary>
    /// Uses Bar presentation.
    /// </summary>
    Bar,

    /// <summary>
    /// Uses StackedColumn presentation.
    /// </summary>
    StackedColumn,

    /// <summary>
    /// Uses Stacked100 presentation.
    /// </summary>
    Stacked100,

    /// <summary>
    /// Uses Pie presentation.
    /// </summary>
    Pie,

    /// <summary>
    /// Uses Donut presentation.
    /// </summary>
    Donut,

    /// <summary>
    /// Uses Scatter presentation.
    /// </summary>
    Scatter,

    /// <summary>
    /// Uses Bubble presentation.
    /// </summary>
    Bubble,

    /// <summary>
    /// Uses Radar presentation.
    /// </summary>
    Radar,

    /// <summary>
    /// Uses PolarArea presentation.
    /// </summary>
    PolarArea,

    /// <summary>
    /// Uses Waterfall presentation.
    /// </summary>
    Waterfall,

    /// <summary>
    /// Uses Funnel presentation.
    /// </summary>
    Funnel,

    /// <summary>
    /// Uses Candlestick presentation.
    /// </summary>
    Candlestick,

    /// <summary>
    /// Uses RangeArea presentation.
    /// </summary>
    RangeArea,

    /// <summary>
    /// Uses Treemap presentation.
    /// </summary>
    Treemap,

    /// <summary>
    /// Uses Heatmap presentation.
    /// </summary>
    Heatmap,

}

/// <summary>
/// Selects a semantic theme color.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartTone.Primary" />, <see cref="ChartTone.Success" />, <see cref="ChartTone.Warning" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartTone
{

    /// <summary>
    /// Uses Primary presentation.
    /// </summary>
    Primary,

    /// <summary>
    /// Uses Success presentation.
    /// </summary>
    Success,

    /// <summary>
    /// Uses Warning presentation.
    /// </summary>
    Warning,

    /// <summary>
    /// Uses Danger presentation.
    /// </summary>
    Danger,

    /// <summary>
    /// Uses Neutral presentation.
    /// </summary>
    Neutral,

}

/// <summary>
/// Positions the interactive chart legend.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartLegend.Top" />, <see cref="ChartLegend.Right" />, <see cref="ChartLegend.Bottom" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartLegend
{

    /// <summary>
    /// Uses Top presentation.
    /// </summary>
    Top,

    /// <summary>
    /// Uses Right presentation.
    /// </summary>
    Right,

    /// <summary>
    /// Uses Bottom presentation.
    /// </summary>
    Bottom,

    /// <summary>
    /// Uses Hidden presentation.
    /// </summary>
    Hidden,

}

/// <summary>
/// Controls whether tooltip content shows one point or all aligned series.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartTooltip.Single" />, <see cref="ChartTooltip.Shared" />, <see cref="ChartTooltip.None" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartTooltip
{

    /// <summary>
    /// Uses Single presentation.
    /// </summary>
    Single,

    /// <summary>
    /// Uses Shared presentation.
    /// </summary>
    Shared,

    /// <summary>
    /// Uses None presentation.
    /// </summary>
    None,

}

/// <summary>
/// Selects the axes affected by rectangle zoom.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartZoomMode.Off" />, <see cref="ChartZoomMode.X" />, <see cref="ChartZoomMode.Y" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartZoomMode
{

    /// <summary>
    /// Uses Off presentation.
    /// </summary>
    Off,

    /// <summary>
    /// Uses X presentation.
    /// </summary>
    X,

    /// <summary>
    /// Uses Y presentation.
    /// </summary>
    Y,

    /// <summary>
    /// Uses Both presentation.
    /// </summary>
    Both,

}

/// <summary>
/// Controls point markers on line and area charts.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartMarkers.Auto" />, <see cref="ChartMarkers.Always" />, <see cref="ChartMarkers.None" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartMarkers
{

    /// <summary>
    /// Uses Auto presentation.
    /// </summary>
    Auto,

    /// <summary>
    /// Uses Always presentation.
    /// </summary>
    Always,

    /// <summary>
    /// Uses None presentation.
    /// </summary>
    None,

}

/// <summary>
/// Selects circular or polygonal radar grid rings.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartGridShape.Polygon" />, <see cref="ChartGridShape.Circle" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartGridShape
{

    /// <summary>
    /// Uses Polygon presentation.
    /// </summary>
    Polygon,

    /// <summary>
    /// Uses Circle presentation.
    /// </summary>
    Circle,

}

/// <summary>
/// Selects the coordinate system for a reference line or band.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartAnnotationAxis.X" />, <see cref="ChartAnnotationAxis.Y" />, <see cref="ChartAnnotationAxis.Y2" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartAnnotationAxis
{

    /// <summary>
    /// Uses X presentation.
    /// </summary>
    X,

    /// <summary>
    /// Uses Y presentation.
    /// </summary>
    Y,

    /// <summary>
    /// Uses Y2 presentation.
    /// </summary>
    Y2,

}

/// <summary>
/// Selects an exported image format.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartImageFormat.Svg" />, <see cref="ChartImageFormat.Png" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartImageFormat
{

    /// <summary>
    /// Uses Svg presentation.
    /// </summary>
    Svg,

    /// <summary>
    /// Uses Png presentation.
    /// </summary>
    Png,

}
/// <summary>
/// Selects the stroke pattern for line, area and radar outlines.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="ChartLineStyle.Solid" />, <see cref="ChartLineStyle.Dashed" />, <see cref="ChartLineStyle.Dotted" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum ChartLineStyle
{

    /// <summary>
    /// Draws a continuous stroke.
    /// </summary>
    Solid,

    /// <summary>
    /// Draws separated dashes.
    /// </summary>
    Dashed,

    /// <summary>
    /// Draws separated dots.
    /// </summary>
    Dotted
}
