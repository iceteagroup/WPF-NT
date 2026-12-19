// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Defines presentation and binding for one chart series.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
/// var series = new ChartSeries { Name = "Revenue", ChartType = ChartType.Column, ValueMember = "Revenue" };
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <list type="bullet">
/// <item>
/// <term><see cref="Name" /></term><description>
/// Gets or sets the series legend and tooltip title.
/// </description>
/// </item>
/// <item>
/// <term><see cref="ChartType" /></term><description>
/// Gets or sets the geometry of this series. Cartesian series can share axes.
/// </description>
/// </item>
/// <item>
/// <term><see cref="DataSource" /></term><description>
/// Gets or sets an enumerable source, overriding ChartView.DataSource. Null uses shared data or Points.
/// </description>
/// </item>
/// </list>
/// </remarks>
[TypeConverter(typeof(ExpandableObjectConverter))]
[Description("Defines presentation and binding for one chart series.")]
[System.Windows.Markup.ContentProperty(nameof(Points))]
public class ChartSeries : Freezable
{
    /// <summary>Identifies the <see cref="Name"/> dependency property.</summary>
    public static readonly DependencyProperty NameProperty = DependencyProperty.Register(nameof(Name), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="ChartType"/> dependency property.</summary>
    public static readonly DependencyProperty ChartTypeProperty = DependencyProperty.Register(nameof(ChartType), typeof(ChartType), typeof(ChartSeries), new PropertyMetadata((ChartType)ChartType.Line));

    /// <summary>Identifies the <see cref="DataSource"/> dependency property.</summary>
    public static readonly DependencyProperty DataSourceProperty = DependencyProperty.Register(nameof(DataSource), typeof(object), typeof(ChartSeries), new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="Tone"/> dependency property.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(nameof(Tone), typeof(ChartTone), typeof(ChartSeries), new PropertyMetadata((ChartTone)ChartTone.Primary));

    /// <summary>Identifies the <see cref="Color"/> dependency property.</summary>
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(nameof(Color), typeof(Color), typeof(ChartSeries), new PropertyMetadata((Color)default(Color)));

    /// <summary>Identifies the <see cref="Smooth"/> dependency property.</summary>
    public static readonly DependencyProperty SmoothProperty = DependencyProperty.Register(nameof(Smooth), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)false));

