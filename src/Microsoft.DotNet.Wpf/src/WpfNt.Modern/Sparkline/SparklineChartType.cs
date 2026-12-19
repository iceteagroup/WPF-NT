// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies how a Sparkline draws its samples.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="SparklineChartType.Line" />, <see cref="SparklineChartType.Area" />, <see cref="SparklineChartType.Bar" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum SparklineChartType
{

    /// <summary>
    /// Connects samples with a line.
    /// </summary>
    Line,

    /// <summary>
    /// Fills the area between the line and the zero baseline.
    /// </summary>
    Area,

    /// <summary>
    /// Draws a bar from zero for each sample.
    /// </summary>
    Bar
}
