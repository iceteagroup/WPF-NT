// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Adds a reference line or bounded band to a chart axis.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// chart.Annotations.Add(new ChartAnnotation { Value = 80, Text = "SLA", Tone = ChartTone.Danger });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <term><see cref="Axis" /></term><description>
/// Gets or sets the coordinate axis.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Value" /></term><description>
/// Gets or sets the line coordinate or band starting coordinate.
/// </description>
/// </item>
/// <item>
/// <term><see cref="EndValue" /></term><description>
/// Gets or sets the band ending coordinate; null draws a line.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
[Description("Adds a reference line or bounded band to a chart axis.")]
public class ChartAnnotation : Freezable
{
    /// <summary>Identifies the <see cref="Value"/> dependency property.</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ChartAnnotation), new PropertyMetadata(0d));

    /// <summary>Identifies the <see cref="Axis"/> dependency property.</summary>
    public static readonly DependencyProperty AxisProperty = DependencyProperty.Register(nameof(Axis), typeof(ChartAnnotationAxis), typeof(ChartAnnotation), new PropertyMetadata((ChartAnnotationAxis)ChartAnnotationAxis.Y));

    /// <summary>Identifies the <see cref="EndValue"/> dependency property.</summary>
    public static readonly DependencyProperty EndValueProperty = DependencyProperty.Register(nameof(EndValue), typeof(double?), typeof(ChartAnnotation), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Text"/> dependency property.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(ChartAnnotation), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="Tone"/> dependency property.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(ChartTone), typeof(ChartAnnotation), new PropertyMetadata((ChartTone)ChartTone.Warning));


    #region Properties

    /// <summary>
    /// Gets or sets the coordinate axis.
    /// </summary>
    [DefaultValue(ChartAnnotationAxis.Y), Category("Data"), Description("Gets or sets the coordinate axis.")]
    public ChartAnnotationAxis Axis
    {
        get => (ChartAnnotationAxis)GetValue(AxisProperty);
        set { ChartData.ValidateEnum(value); SetValue(AxisProperty, value); }
    }

    /// <summary>
    /// Gets or sets the line coordinate or band starting coordinate.
    /// </summary>
    [DefaultValue(0d), Category("Data"), Description("Gets or sets the line coordinate or band starting coordinate.")]
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set { if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(ValueProperty, value); }
    }

    /// <summary>
    /// Gets or sets the band ending coordinate; null draws a line.
    /// </summary>
    [Category("Data"), Description("Gets or sets the band ending coordinate; null draws a line.")]
    public double? EndValue
    {
        get => (double?)GetValue(EndValueProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(EndValueProperty, value); }
    }

    /// <summary>
    /// Gets or sets the annotation label.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the annotation label.")]
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set { value ??= ""; SetValue(TextProperty, value); }
    }

    /// <summary>
    /// Gets or sets the semantic annotation color.
    /// </summary>
    [DefaultValue(ChartTone.Warning), Category("Data"), Description("Gets or sets the semantic annotation color.")]
    public ChartTone Tone
    {
        get => (ChartTone)GetValue(ToneProperty);
        set { ChartData.ValidateEnum(value); SetValue(ToneProperty, value); }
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

    protected override Freezable CreateInstanceCore() => new ChartAnnotation();

    #endregion

}
