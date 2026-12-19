// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Identifies the server-side series and sample selected by a chart interaction.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// chart.PointClick += (sender, e) => Console.WriteLine(e.Point.Category);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Series" />, <see cref="SeriesIndex" />, <see cref="PointIndex" /> to access the event data.
/// </para>
/// </remarks>
public class SeriesPointEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates an immutable interaction snapshot.
    /// </summary>
    /// <param name="series">Selected series.</param>
    /// <param name="seriesIndex">Series position.</param>
    /// <param name="pointIndex">Sample position, or -1 for a legend item.</param>
    /// <param name="point">Sample, or null for a legend item.</param>
    public SeriesPointEventArgs(ChartSeries series, int seriesIndex, int pointIndex, ChartPoint point)
    {
        Series = series; SeriesIndex = seriesIndex; PointIndex = pointIndex; Point = point;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the selected series.
    /// </summary>
    public ChartSeries Series { get; }

    /// <summary>
    /// Gets the series position.
    /// </summary>
    public int SeriesIndex { get; }

    /// <summary>
    /// Gets the sample position, or -1 for a legend item.
    /// </summary>
    public int PointIndex { get; }

    /// <summary>
    /// Gets the sampled value and source record in Tag, or null for a legend item.
    /// </summary>
    public ChartPoint Point { get; }

    #endregion

}

/// <summary>
/// Allows the server to replace or hide a point tooltip. The initial tooltip is displayed locally.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// chart.TooltipShowing += (sender, e) => e.Text = e.Point.Category + ": " + e.Point.Value;
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="SeriesPointEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Text" />, <see cref="Cancel" /> to access the event data.
/// </para>
/// </remarks>
public class ChartTooltipEventArgs : SeriesPointEventArgs
{

    #region Constructors

    /// <summary>
    /// Creates tooltip details from a point event.
    /// </summary>
    /// <param name="point">Current server-side sample.</param>
    public ChartTooltipEventArgs(SeriesPointEventArgs point) : base(point.Series, point.SeriesIndex, point.PointIndex, point.Point) { }

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets plain replacement text. Null keeps the local tooltip.
    /// </summary>
    public string Text { get; set; }

    /// <summary>
    /// Gets or sets whether the tooltip is hidden.
    /// </summary>
    public bool Cancel { get; set; }

    #endregion

}

/// <summary>
/// Reports the numeric viewport after drag zoom. Null bounds indicate the configured automatic viewport.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// chart.ZoomChanged += (sender, e) => Console.WriteLine(e.XMin);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="XMin" />, <see cref="XMax" />, <see cref="YMin" /> to access the event data.
/// </para>
/// </remarks>
public class ChartZoomEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates a viewport snapshot.
    /// </summary>
    /// <param name="xMin">X minimum.</param>
    /// <param name="xMax">X maximum.</param>
    /// <param name="yMin">Primary Y minimum.</param>
    /// <param name="yMax">Primary Y maximum.</param>
    public ChartZoomEventArgs(double? xMin, double? xMax, double? yMin, double? yMax)
    {
        XMin = xMin; XMax = xMax; YMin = yMin; YMax = yMax;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the X minimum.
    /// </summary>
    public double? XMin { get; }

    /// <summary>
    /// Gets the X maximum.
    /// </summary>
    public double? XMax { get; }

    /// <summary>
    /// Gets the primary Y minimum.
    /// </summary>
    public double? YMin { get; }

    /// <summary>
    /// Gets the primary Y maximum.
    /// </summary>
    public double? YMax { get; }

    #endregion

}
