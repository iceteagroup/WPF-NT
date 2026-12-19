// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays themed charts with mixed series, data binding, interactive legends, and zoom.
/// </summary>
/// <remarks>
/// All 18 chart types of the Wisej ChartView are drawn by the control (a port of the SVG renderer of
/// wisej.web.ChartView.js): title, interactive legend, axes and gridlines, annotations, the cartesian series (line,
/// area, column, bar, stacked, waterfall, candlestick, scatter, bubble, range area) and the radial ones (pie, donut,
/// polar area, radar, funnel, treemap, heatmap), the crosshair and the in-plot tooltip, drag zoom (double-click or
/// Escape resets) and keyboard inspection (arrows, Enter). A DataSource implementing INotifyCollectionChanged
/// refreshes the chart.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var chart = new ChartView { DataSource = sales };
/// chart.Series.Add(new ChartSeries { Name = "Revenue", ChartType = ChartType.Column, ValueMember = "Revenue", CategoryMember = "Quarter" });
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Series)), DefaultEvent(nameof(PointClick))]
[Description("Displays themed charts with mixed series, data binding, interactive legends, and zoom.")]
[System.Windows.Markup.ContentProperty(nameof(Series))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ChartView : VisualControl
{
    /// <summary>Identifies the <see cref="DataSource"/> property.</summary>
    public static readonly DependencyProperty DataSourceProperty = VisualProps.Register<ChartView, object>(nameof(DataSource), null, VisualProps.Render, (c, o, n) => c.OnDataSourceChanged(o, n));

    /// <summary>Identifies the <see cref="Legend"/> property.</summary>
    public static readonly DependencyProperty LegendProperty = VisualProps.Register<ChartView, ChartLegend>(nameof(Legend), ChartLegend.Top, VisualProps.Render, (c, _, _) => c.DataChanged());

    /// <summary>Identifies the <see cref="Tooltip"/> property.</summary>
    public static readonly DependencyProperty TooltipProperty = VisualProps.Register<ChartView, ChartTooltip>(nameof(Tooltip), ChartTooltip.Shared, VisualProps.Render, (c, _, _) => c.DataChanged());

    /// <summary>Identifies the <see cref="Crosshair"/> property.</summary>
    public static readonly DependencyProperty CrosshairProperty = VisualProps.Register<ChartView, bool>(nameof(Crosshair), true, VisualProps.Render, (c, _, _) => c.DataChanged());

    /// <summary>Identifies the <see cref="Animated"/> property.</summary>
    public static readonly DependencyProperty AnimatedProperty = VisualProps.Register<ChartView, bool>(nameof(Animated), true);

    /// <summary>Identifies the <see cref="ZoomMode"/> property.</summary>
    public static readonly DependencyProperty ZoomModeProperty = VisualProps.Register<ChartView, ChartZoomMode>(nameof(ZoomMode), ChartZoomMode.Off, VisualProps.Render, (c, _, _) => c.DataChanged());

    /// <summary>Identifies the <see cref="EmptyState"/> property.</summary>
    public static readonly DependencyProperty EmptyStateProperty = VisualProps.Register<ChartView, string>(nameof(EmptyState), null, VisualProps.Render, (c, _, _) => c.DataChanged());

    /// <summary>Identifies the <see cref="Title"/> property.</summary>
    public static readonly DependencyProperty TitleProperty = VisualProps.Register<ChartView, string>(nameof(Title), "", VisualProps.Render, (c, _, _) => c.DataChanged(), coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="SeriesText"/> property.</summary>
    public static readonly DependencyProperty SeriesTextProperty = VisualProps.Register<ChartView, string>(nameof(SeriesText), null);

    /// <summary>Identifies the <see cref="KeyboardHelpText"/> property.</summary>
    public static readonly DependencyProperty KeyboardHelpTextProperty = VisualProps.Register<ChartView, string>(nameof(KeyboardHelpText), null, VisualProps.None, (c, _, _) => c.UpdateAutomation());

    private Color[] palette = Array.Empty<Color>();
    private ChartTone[] tonePalette = Array.Empty<ChartTone>();
    private ChartPoint[][] renderedPoints = Array.Empty<ChartPoint[]>();

    static ChartView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ChartView), new FrameworkPropertyMetadata(typeof(ChartView)));
    }

    /// <summary>Creates a chart and observes changes to its series, axes, and annotations.</summary>
    public ChartView()
    {
        Series.Changed += ModelChanged;
        Annotations.Changed += ModelChanged;
        XAxis.ModelChanged += ModelChanged;
        YAxis.ModelChanged += ModelChanged;
        Y2Axis.ModelChanged += ModelChanged;
        SetValue(ModelContextPropertyKey, new FreezableCollection<Freezable>());
        Series.CollectionChanged += (_, _) => SyncModelContext();
        Annotations.CollectionChanged += (_, _) => SyncModelContext();
        SyncModelContext();
        _fade = new VisualAnimation(this, 180);
        UpdateAutomation();
    }

    #region Events

    /// <summary>Occurs when a cartesian point or tile is activated.</summary>
    [Category("Action"), Description("Occurs when a cartesian point or tile is activated.")]
    public event EventHandler<SeriesPointEventArgs> PointClick;

    /// <summary>Occurs when a pie, donut, or polar slice is activated.</summary>
    [Category("Action"), Description("Occurs when a pie, donut, or polar slice is activated.")]
    public event EventHandler<SeriesPointEventArgs> SliceClick;

    /// <summary>Occurs when a funnel stage is activated.</summary>
    [Category("Action"), Description("Occurs when a funnel stage is activated.")]
    public event EventHandler<SeriesPointEventArgs> StageClick;

    /// <summary>Occurs after a legend item toggles its series or categorical slice visibility.</summary>
    [Category("Action"), Description("Occurs after a legend item toggles its series visibility.")]
    public event EventHandler<SeriesPointEventArgs> LegendItemClick;

    /// <summary>Occurs when a new point tooltip is shown. Set Text or Cancel to replace or hide it.</summary>
    [Category("Action"), Description("Occurs when a new point tooltip is shown. Set Text or Cancel to replace or hide it.")]
    public event EventHandler<ChartTooltipEventArgs> TooltipShowing;

    /// <summary>Occurs after a user completes drag zoom or resets the viewport.</summary>
    [Category("Action"), Description("Occurs after a user completes drag zoom or resets the viewport.")]
    public event EventHandler<ChartZoomEventArgs> ZoomChanged;

    /// <summary>Raises PointClick.</summary>
    /// <param name="e">Event details.</param>
    protected virtual void OnPointClick(SeriesPointEventArgs e) => PointClick?.Invoke(this, e);

    /// <summary>Raises SliceClick.</summary>
    /// <param name="e">Event details.</param>
    protected virtual void OnSliceClick(SeriesPointEventArgs e) => SliceClick?.Invoke(this, e);

    /// <summary>Raises StageClick.</summary>
    /// <param name="e">Event details.</param>
    protected virtual void OnStageClick(SeriesPointEventArgs e) => StageClick?.Invoke(this, e);

    /// <summary>Raises LegendItemClick.</summary>
    /// <param name="e">Event details.</param>
    protected virtual void OnLegendItemClick(SeriesPointEventArgs e) => LegendItemClick?.Invoke(this, e);

    /// <summary>Raises TooltipShowing.</summary>
    /// <param name="e">Event details.</param>
    protected virtual void OnTooltipShowing(ChartTooltipEventArgs e) => TooltipShowing?.Invoke(this, e);

    /// <summary>Raises ZoomChanged.</summary>
    /// <param name="e">Event details.</param>
    protected virtual void OnZoomChanged(ChartZoomEventArgs e) => ZoomChanged?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets the shared enumerable or list source used by series without a source.</summary>
    [DefaultValue(null), Category("Data"), Description("Gets or sets the shared enumerable or list source used by series without a source.")]
    public object DataSource { get => GetValue(DataSourceProperty); set => SetValue(DataSourceProperty, value); }

    /// <summary>Gets or sets the position of the interactive legend.</summary>
    [DefaultValue(ChartLegend.Top), Category("Data"), Description("Gets or sets the position of the interactive legend.")]
    public ChartLegend Legend { get => (ChartLegend)GetValue(LegendProperty); set => SetValue(LegendProperty, value); }

    /// <summary>Gets or sets single, shared, or disabled point tooltips.</summary>
    [DefaultValue(ChartTooltip.Shared), Category("Data"), Description("Gets or sets single, shared, or disabled point tooltips.")]
    public ChartTooltip Tooltip { get => (ChartTooltip)GetValue(TooltipProperty); set => SetValue(TooltipProperty, value); }

    /// <summary>Gets or sets whether the hovered coordinate is marked by a guide line.</summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether the hovered coordinate is marked by a guide line.")]
    public bool Crosshair { get => (bool)GetValue(CrosshairProperty); set => SetValue(CrosshairProperty, value); }

    /// <summary>Gets or sets whether chart updates fade into view.</summary>
    [DefaultValue(true), Category("Data"), Description("Gets or sets whether chart updates fade into view.")]
    public bool Animated { get => (bool)GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }

    /// <summary>Gets or sets the axes affected by drag zoom. Double-click resets zoom.</summary>
    [DefaultValue(ChartZoomMode.Off), Category("Data"), Description("Gets or sets the axes affected by drag zoom. Double-click resets zoom.")]
    public ChartZoomMode ZoomMode { get => (ChartZoomMode)GetValue(ZoomModeProperty); set => SetValue(ZoomModeProperty, value); }

    /// <summary>Gets or sets the message displayed when no series has samples.</summary>
    /// <remarks>Null uses the built-in text. An empty string suppresses the text.</remarks>
    [DefaultValue(null), Localizable(true), Category("Data"), Description("Overrides EmptyState. Null uses the built-in localized text; an empty string suppresses the text.")]
    public string EmptyState { get => (string)GetValue(EmptyStateProperty); set => SetValue(EmptyStateProperty, value); }

    /// <summary>Gets or sets the chart title.</summary>
    [DefaultValue(""), Category("Data"), Description("Gets or sets the chart title.")]
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Gets the observable Series configuration.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Gets the observable Series configuration.")]
    public SeriesCollection Series { get; } = new SeriesCollection();

    /// <summary>Gets the observable Annotations configuration.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Gets the observable Annotations configuration.")]
    public ChartAnnotationCollection Annotations { get; } = new ChartAnnotationCollection();

    /// <summary>Gets the observable XAxis configuration.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Gets the observable XAxis configuration.")]
    public ChartAxis XAxis { get; } = new ChartAxis();

    /// <summary>Gets the observable YAxis configuration.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Gets the observable YAxis configuration.")]
    public ChartAxis YAxis { get; } = new ChartAxis();

    /// <summary>Gets the observable Y2Axis configuration.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("Gets the observable Y2Axis configuration.")]
    public ChartAxis Y2Axis { get; } = new ChartAxis();

    /// <summary>Gets or sets a copied array of series colors. An empty array uses theme defaults.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Category("Appearance"), Description("Gets or sets a copied array of series colors. An empty array uses theme defaults.")]
    public Color[] Palette
    {
        get => (Color[])palette.Clone();
        set
        {
            palette = value is null ? Array.Empty<Color>() : (Color[])value.Clone();
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets a copied array of series tones. An empty array uses theme defaults.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden), Category("Appearance"), Description("Gets or sets a copied array of series colors. An empty array uses theme defaults.")]
    public ChartTone[] TonePalette
    {
        get => (ChartTone[])tonePalette.Clone();
        set
        {
            if (value is not null)
            {
                foreach (ChartTone tone in value)
                {
                    ChartData.ValidateEnum(tone);
                }
            }

            tonePalette = value is null ? Array.Empty<ChartTone>() : (ChartTone[])value.Clone();
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets the localized override for the "Series {0}" text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Series {0}”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string SeriesText { get => (string)GetValue(SeriesTextProperty); set => SetValue(SeriesTextProperty, value); }

    /// <summary>Gets or sets the localized override for the keyboard help text (the automation help text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Use arrow keys to inspect points, Enter to activate, Escape to reset zoom.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string KeyboardHelpText { get => (string)GetValue(KeyboardHelpTextProperty); set => SetValue(KeyboardHelpTextProperty, value); }

    #endregion

    #region Methods

    /// <summary>Exports the chart as an SVG (vector) or PNG image file.</summary>
    /// <param name="format">The image format.</param>
    /// <param name="fileName">The file name without extension (a path is allowed); invalid file name characters are replaced.</param>
    public void ExportImage(ChartImageFormat format = ChartImageFormat.Svg, string fileName = "chart")
    {
        ChartData.ValidateEnum(format);
        ExportImageCore(format, fileName ?? "chart");
    }

    /// <summary>Resets the drag zoom to the full data range.</summary>
    public void ResetZoom() => ResetZoomCore();

    #endregion

    #region Implementation

    private INotifyCollectionChanged _observedSource;

    // The models (axes, series, annotations) get the chart as their inheritance context (DataContext and ElementName
    // bindings in XAML) through a hidden FreezableCollection that mirrors them.
    private static readonly DependencyPropertyKey ModelContextPropertyKey = DependencyProperty.RegisterReadOnly("ModelContext", typeof(FreezableCollection<Freezable>), typeof(ChartView), new PropertyMetadata(null));

    private void SyncModelContext()
    {
        var context = (FreezableCollection<Freezable>)GetValue(ModelContextPropertyKey.DependencyProperty);
        context.Clear();
        context.Add(XAxis);
        context.Add(YAxis);
        context.Add(Y2Axis);
        foreach (ChartSeries series in Series)
        {
            context.Add(series);
        }

        foreach (ChartAnnotation annotation in Annotations)
        {
            context.Add(annotation);
        }
    }

    private void ModelChanged(object sender, EventArgs e) => DataChanged();

    private void OnDataSourceChanged(object oldValue, object newValue)
    {
        if (_observedSource is not null)
        {
            _observedSource.CollectionChanged -= OnSourceCollectionChanged;
            _observedSource = null;
        }

        if (newValue is INotifyCollectionChanged observable)
        {
            _observedSource = observable;
            observable.CollectionChanged += OnSourceCollectionChanged;
        }

        DataChanged();
    }

    private void OnSourceCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => DataChanged();

    private void UpdateAutomation()
    {
        AutomationProperties.SetName(this, Title.Length > 0 ? Title : ControlText.Get("ChartViewDefaultAccessibleText", null));
        AutomationProperties.SetHelpText(this, ControlText.Get("ChartViewDefaultKeyboardHelpText", KeyboardHelpText));
    }

    #endregion
}
