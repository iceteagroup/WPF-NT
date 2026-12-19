// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays one formatted metric with an optional trend, icon, accent, and compact visual.
/// </summary>
/// <remarks>
/// Assign display text to Value; the control never parses it as a number. Trend is formatted using TrendFormat and
/// the current culture. Positive trends use the success color and negative trends use the danger color
/// independently of Tone. The card (padding 16) shows the title (monospace caps) and the icon button in the header,
/// the value (30 px) with the trend, the caption, and the optional compact visual (area sparkline, progress bar or
/// arc gauge). The accent is a 3 pixel colored edge.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var card = new KpiPanel
/// {
///  Title = "ON-TIME DELIVERIES", Value = "96.1%", Caption = "vs. last 7 days",
///  Trend = 2.4m, Tone = KpiTone.Success, AccentPosition = KpiAccentPosition.Top,
///  Visual = KpiVisual.ProgressBar, ProgressValue = 96.1, Maximum = 100, Clickable = true
/// };
/// card.Click += (sender, e) => MessageBox.Show("Delivery details");
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Value))]
[DefaultEvent(nameof(Click))]
[Description("Metric card with formatted value, trend, icon, accent, and optional sparkline or progress bar.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class KpiPanel : VisualControl
{
    private const double BodyPadding = 16;
    private const double IconSize = 30;

    /// <summary>Identifies the <see cref="Title"/> property.</summary>
    public static readonly DependencyProperty TitleProperty = VisualProps.Register<KpiPanel, string>(nameof(Title), "", VisualProps.Render, (k, _, _) => k.UpdateAutomation(), coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Value"/> property.</summary>
    public static readonly DependencyProperty ValueProperty = VisualProps.Register<KpiPanel, string>(nameof(Value), "", VisualProps.Render, (k, _, _) =>
    {
        k.UpdateAutomation();
        k.OnValueChanged(EventArgs.Empty);
    }, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Caption"/> property.</summary>
    public static readonly DependencyProperty CaptionProperty = VisualProps.Register<KpiPanel, string>(nameof(Caption), "", VisualProps.Render, (k, _, _) => k.UpdateAutomation(), coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Icon"/> property.</summary>
    public static readonly DependencyProperty IconProperty = VisualProps.Register<KpiPanel, string>(nameof(Icon), "", coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Trend"/> property.</summary>
    public static readonly DependencyProperty TrendProperty = VisualProps.Register<KpiPanel, decimal?>(nameof(Trend), null, VisualProps.Render, (k, _, _) => k.UpdateAutomation());

    /// <summary>Identifies the <see cref="TrendFormat"/> property.</summary>
    public static readonly DependencyProperty TrendFormatProperty = VisualProps.Register<KpiPanel, string>(nameof(TrendFormat), "0.##", validate: IsValidTrendFormat);

    /// <summary>Identifies the <see cref="Tone"/> property.</summary>
    public static readonly DependencyProperty ToneProperty = VisualProps.Register<KpiPanel, KpiTone>(nameof(Tone), KpiTone.Primary);

    /// <summary>Identifies the <see cref="AccentPosition"/> property.</summary>
    public static readonly DependencyProperty AccentPositionProperty = VisualProps.Register<KpiPanel, KpiAccentPosition>(nameof(AccentPosition), KpiAccentPosition.None);

    /// <summary>Identifies the <see cref="Visual"/> property.</summary>
    public static readonly DependencyProperty VisualProperty = VisualProps.Register<KpiPanel, KpiVisual>(nameof(Visual), KpiVisual.None);

    /// <summary>Identifies the <see cref="SparklineValues"/> property.</summary>
    public static readonly DependencyProperty SparklineValuesProperty = VisualProps.Register<KpiPanel, double[]>(nameof(SparklineValues), Array.Empty<double>(), VisualProps.Render,
        (k, _, _) => k.UpdateAutomation(), v => v is null || v.All(double.IsFinite), (_, v) => v is null ? Array.Empty<double>() : (double[])v.Clone());

    /// <summary>Identifies the <see cref="ProgressValue"/> property.</summary>
    public static readonly DependencyProperty ProgressValueProperty = VisualProps.Register<KpiPanel, double>(nameof(ProgressValue), 0d, validate: IsAmount);

    /// <summary>Identifies the <see cref="Maximum"/> property.</summary>
    public static readonly DependencyProperty MaximumProperty = VisualProps.Register<KpiPanel, double>(nameof(Maximum), 100d, validate: v => IsAmount(v) && v > 0);

    /// <summary>Identifies the <see cref="Clickable"/> property.</summary>
    public static readonly DependencyProperty ClickableProperty = VisualProps.Register<KpiPanel, bool>(nameof(Clickable), false, VisualProps.Render, (k, _, v) =>
    {
        k.Focusable = v;
        k.Cursor = v ? Cursors.Hand : null;
    });

    /// <summary>Identifies the <see cref="SampleSummaryText"/> property.</summary>
    public static readonly DependencyProperty SampleSummaryTextProperty = VisualProps.Register<KpiPanel, string>(nameof(SampleSummaryText), null, VisualProps.None, (k, _, _) => k.UpdateAutomation());

    /// <summary>Identifies the <see cref="SamplesSummaryText"/> property.</summary>
    public static readonly DependencyProperty SamplesSummaryTextProperty = VisualProps.Register<KpiPanel, string>(nameof(SamplesSummaryText), null, VisualProps.None, (k, _, _) => k.UpdateAutomation());

    /// <summary>Identifies the <see cref="NoSamplesText"/> property.</summary>
    public static readonly DependencyProperty NoSamplesTextProperty = VisualProps.Register<KpiPanel, string>(nameof(NoSamplesText), null, VisualProps.None, (k, _, _) => k.UpdateAutomation());

    private ChartSeries _chartSeries;
    private bool _iconHot;
    private bool _iconPressed;
    private Rect _iconBounds = Rect.Empty;

    static KpiPanel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(KpiPanel), new FrameworkPropertyMetadata(typeof(KpiPanel)));
        FocusableProperty.OverrideMetadata(typeof(KpiPanel), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes an empty metric card with no visual, no accent, and card activation disabled.</summary>
    public KpiPanel()
    {
        UpdateAutomation();
    }

    #region Events

    /// <summary>Occurs after the displayed Value changes. Assigning the same text does not raise the event.</summary>
    [Category("Property Changed"), Description("Occurs after the displayed Value changes.")]
    public event EventHandler ValueChanged;

    /// <summary>Occurs when the visible icon is activated with the pointer or keyboard.</summary>
    [Category("Action"), Description("Occurs when the icon is activated, independently of the card Click event.")]
    public event EventHandler IconClick;

    /// <summary>Raises ValueChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);

    /// <summary>Raises IconClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnIconClick(EventArgs e) => IconClick?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets the plain-text metric title. The default is an empty string.</summary>
    [Category("Appearance"), DefaultValue(""), Localizable(true), Bindable(true), Description("Plain-text metric title.")]
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Gets or sets the already formatted metric text. The default is an empty string.</summary>
    [Category("Appearance"), DefaultValue(""), Localizable(true), Bindable(true), Description("Already formatted metric text. Changing it raises ValueChanged.")]
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Gets or sets optional plain-text detail below the metric. The default is an empty string.</summary>
    [Category("Appearance"), DefaultValue(""), Localizable(true), Bindable(true), Description("Optional wrapping plain-text detail below the metric.")]
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }

    /// <summary>Gets or sets an icon image source or file path, file URL or data URI. Empty hides the icon button.</summary>
    [Category("Appearance"), DefaultValue(""), Localizable(true), Description("Icon image source or file path, file URL or data URI. Empty hides the icon button.")]
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>Gets or sets a signed trend, or null to hide the trend. The default is null.</summary>
    [Category("Data"), DefaultValue(null), Bindable(true), Description("Signed decimal trend. Null hides it; positive, negative, and zero values use distinct markers.")]
    public decimal? Trend { get => (decimal?)GetValue(TrendProperty); set => SetValue(TrendProperty, value); }

    /// <summary>Gets or sets the .NET numeric format for Trend. The default is "0.##".</summary>
    [Category("Appearance"), DefaultValue("0.##"), Localizable(true), Description(".NET numeric format for the signed Trend, evaluated using the current culture.")]
    public string TrendFormat { get => (string)GetValue(TrendFormatProperty); set => SetValue(TrendFormatProperty, value); }

    /// <summary>Gets or sets the semantic accent and visual color. The default is Primary.</summary>
    [Category("Appearance"), DefaultValue(KpiTone.Primary), Description("Semantic theme color for the accent and visual; trend direction colors are independent.")]
    public KpiTone Tone { get => (KpiTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Gets or sets accent placement. The default is None. Left becomes the leading edge in right-to-left layout.</summary>
    [Category("Appearance"), DefaultValue(KpiAccentPosition.None), Description("Accent along the top or leading edge, or none. Left is mirrored in right-to-left layout.")]
    public KpiAccentPosition AccentPosition { get => (KpiAccentPosition)GetValue(AccentPositionProperty); set => SetValue(AccentPositionProperty, value); }

    /// <summary>Gets or sets the compact visual below the metric. The default is None.</summary>
    [Category("Appearance"), DefaultValue(KpiVisual.None), Description("Optional sparkline or progress bar below the metric. Switching modes retains their data.")]
    public KpiVisual Visual { get => (KpiVisual)GetValue(VisualProperty); set => SetValue(VisualProperty, value); }

    /// <summary>Gets or sets an observable ChartSeries used by the compact sparkline; null uses SparklineValues.</summary>
    [DefaultValue(null), Category("Data"), Description("Gets or sets a shared ChartSeries projected into the compact sparkline; null uses SparklineValues.")]
    public ChartSeries ChartSeries
    {
        get => _chartSeries;
        set
        {
            if (ReferenceEquals(_chartSeries, value))
            {
                return;
            }

            if (_chartSeries is not null)
            {
                _chartSeries.ModelChanged -= ChartSeriesChanged;
            }

            _chartSeries = value;
            if (_chartSeries is not null)
            {
                _chartSeries.ModelChanged += ChartSeriesChanged;
            }

            UpdateAutomation();
            InvalidateVisual();
        }
    }

    /// <summary>Gets a copy of the finite sparkline samples, or replaces them. Null clears the samples.</summary>
    [Category("Data"), Bindable(true), MergableProperty(false), Description("Finite samples in chronological order. Assign a new array to update the existing sparkline.")]
    public double[] SparklineValues
    {
        get => (double[])((double[])GetValue(SparklineValuesProperty)).Clone();
        set => SetValue(SparklineValuesProperty, value);
    }

    /// <summary>Gets or sets the nonnegative absolute progress amount. The default is zero.</summary>
    [Category("Data"), DefaultValue(0d), Bindable(true), Description("Nonnegative absolute progress. Values above Maximum are retained but the visible fill is capped.")]
    public double ProgressValue { get => (double)GetValue(ProgressValueProperty); set => SetValue(ProgressValueProperty, value); }

    /// <summary>Gets or sets the positive finite progress capacity. The default is 100.</summary>
    [Category("Behavior"), DefaultValue(100d), Description("Positive finite capacity used to scale ProgressValue.")]
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    /// <summary>Gets or sets whether the card surface raises Click (and becomes focusable). The default is false.</summary>
    [Category("Behavior"), DefaultValue(false), Description("Enables card Click activation and keyboard focus. The icon remains independently interactive.")]
    public bool Clickable { get => (bool)GetValue(ClickableProperty); set => SetValue(ClickableProperty, value); }

    /// <summary>Gets or sets the localized override for the "{0} sample. Latest value: {1}." text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} sample. Latest value: {1}.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string SampleSummaryText { get => (string)GetValue(SampleSummaryTextProperty); set => SetValue(SampleSummaryTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "{0} samples. Latest value: {1}." text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} samples. Latest value: {1}.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string SamplesSummaryText { get => (string)GetValue(SamplesSummaryTextProperty); set => SetValue(SamplesSummaryTextProperty, value); }

    /// <summary>Gets or sets the localized override for the "No samples." text.</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “No samples.”. Null selects the built-in text; an empty string suppresses the caption.")]
    public string NoSamplesText { get => (string)GetValue(NoSamplesTextProperty); set => SetValue(NoSamplesTextProperty, value); }

    #endregion

    #region Methods

    /// <summary>Restores the default empty sparkline sample array.</summary>
    public void ResetSparklineValues() => SparklineValues = null;

    #endregion

    #region Implementation

    private static bool IsAmount(double value) => double.IsFinite(value) && value >= 0;

    private static bool IsValidTrendFormat(string format)
    {
        if (format is null)
        {
            return false;
        }

        try
        {
            _ = 0m.ToString(format, CultureInfo.CurrentCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void ChartSeriesChanged(object sender, EventArgs e)
    {
        UpdateAutomation();
        InvalidateVisual();
    }

    internal static Color ToneColor(DependencyObject e, KpiTone tone) => tone switch
    {
        KpiTone.Neutral => ModernTheme.Get(e, "KpiPanel.Neutral", "#94A3B8", "#8A96AB"),
        KpiTone.Success => ModernTheme.Get(e, "KpiPanel.Success", "#00AE60", "#22C77F"),
        KpiTone.Warning => ModernTheme.Get(e, "KpiPanel.Warning", "#F59A23", "#F5A83F"),
        KpiTone.Danger => ModernTheme.Get(e, "KpiPanel.Danger", "#EF3340", "#F25C6A"),
        _ => ModernTheme.Get(e, "KpiPanel.Primary", "#4F46E5", "#7C75FF"),
    };

    private VisualFont TitleFont => VisualPaint.MonoFont(10);

    private VisualFont ValueFont => UIFont(30);

    private VisualFont CaptionFont => UIFont(12);

    /// <summary>The formatted trend with its direction marker, or null.</summary>
    internal string TrendText => Trend is decimal trend
        ? (trend > 0 ? "▲ " : trend < 0 ? "▼ " : "— ") + trend.ToString(TrendFormat, CultureInfo.CurrentCulture)
        : null;

    /// <summary>The bounds of the icon button (empty when there is no icon).</summary>
    internal Rect IconBounds => _iconBounds;

    private double[] VisualSamples => ChartSeries is null ? (double[])GetValue(SparklineValuesProperty) : [.. ChartData.Points(ChartSeries, null).Select(p => p.Value)];

    private void UpdateAutomation()
    {
        string trend = Trend is decimal t ? t.ToString(TrendFormat, CultureInfo.CurrentCulture) : "";
        AutomationProperties.SetName(this, string.Join(". ", new[] { Title, Value, trend, Caption }.Where(s => !string.IsNullOrEmpty(s))));
        double[] samples = VisualSamples;
        AutomationProperties.SetHelpText(this, samples.Length == 0
            ? ControlText.Get("KpiPanelDefaultNoSamplesText", NoSamplesText)
            : VisualPaint.Format(samples.Length == 1 ? ControlText.Get("KpiPanelDefaultSampleSummaryText", SampleSummaryText) : ControlText.Get("KpiPanelDefaultSamplesSummaryText", SamplesSummaryText),
                samples.Length, samples[^1].ToString(CultureInfo.CurrentCulture)));
    }

    protected override Size MeasureOverride(Size constraint) => new(
        double.IsInfinity(constraint.Width) ? 270 : Math.Min(270, constraint.Width),
        double.IsInfinity(constraint.Height) ? 160 : Math.Min(160, constraint.Height));

    protected override void Paint(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        Rect card = new(0, 0, w, h);
        Color tone = ToneColor(this, Tone);
        Color border = ShowFocus ? ToneColor(this, KpiTone.Primary) : ModernTheme.Get(this, "KpiPanel.Border", "#DDE3EF", "#353B48");
        Color background = ModernTheme.Get(this, "KpiPanel.Background", "#FFFFFF", "#1E222A");

        // The 1 pixel border, widened to 3 pixels in the tone color on the accent edge.
        dc.PushClip(VisualPaint.RoundRect(card, 10));
        dc.DrawRectangle(ModernTheme.Brush(border), null, card);
        Rect inner = new(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2));
        switch (AccentPosition)
        {
            case KpiAccentPosition.Top:
                dc.DrawRectangle(ModernTheme.Brush(tone), null, new Rect(0, 0, w, 3));
                inner = new Rect(1, 3, Math.Max(0, w - 2), Math.Max(0, h - 4));
                break;
            case KpiAccentPosition.Left:
                dc.DrawRectangle(ModernTheme.Brush(tone), null, new Rect(0, 0, 3, h));
                inner = new Rect(3, 1, Math.Max(0, w - 4), Math.Max(0, h - 2));
                break;
        }

        VisualPaint.FillRound(dc, background, inner, 9);
        dc.Pop();

        double top = BodyPadding + (AccentPosition == KpiAccentPosition.Top ? 2 : 0);
        double left = BodyPadding + (AccentPosition == KpiAccentPosition.Left ? 2 : 0);
        double right = w - BodyPadding;
        double width = Math.Max(0, right - left);
        double y = top;
        Color muted = ModernTheme.Get(this, "KpiPanel.Muted", "#8390A8", "#8D99AE");
        Color text = ModernTheme.Get(this, "KpiPanel.Text", "#14213A", "#E6EAF2");

        // Header: title and icon button.
        bool hasIcon = Icon.Length > 0;
        if (Title.Length > 0 || hasIcon)
        {
            double headerHeight = hasIcon ? IconSize : Math.Ceiling(VisualPaint.LineHeight(this, TitleFont));
            _iconBounds = hasIcon ? new Rect(right - IconSize, y, IconSize, IconSize) : Rect.Empty;
            VisualPaint.Text(dc, this, Title, TitleFont, new Rect(left, y, Math.Max(0, width - (hasIcon ? IconSize + 8 : 0)), headerHeight), muted);
            if (hasIcon)
            {
                Color iconBack = ModernTheme.Get(this, "KpiPanel.IconBack", "#EEF0FF", "#2D2A5A");
                if (_iconHot)
                {
                    iconBack = VisualPaint.Mix(tone, iconBack, _iconPressed ? 0.25 : 0.12);
                }

                VisualPaint.FillRound(dc, iconBack, _iconBounds, 7);
                Rect image = _iconBounds;
                image.Inflate(-6, -6);
                if (!VisualPaint.DrawIcon(dc, Icon, image, tone, visual: this))
                {
                    // An unresolved theme icon: a small bar-chart glyph in the tone color.
                    Brush brush = ModernTheme.Brush(tone);
                    double bx = _iconBounds.X + 9, by = _iconBounds.Bottom - 9;
                    dc.DrawRectangle(brush, null, new Rect(bx, by - 6, 3, 6));
                    dc.DrawRectangle(brush, null, new Rect(bx + 5, by - 11, 3, 11));
                    dc.DrawRectangle(brush, null, new Rect(bx + 10, by - 8, 3, 8));
                }
            }

            y += headerHeight + 6;
        }
        else
        {
            _iconBounds = Rect.Empty;
        }

        // Metric: value and trend.
        Size valueSize = VisualPaint.Measure(this, Value, ValueFont);
        string trend = TrendText;
        Size trendSize = trend is null ? default : VisualPaint.Measure(this, trend, CaptionFont);
        double metricHeight = Math.Ceiling(Math.Max(valueSize.Height, trendSize.Height));
        double valueWidth = Math.Max(0, Math.Min(Math.Ceiling(valueSize.Width) + 2, width - (trend is null ? 0 : trendSize.Width + 8)));
        Rect valueBounds = new(left, y, valueWidth, metricHeight);
        VisualPaint.Text(dc, this, Value, ValueFont, valueBounds, text);
        if (trend is not null)
        {
            Color trendColor = Trend > 0 ? ModernTheme.Get(this, "KpiPanel.Success", "#00AE60", "#22C77F")
                : Trend < 0 ? ModernTheme.Get(this, "KpiPanel.Danger", "#EF3340", "#F25C6A")
                : ModernTheme.Get(this, "KpiPanel.Neutral", "#94A3B8", "#8A96AB");
            VisualPaint.Text(dc, this, trend, CaptionFont, new Rect(valueBounds.Right + 8, y, Math.Ceiling(trendSize.Width) + 2, metricHeight), trendColor);
        }

        y += metricHeight + 6;
        if (Caption.Length > 0)
        {
            y += VisualPaint.Wrapped(dc, this, Caption, CaptionFont, new Rect(left, y, width, 1000), muted) + 6;
        }

        double bottom = h - BodyPadding;
        switch (Visual)
        {
            case KpiVisual.Sparkline:
                {
                    double height = Math.Min(40, Math.Max(0, bottom - y));
                    SparklineChartType type = SparklineChartType.Area;
                    bool smooth = false;
                    Color color = tone;
                    if (ChartSeries is { } series)
                    {
                        type = series.ChartType == ChartType.Area ? SparklineChartType.Area
                            : series.ChartType is ChartType.Bar or ChartType.Column ? SparklineChartType.Bar : SparklineChartType.Line;
                        smooth = series.Smooth;
                        if (series.Color.A != 0)
                        {
                            color = series.Color;
                        }
                    }

                    Sparkline.PaintSparkline(dc, this, new Rect(left, y, width, height), VisualSamples, type, color, 2, true, null, null, null, smooth);
                    break;
                }

            case KpiVisual.ProgressBar:
                {
                    Rect track = new(left, y, width, 6);
                    VisualPaint.FillRound(dc, ModernTheme.Get(this, "KpiPanel.Track", "#E9EDF5", "#343A46"), track, 3);
                    double fraction = Maximum > 0 && ProgressValue > 0 ? Math.Min(1, ProgressValue / Maximum) : 0;
                    double fill = Math.Round(width * fraction);
                    if (fill > 0)
                    {
                        VisualPaint.FillRound(dc, tone, new Rect(left, y, fill, 6), 3);
                    }

                    break;
                }

            case KpiVisual.Gauge:
                {
                    double height = Math.Min(72, Math.Max(0, bottom - y));
                    RadialGauge.PaintGauge(dc, this, new Rect(left, y, width, height), RadialGauge.FractionOf(ProgressValue, 0, Maximum), 180, 180, 8,
                        RadialGauge.ToneColor(this, (MeterTone)Enum.Parse(typeof(MeterTone), Tone.ToString())), true, null, null);
                    break;
                }
        }
    }

    private void Activate()
    {
        if (IsEnabled && Clickable)
        {
            OnClick(EventArgs.Empty);
        }
    }

    private void ActivateIcon()
    {
        if (IsEnabled && Icon.Length != 0)
        {
            OnIconClick(EventArgs.Empty);
        }
    }

    /// <summary>Activates the icon as a click would.</summary>
    internal void PerformIconClick() => ActivateIcon();

    protected override object HitTestPart(Point point) => !_iconBounds.IsEmpty && _iconBounds.Contains(point) ? "icon" : null;

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
        _iconHot = newPart is not null;
        Cursor = _iconHot || Clickable ? Cursors.Hand : null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
        {
            return;
        }

        _iconPressed = !_iconBounds.IsEmpty && _iconBounds.Contains(e.GetPosition(this));
        if (_iconPressed)
        {
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }
        else if (Clickable)
        {
            BeginPress();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_iconPressed)
        {
            _iconPressed = false;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (_iconBounds.Contains(e.GetPosition(this)))
            {
                ActivateIcon();
            }

            e.Handled = true;
            return;
        }

        if (EndPress(e))
        {
            e.Handled = true;
            Activate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Space && Clickable)
        {
            e.Handled = true;
            Activate();
        }
    }

    #endregion
}