    /// <summary>Identifies the <see cref="Fill"/> dependency property.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="SecondaryAxis"/> dependency property.</summary>
    public static readonly DependencyProperty SecondaryAxisProperty = DependencyProperty.Register(nameof(SecondaryAxis), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)false));

    /// <summary>Identifies the <see cref="Visible"/> dependency property.</summary>
    public static readonly DependencyProperty VisibleProperty = DependencyProperty.Register(nameof(Visible), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="LabelFormat"/> dependency property.</summary>
    public static readonly DependencyProperty LabelFormatProperty = DependencyProperty.Register(nameof(LabelFormat), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"{0:N0}"));

    /// <summary>Identifies the <see cref="ShowLabels"/> dependency property.</summary>
    public static readonly DependencyProperty ShowLabelsProperty = DependencyProperty.Register(nameof(ShowLabels), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)false));

    /// <summary>Identifies the <see cref="Markers"/> dependency property.</summary>
    public static readonly DependencyProperty MarkersProperty = DependencyProperty.Register(nameof(Markers), typeof(ChartMarkers), typeof(ChartSeries), new PropertyMetadata((ChartMarkers)ChartMarkers.Auto));

    /// <summary>Identifies the <see cref="InnerRadius"/> dependency property.</summary>
    public static readonly DependencyProperty InnerRadiusProperty = DependencyProperty.Register(nameof(InnerRadius), typeof(double), typeof(ChartSeries), new PropertyMetadata((double)0.62d));

    /// <summary>Identifies the <see cref="CenterText"/> dependency property.</summary>
    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(nameof(CenterText), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="ExplodeOnClick"/> dependency property.</summary>
    public static readonly DependencyProperty ExplodeOnClickProperty = DependencyProperty.Register(nameof(ExplodeOnClick), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="GridShape"/> dependency property.</summary>
    public static readonly DependencyProperty GridShapeProperty = DependencyProperty.Register(nameof(GridShape), typeof(ChartGridShape), typeof(ChartSeries), new PropertyMetadata((ChartGridShape)ChartGridShape.Polygon));

    /// <summary>Identifies the <see cref="RunningTotal"/> dependency property.</summary>
    public static readonly DependencyProperty RunningTotalProperty = DependencyProperty.Register(nameof(RunningTotal), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="Connectors"/> dependency property.</summary>
    public static readonly DependencyProperty ConnectorsProperty = DependencyProperty.Register(nameof(Connectors), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="UpTone"/> dependency property.</summary>
    public static readonly DependencyProperty UpToneProperty = DependencyProperty.Register(nameof(UpTone), typeof(ChartTone), typeof(ChartSeries), new PropertyMetadata((ChartTone)ChartTone.Success));

    /// <summary>Identifies the <see cref="DownTone"/> dependency property.</summary>
    public static readonly DependencyProperty DownToneProperty = DependencyProperty.Register(nameof(DownTone), typeof(ChartTone), typeof(ChartSeries), new PropertyMetadata((ChartTone)ChartTone.Danger));

    /// <summary>Identifies the <see cref="Neck"/> dependency property.</summary>
    public static readonly DependencyProperty NeckProperty = DependencyProperty.Register(nameof(Neck), typeof(double), typeof(ChartSeries), new PropertyMetadata((double)0.2d));

    /// <summary>Identifies the <see cref="ShowConversion"/> dependency property.</summary>
    public static readonly DependencyProperty ShowConversionProperty = DependencyProperty.Register(nameof(ShowConversion), typeof(bool), typeof(ChartSeries), new PropertyMetadata((bool)true));

    /// <summary>Identifies the <see cref="Levels"/> dependency property.</summary>
    public static readonly DependencyProperty LevelsProperty = DependencyProperty.Register(nameof(Levels), typeof(int), typeof(ChartSeries), new PropertyMetadata((int)5));

    /// <summary>Identifies the <see cref="LabelTemplate"/> dependency property.</summary>
    public static readonly DependencyProperty LabelTemplateProperty = DependencyProperty.Register(nameof(LabelTemplate), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"{1}"));

    /// <summary>Identifies the <see cref="ValueMember"/> dependency property.</summary>
    public static readonly DependencyProperty ValueMemberProperty = DependencyProperty.Register(nameof(ValueMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="CategoryMember"/> dependency property.</summary>
    public static readonly DependencyProperty CategoryMemberProperty = DependencyProperty.Register(nameof(CategoryMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="XMember"/> dependency property.</summary>
    public static readonly DependencyProperty XMemberProperty = DependencyProperty.Register(nameof(XMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="YMember"/> dependency property.</summary>
    public static readonly DependencyProperty YMemberProperty = DependencyProperty.Register(nameof(YMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="SizeMember"/> dependency property.</summary>
    public static readonly DependencyProperty SizeMemberProperty = DependencyProperty.Register(nameof(SizeMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="LowMember"/> dependency property.</summary>
    public static readonly DependencyProperty LowMemberProperty = DependencyProperty.Register(nameof(LowMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="HighMember"/> dependency property.</summary>
    public static readonly DependencyProperty HighMemberProperty = DependencyProperty.Register(nameof(HighMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="OpenMember"/> dependency property.</summary>
    public static readonly DependencyProperty OpenMemberProperty = DependencyProperty.Register(nameof(OpenMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="CloseMember"/> dependency property.</summary>
    public static readonly DependencyProperty CloseMemberProperty = DependencyProperty.Register(nameof(CloseMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="ColorMember"/> dependency property.</summary>
    public static readonly DependencyProperty ColorMemberProperty = DependencyProperty.Register(nameof(ColorMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="TotalMember"/> dependency property.</summary>
    public static readonly DependencyProperty TotalMemberProperty = DependencyProperty.Register(nameof(TotalMember), typeof(string), typeof(ChartSeries), new PropertyMetadata((string)"", null, static (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="AxisMembers"/> dependency property.</summary>
    public static readonly DependencyProperty AxisMembersProperty = DependencyProperty.Register(nameof(AxisMembers), typeof(string[]), typeof(ChartSeries), new PropertyMetadata((string[])Array.Empty<string>()));

    /// <summary>Identifies the <see cref="LineStyle"/> dependency property.</summary>
    public static readonly DependencyProperty LineStyleProperty = DependencyProperty.Register(nameof(LineStyle), typeof(ChartLineStyle), typeof(ChartSeries), new PropertyMetadata((ChartLineStyle)default(ChartLineStyle)));

    /// <summary>Identifies the <see cref="FillOpacity"/> dependency property.</summary>
    public static readonly DependencyProperty FillOpacityProperty = DependencyProperty.Register(nameof(FillOpacity), typeof(double), typeof(ChartSeries), new PropertyMetadata((double)0.16));


    #region Constructors

    /// <summary>
    /// Creates an observable series with empty samples.
    /// </summary>
    public ChartSeries()
    {
        Points.Changed += (s, e) => RaiseModelChanged();
        Points.CollectionChanged += (_, e) => SyncContext(e);
        SetValue(PointContextPropertyKey, new FreezableCollection<ChartPoint>());
    }

    // The points get this series as their inheritance context (DataContext and ElementName bindings in XAML) through
    // a hidden FreezableCollection that mirrors Points.
    private static readonly DependencyPropertyKey PointContextPropertyKey = DependencyProperty.RegisterReadOnly("PointContext", typeof(FreezableCollection<ChartPoint>), typeof(ChartSeries), new PropertyMetadata(null));

    private void SyncContext(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        var context = (FreezableCollection<ChartPoint>)GetValue(PointContextPropertyKey.DependencyProperty);
        context.Clear();
        foreach (ChartPoint point in Points)
        {
            context.Add(point);
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the series legend and tooltip title.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the series legend and tooltip title.")]
    public string Name
    {
        get => (string)GetValue(NameProperty);
        set { value ??= ""; SetValue(NameProperty, value); }
    }

    /// <summary>
    /// Gets or sets the geometry of this series. Cartesian series can share axes.
    /// </summary>
    [DefaultValue(ChartType.Line), Category("Data"), Description("Gets or sets the geometry of this series. Cartesian series can share axes.")]
    public ChartType ChartType
    {
        get => (ChartType)GetValue(ChartTypeProperty);
        set { ChartData.ValidateEnum(value); SetValue(ChartTypeProperty, value); }
    }

    /// <summary>
    /// Gets or sets an enumerable source, overriding ChartView.DataSource. Null uses shared data or Points.
    /// </summary>
    [Category("Data"), Description("Gets or sets an enumerable source, overriding ChartView.DataSource. Null uses shared data or Points.")]
    public object DataSource
    {
        get => (object)GetValue(DataSourceProperty);
        set { SetValue(DataSourceProperty, value); }
    }

    /// <summary>
    /// Gets or sets the semantic color used when Color and palette are not specified.
    /// </summary>
    [DefaultValue(ChartTone.Primary), Category("Data"), Description("Gets or sets the semantic color used when Color and palette are not specified.")]
    public ChartTone Tone
    {
        get => (ChartTone)GetValue(ToneProperty);
        set { ChartData.ValidateEnum(value); SetValue(ToneProperty, value); }
    }

    /// <summary>
    /// Gets or sets an explicit color; a fully transparent color (the default, Color.Empty in Wisej) uses the chart palette.
    /// </summary>
    [Category("Data"), Description("Gets or sets an explicit color; a fully transparent color (the default) uses the chart palette.")]
    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set { SetValue(ColorProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether line and area paths use bounded smooth curves.
    /// </summary>
    [DefaultValue(false), Category("Data"), Description("Gets or sets whether line and area paths use bounded smooth curves.")]
    public bool Smooth
    {
        get => (bool)GetValue(SmoothProperty);
        set { SetValue(SmoothProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether area and radar shapes are filled.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether area and radar shapes are filled.")]
    public bool Fill
    {
        get => (bool)GetValue(FillProperty);
        set { SetValue(FillProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether this series uses Y2Axis.
    /// </summary>
    [DefaultValue(false), Category("Data"), Description("Gets or sets whether this series uses Y2Axis.")]
    public bool SecondaryAxis
    {
        get => (bool)GetValue(SecondaryAxisProperty);
        set { SetValue(SecondaryAxisProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether the series is drawn; legend toggling updates this property.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether the series is drawn; legend toggling updates this property.")]
    public bool Visible
    {
        get => (bool)GetValue(VisibleProperty);
        set { SetValue(VisibleProperty, value); }
    }

    /// <summary>
    /// Gets or sets a .NET composite format: {0} is the value and {1} is the category.
    /// </summary>
    [DefaultValue("{0:N0}"), Category("Data"), Description("Gets or sets a .NET composite format: {0} is the value and {1} is the category.")]
    public string LabelFormat
    {
        get => (string)GetValue(LabelFormatProperty);
        set { value ??= ""; _ = string.Format(value, 0d, ""); SetValue(LabelFormatProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether point values are printed on the plot.
    /// </summary>
    [DefaultValue(false), Category("Data"), Description("Gets or sets whether point values are printed on the plot.")]
    public bool ShowLabels
    {
        get => (bool)GetValue(ShowLabelsProperty);
        set { SetValue(ShowLabelsProperty, value); }
    }

    /// <summary>
    /// Gets or sets the visibility of point markers.
    /// </summary>
    [DefaultValue(ChartMarkers.Auto), Category("Data"), Description("Gets or sets the visibility of point markers.")]
    public ChartMarkers Markers
    {
        get => (ChartMarkers)GetValue(MarkersProperty);
        set { ChartData.ValidateEnum(value); SetValue(MarkersProperty, value); }
    }

    /// <summary>
    /// Gets or sets the donut hole radius as a fraction between zero and 0.9.
    /// </summary>
    [DefaultValue(0.62d), Category("Data"), Description("Gets or sets the donut hole radius as a fraction between zero and 0.9.")]
    public double InnerRadius
    {
        get => (double)GetValue(InnerRadiusProperty);
        set { if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value)); if (value < 0 || value > .9) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(InnerRadiusProperty, value); }
    }

    /// <summary>
    /// Gets or sets the label inside a donut.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the label inside a donut.")]
    public string CenterText
    {
        get => (string)GetValue(CenterTextProperty);
        set { value ??= ""; SetValue(CenterTextProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether selecting a pie or donut slice offsets it from the center.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether selecting a pie or donut slice offsets it from the center.")]
    public bool ExplodeOnClick
    {
        get => (bool)GetValue(ExplodeOnClickProperty);
        set { SetValue(ExplodeOnClickProperty, value); }
    }

    /// <summary>
    /// Gets or sets the radar grid shape.
    /// </summary>
    [DefaultValue(ChartGridShape.Polygon), Category("Data"), Description("Gets or sets the radar grid shape.")]
    public ChartGridShape GridShape
    {
        get => (ChartGridShape)GetValue(GridShapeProperty);
        set { ChartData.ValidateEnum(value); SetValue(GridShapeProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether waterfall values accumulate; IsTotal points always use absolute values.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether waterfall values accumulate; IsTotal points always use absolute values.")]
    public bool RunningTotal
    {
        get => (bool)GetValue(RunningTotalProperty);
        set { SetValue(RunningTotalProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether waterfall segments are joined by reference lines.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether waterfall segments are joined by reference lines.")]
    public bool Connectors
    {
        get => (bool)GetValue(ConnectorsProperty);
        set { SetValue(ConnectorsProperty, value); }
    }

    /// <summary>
    /// Gets or sets the color for gains or rising candles.
    /// </summary>
    [DefaultValue(ChartTone.Success), Category("Data"), Description("Gets or sets the color for gains or rising candles.")]
    public ChartTone UpTone
    {
        get => (ChartTone)GetValue(UpToneProperty);
        set { ChartData.ValidateEnum(value); SetValue(UpToneProperty, value); }
    }

    /// <summary>
    /// Gets or sets the color for losses or falling candles.
    /// </summary>
    [DefaultValue(ChartTone.Danger), Category("Data"), Description("Gets or sets the color for losses or falling candles.")]
    public ChartTone DownTone
    {
        get => (ChartTone)GetValue(DownToneProperty);
        set { ChartData.ValidateEnum(value); SetValue(DownToneProperty, value); }
    }

    /// <summary>
    /// Gets or sets the funnel minimum width ratio between zero and one.
    /// </summary>
    [DefaultValue(0.2d), Category("Data"), Description("Gets or sets the funnel minimum width ratio between zero and one.")]
    public double Neck
    {
        get => (double)GetValue(NeckProperty);
        set { if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value)); if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(NeckProperty, value); }
    }

    /// <summary>
    /// Gets or sets whether funnel stages display conversion percentages.
    /// </summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether funnel stages display conversion percentages.")]
    public bool ShowConversion
    {
        get => (bool)GetValue(ShowConversionProperty);
        set { SetValue(ShowConversionProperty, value); }
    }

    /// <summary>
    /// Gets or sets the heatmap intensity level count from two to twenty.
    /// </summary>
    [DefaultValue(5), Category("Data"), Description("Gets or sets the heatmap intensity level count from two to twenty.")]
    public int Levels
    {
        get => (int)GetValue(LevelsProperty);
        set { if (value < 2 || value > 20) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(LevelsProperty, value); }
    }

    /// <summary>
    /// Gets or sets a treemap composite label template: {0} value, {1} category, {2} color value.
    /// </summary>
    [DefaultValue("{1}"), Category("Data"), Description("Gets or sets a treemap composite label template: {0} value, {1} category, {2} color value.")]
    public string LabelTemplate
    {
        get => (string)GetValue(LabelTemplateProperty);
        set { value ??= ""; _ = string.Format(value, 0d, "", 0d); SetValue(LabelTemplateProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Value. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Value. Empty uses the unbound point value.")]
    public string ValueMember
    {
        get => (string)GetValue(ValueMemberProperty);
        set { value ??= ""; SetValue(ValueMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Category. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Category. Empty uses the unbound point value.")]
    public string CategoryMember
    {
        get => (string)GetValue(CategoryMemberProperty);
        set { value ??= ""; SetValue(CategoryMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for X. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for X. Empty uses the unbound point value.")]
    public string XMember
    {
        get => (string)GetValue(XMemberProperty);
        set { value ??= ""; SetValue(XMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Y. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Y. Empty uses the unbound point value.")]
    public string YMember
    {
        get => (string)GetValue(YMemberProperty);
        set { value ??= ""; SetValue(YMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Size. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Size. Empty uses the unbound point value.")]
    public string SizeMember
    {
        get => (string)GetValue(SizeMemberProperty);
        set { value ??= ""; SetValue(SizeMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Low. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Low. Empty uses the unbound point value.")]
    public string LowMember
    {
        get => (string)GetValue(LowMemberProperty);
        set { value ??= ""; SetValue(LowMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for High. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for High. Empty uses the unbound point value.")]
    public string HighMember
    {
        get => (string)GetValue(HighMemberProperty);
        set { value ??= ""; SetValue(HighMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Open. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Open. Empty uses the unbound point value.")]
    public string OpenMember
    {
        get => (string)GetValue(OpenMemberProperty);
        set { value ??= ""; SetValue(OpenMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Close. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Close. Empty uses the unbound point value.")]
    public string CloseMember
    {
        get => (string)GetValue(CloseMemberProperty);
        set { value ??= ""; SetValue(CloseMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Color. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Color. Empty uses the unbound point value.")]
    public string ColorMember
    {
        get => (string)GetValue(ColorMemberProperty);
        set { value ??= ""; SetValue(ColorMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets the bound member path for Total. Empty uses the unbound point value.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the bound member path for Total. Empty uses the unbound point value.")]
    public string TotalMember
    {
        get => (string)GetValue(TotalMemberProperty);
        set { value ??= ""; SetValue(TotalMemberProperty, value); }
    }

    /// <summary>
    /// Gets or sets radar spoke member paths. When set, the first bound record supplies one value per spoke.
    /// </summary>
    [Category("Data"), Description("Gets or sets radar spoke member paths. When set, the first bound record supplies one value per spoke.")]
    public string[] AxisMembers
    {
        get => (string[])((string[])GetValue(AxisMembersProperty)).Clone();
        set { value ??= Array.Empty<string>(); SetValue(AxisMembersProperty, (string[])value.Clone()); }
    }

    /// <summary>
    /// Gets the mutable unbound sample collection. Used when no data source is supplied.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Gets the observable unbound samples used when no data source is supplied.")]
    public ChartPointCollection Points { get; } = new ChartPointCollection();

    /// <summary>
    /// Gets or sets the stroke pattern for line, area and radar outlines.
    /// </summary>
    [DefaultValue(ChartLineStyle.Solid), Category("Appearance"), Description("Gets or sets the stroke pattern for line, area and radar outlines.")]
    public ChartLineStyle LineStyle
    {
        get => (ChartLineStyle)GetValue(LineStyleProperty);
        set { ChartData.ValidateEnum(value); SetValue(LineStyleProperty, value); }
    }

    /// <summary>
    /// Gets or sets the area and radar fill opacity from zero to one.
    /// </summary>
    [DefaultValue(0.16d), Category("Appearance"), Description("Gets or sets area and radar fill opacity from zero to one.")]
    public double FillOpacity
    {
        get => (double)GetValue(FillOpacityProperty);
        set { if (!double.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value)); SetValue(FillOpacityProperty, value); }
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

    protected override Freezable CreateInstanceCore() => new ChartSeries();

    #endregion

}
