// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Stores one unbound sample, including optional range, OHLC, and size values.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// var point = new ChartPoint { Category = "Q1", Value = 120, Size = 8 };
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <term><see cref="Category" /></term><description>
/// Gets or sets the category label.
/// </description>
/// </item>
/// <item>
/// <term><see cref="Value" /></term><description>
/// Gets or sets the finite sample value.
/// </description>
/// </item>
/// <item>
/// <term><see cref="X" /></term><description>
/// Gets or sets the numeric X coordinate, or null to use the category position.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
[Description("Stores one unbound sample, including optional range, OHLC, and size values.")]
public class ChartPoint : Freezable
{
    /// <summary>Identifies the <see cref="Value"/> dependency property.</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ChartPoint), new PropertyMetadata(0d));

    /// <summary>Identifies the <see cref="Category"/> dependency property.</summary>
    public static readonly DependencyProperty CategoryProperty = DependencyProperty.Register(nameof(Category), typeof(string), typeof(ChartPoint), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="X"/> dependency property.</summary>
    public static readonly DependencyProperty XProperty = DependencyProperty.Register(nameof(X), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Y"/> dependency property.</summary>
    public static readonly DependencyProperty YProperty = DependencyProperty.Register(nameof(Y), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Size"/> dependency property.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(ChartPoint), new PropertyMetadata((double)1d));

    /// <summary>Identifies the <see cref="Low"/> dependency property.</summary>
    public static readonly DependencyProperty LowProperty = DependencyProperty.Register(nameof(Low), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="High"/> dependency property.</summary>
    public static readonly DependencyProperty HighProperty = DependencyProperty.Register(nameof(High), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Open"/> dependency property.</summary>
    public static readonly DependencyProperty OpenProperty = DependencyProperty.Register(nameof(Open), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Close"/> dependency property.</summary>
    public static readonly DependencyProperty CloseProperty = DependencyProperty.Register(nameof(Close), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="ColorValue"/> dependency property.</summary>
    public static readonly DependencyProperty ColorValueProperty = DependencyProperty.Register(nameof(ColorValue), typeof(double?), typeof(ChartPoint), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="IsTotal"/> dependency property.</summary>
    public static readonly DependencyProperty IsTotalProperty = DependencyProperty.Register(nameof(IsTotal), typeof(bool), typeof(ChartPoint), new PropertyMetadata((bool)false));

    /// <summary>Identifies the <see cref="Tag"/> dependency property.</summary>
    public static readonly DependencyProperty TagProperty = DependencyProperty.Register(nameof(Tag), typeof(object), typeof(ChartPoint), new PropertyMetadata(null));


    #region Properties

    /// <summary>
    /// Gets or sets the category label.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the category label.")]
    public string Category
    {
        get => (string)GetValue(CategoryProperty);
        set { value ??= ""; SetValue(CategoryProperty, value); }
    }

    /// <summary>
    /// Gets or sets the finite sample value.
    /// </summary>
    [DefaultValue(0d), Category("Data"), Description("Gets or sets the finite sample value.")]
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set { if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(ValueProperty, value); }
    }

    /// <summary>
    /// Gets or sets the numeric X coordinate, or null to use the category position.
    /// </summary>
    [Category("Data"), Description("Gets or sets the numeric X coordinate, or null to use the category position.")]
    public double? X
    {
        get => (double?)GetValue(XProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(XProperty, value); }
    }

    /// <summary>
    /// Gets or sets the numeric Y coordinate, or null to use Value.
    /// </summary>
    [Category("Data"), Description("Gets or sets the numeric Y coordinate, or null to use Value.")]
    public double? Y
    {
        get => (double?)GetValue(YProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(YProperty, value); }
    }

    /// <summary>
    /// Gets or sets the nonnegative bubble or treemap weight.
    /// </summary>
    [DefaultValue(1d), Category("Data"), Description("Gets or sets the nonnegative bubble or treemap weight.")]
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set { if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value)); if (value < 0) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(SizeProperty, value); }
    }

    /// <summary>
    /// Gets or sets the range or candle low.
    /// </summary>
    [Category("Data"), Description("Gets or sets the range or candle low.")]
    public double? Low
    {
        get => (double?)GetValue(LowProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(LowProperty, value); }
    }

    /// <summary>
    /// Gets or sets the range or candle high.
    /// </summary>
    [Category("Data"), Description("Gets or sets the range or candle high.")]
    public double? High
    {
        get => (double?)GetValue(HighProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(HighProperty, value); }
    }

    /// <summary>
    /// Gets or sets the candle opening value.
    /// </summary>
    [Category("Data"), Description("Gets or sets the candle opening value.")]
    public double? Open
    {
        get => (double?)GetValue(OpenProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(OpenProperty, value); }
    }

    /// <summary>
    /// Gets or sets the candle closing value.
    /// </summary>
    [Category("Data"), Description("Gets or sets the candle closing value.")]
    public double? Close
    {
        get => (double?)GetValue(CloseProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(CloseProperty, value); }
    }

    /// <summary>
    /// Gets or sets the signed numeric value used to color a treemap tile.
    /// </summary>
    [Category("Data"), Description("Gets or sets the signed numeric value used to color a treemap tile.")]
    public double? ColorValue
    {
        get => (double?)GetValue(ColorValueProperty);
        set { if (value.HasValue && !double.IsFinite(value.Value)) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(ColorValueProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether a waterfall point represents an absolute total.
    /// </summary>
    [DefaultValue(false), Category("Data"), Description("Gets or sets whether a waterfall point represents an absolute total.")]
    public bool IsTotal
    {
        get => (bool)GetValue(IsTotalProperty);
        set { SetValue(IsTotalProperty, value); }
    }

    /// <summary>
    /// Gets or sets application data retained only on the server.
    /// </summary>
    [Category("Data"), Description("Gets or sets application data retained only on the server.")]
    public object Tag
    {
        get => (object)GetValue(TagProperty);
        set { SetValue(TagProperty, value); }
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

    protected override Freezable CreateInstanceCore() => new ChartPoint();

    #endregion

}
