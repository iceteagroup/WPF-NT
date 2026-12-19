// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Configures a chart coordinate axis. Null bounds derive the scale from data.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// chart.YAxis.Min = 0; chart.YAxis.Title = "Revenue";
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <term><see cref="Title" /></term><description>
/// Gets or sets the axis title.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Min" /></term><description>
/// Gets or sets the finite minimum, below Max when both are set.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Max" /></term><description>
/// Gets or sets the finite maximum, above Min when both are set.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
[Description("Configures a chart coordinate axis. Null bounds derive the scale from data.")]
public class ChartAxis : Freezable
{
    /// <summary>Identifies the <see cref="Title"/> dependency property.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(ChartAxis), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="Min"/> dependency property.</summary>
    public static readonly DependencyProperty MinProperty = DependencyProperty.Register(nameof(Min), typeof(double?), typeof(ChartAxis), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Max"/> dependency property.</summary>
    public static readonly DependencyProperty MaxProperty = DependencyProperty.Register(nameof(Max), typeof(double?), typeof(ChartAxis), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Format"/> dependency property.</summary>
    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(nameof(Format), typeof(string), typeof(ChartAxis), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="Gridlines"/> dependency property.</summary>
    public static readonly DependencyProperty GridlinesProperty = DependencyProperty.Register(nameof(Gridlines), typeof(bool), typeof(ChartAxis), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="LabelRotation"/> dependency property.</summary>
    public static readonly DependencyProperty LabelRotationProperty = DependencyProperty.Register(nameof(LabelRotation), typeof(int), typeof(ChartAxis), new PropertyMetadata((int)0));


    #region Properties

    /// <summary>
    /// Gets or sets the axis title.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the axis title.")]
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set { value ??= ""; SetValue(TitleProperty, value); }
    }

    /// <summary>
    /// Gets or sets the finite minimum, below Max when both are set.
    /// </summary>
    [Category("Data"), Description("Gets or sets the finite minimum, below Max when both are set.")]
    public double? Min
    {
        get => (double?)GetValue(MinProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); if (value.HasValue && Max.HasValue && value >= Max) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(MinProperty, value); }
    }

    /// <summary>
    /// Gets or sets the finite maximum, above Min when both are set.
    /// </summary>
    [Category("Data"), Description("Gets or sets the finite maximum, above Min when both are set.")]
    public double? Max
    {
        get => (double?)GetValue(MaxProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); if (value.HasValue && Min.HasValue && value <= Min) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(MaxProperty, value); }
    }

    /// <summary>
    /// Gets or sets the .NET numeric format used for axis ticks.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the .NET numeric format used for axis ticks.")]
    public string Format
    {
        get => (string)GetValue(FormatProperty);
        set { value ??= ""; _ = 0d.ToString(value); SetValue(FormatProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether reference gridlines are visible.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether reference gridlines are visible.")]
    public bool Gridlines
    {
        get => (bool)GetValue(GridlinesProperty);
        set { SetValue(GridlinesProperty, value); }
    }

    /// <summary>
    /// Gets or sets the tick label angle between -90 and 90 degrees.
    /// </summary>
    [DefaultValue(0), Category("Data"), Description("Gets or sets the tick label angle between -90 and 90 degrees.")]
    public int LabelRotation
    {
        get => (int)GetValue(LabelRotationProperty);
        set { if (value < -90 || value > 90) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(LabelRotationProperty, value); }
    }

    #endregion

    #region Implementation



    /// <summary>Occurs when the model changes (a property, or a point of the series).</summary>
    internal event EventHandler ModelChanged;

    /// <summary>Raises <see cref="ModelChanged"/>.</summary>
    internal void RaiseModelChanged() => ModelChanged?.Invoke(this, EventArgs.Empty);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        RaiseModelChanged();
    }

    protected override Freezable CreateInstanceCore() => new ChartAxis();

    #endregion

}
