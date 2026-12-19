// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Displays read-only capacity usage with labels, semantic thresholds, and optional stacked segments.
/// </summary>
/// <remarks>
/// Value and all threshold and segment amounts use absolute units. Maximum determines the fill scale only.
/// Values above Maximum remain available as data and text, while the fill is capped at 100 percent.
/// Segments partition Value in collection order; any remainder uses the active threshold tone.
/// The header shows the label (left) and the value text (right, 70% opacity), 4 pixels above a rounded track;
/// hovering a segment shows its label as a tooltip.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// var meter = new MeterBar { Label = "Memory", Maximum = 384, Value = 312.3, Format = "{0:N1} / {1:N0} GB" };
/// meter.Thresholds.Add(new MeterThreshold(300, MeterTone.Warning));
/// meter.Thresholds.Add(new MeterThreshold(360, MeterTone.Danger));
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Value))]
[DefaultEvent(nameof(ValueChanged))]
[Description("Read-only capacity meter with a label, value text, tone thresholds, and stacked segments.")]
[System.Windows.Markup.ContentProperty(nameof(Segments))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class MeterBar : VisualControl
{
    private const double LabelGap = 4;

    /// <summary>Identifies the <see cref="Value"/> property.</summary>
    public static readonly DependencyProperty ValueProperty = VisualProps.Register<MeterBar, double>(nameof(Value), 0d, VisualProps.Render, (m, o, n) => m.OnValueChanged(o, n), IsAmount, bindsTwoWay: false);

    /// <summary>Identifies the <see cref="Maximum"/> property.</summary>
    public static readonly DependencyProperty MaximumProperty = VisualProps.Register<MeterBar, double>(nameof(Maximum), 100d, VisualProps.Render, validate: v => IsAmount(v) && v > 0);

    /// <summary>Identifies the <see cref="Label"/> property.</summary>
    public static readonly DependencyProperty LabelProperty = VisualProps.Register<MeterBar, string>(nameof(Label), "", VisualProps.Measure, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="ValueText"/> property (the override; empty generates the text).</summary>
    public static readonly DependencyProperty ValueTextProperty = VisualProps.Register<MeterBar, string>(nameof(ValueText), "", VisualProps.Measure, coerce: (_, v) => v ?? "");

    /// <summary>Identifies the <see cref="Format"/> property.</summary>
    public static readonly DependencyProperty FormatProperty = VisualProps.Register<MeterBar, string>(nameof(Format), "{0:N0} / {1:N0}", VisualProps.Measure, validate: IsValidFormat);

    /// <summary>Identifies the <see cref="BarHeight"/> property.</summary>
    public static readonly DependencyProperty BarHeightProperty = VisualProps.Register<MeterBar, int>(nameof(BarHeight), 6, VisualProps.Measure, validate: v => v >= 1);

    /// <summary>Identifies the <see cref="Animated"/> property.</summary>
    public static readonly DependencyProperty AnimatedProperty = VisualProps.Register<MeterBar, bool>(nameof(Animated), false);

    private readonly VisualAnimation _animation;
    private double _animationFrom;

    static MeterBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MeterBar), new FrameworkPropertyMetadata(typeof(MeterBar)));
    }

    /// <summary>Initializes an empty meter with a maximum of 100 and a six-pixel bar.</summary>
    public MeterBar()
    {
        _animation = new VisualAnimation(this, 180);
        Thresholds.Changed += (_, _) => InvalidateVisual();
        Segments.Changed += (_, _) => InvalidateVisual();
    }

    #region Events

    /// <summary>Occurs after Value changes, before ThresholdCrossed notifications.</summary>
    [Category("Property Changed")]
    [Description("Occurs when Value changes, before any threshold crossing events.")]
    public event EventHandler ValueChanged;

    /// <summary>Occurs once for each absolute threshold crossed in either direction by a Value change.</summary>
    /// <remarks>Crossings are raised in traversal order: ascending for increases, descending for decreases.</remarks>
    [Category("Behavior")]
    [Description("Occurs for each absolute threshold crossed when Value changes, in traversal order.")]
    public event EventHandler<MeterThresholdEventArgs> ThresholdCrossed;

    /// <summary>Raises ValueChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnValueChanged(EventArgs e) => ValueChanged?.Invoke(this, e);

    /// <summary>Raises ThresholdCrossed for one boundary.</summary>
    /// <param name="e">Snapshot of the crossed boundary and the old and new usage.</param>
    protected virtual void OnThresholdCrossed(MeterThresholdEventArgs e) => ThresholdCrossed?.Invoke(this, e);

    #endregion

    #region Properties

    /// <summary>Gets or sets absolute usage. The default is 0. Usage may exceed Maximum.</summary>
    /// <exception cref="ArgumentException">The value is negative or not finite.</exception>
    [Category("Behavior"), Description("Absolute usage. May exceed Maximum; the visible fill is capped at full capacity.")]
    [DefaultValue(0d), Bindable(true)]
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Gets or sets the positive capacity used to scale the bar. The default is 100.</summary>
    /// <exception cref="ArgumentException">The value is not finite or is not positive.</exception>
    [Category("Behavior"), Description("Positive capacity used to scale the fill. Does not change absolute threshold boundaries.")]
    [DefaultValue(100d)]
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    /// <summary>Gets or sets the label above the bar. The default is an empty string.</summary>
    [Category("Appearance"), Description("Plain-text label identifying the capacity being measured.")]
    [DefaultValue(""), Localizable(true), Bindable(true)]
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    /// <summary>Gets the displayed value text, or sets an explicit override.</summary>
    /// <remarks>An empty override generates the text from Format, Value and Maximum.</remarks>
    [Category("Appearance"), Description("Value text override. Leave empty to generate text from Format, Value, and Maximum.")]
    [Localizable(true), Bindable(true)]
    public string ValueText
    {
        get
        {
            string text = (string)GetValue(ValueTextProperty);
            return text.Length == 0 ? string.Format(CultureInfo.CurrentCulture, Format, Value, Maximum) : text;
        }

        set => SetValue(ValueTextProperty, value);
    }

    /// <summary>Restores automatic value text generated from Format.</summary>
    public void ResetValueText() => ValueText = "";

    /// <summary>Gets or sets the composite format for automatic value text. The default is "{0:N0} / {1:N0}".</summary>
    /// <remarks>{0} is Value and {1} is Maximum.</remarks>
    [Category("Appearance"), Description("Composite format for automatic value text: {0} = Value, {1} = Maximum.")]
    [DefaultValue("{0:N0} / {1:N0}"), Localizable(true)]
    public string Format { get => (string)GetValue(FormatProperty); set => SetValue(FormatProperty, value); }

    /// <summary>Gets absolute tone boundaries. The highest matching From wins; equal boundaries use the last item.</summary>
    [Category("Behavior"), Description("Absolute tone boundaries, in the same units as Value. Highest matching From wins.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), MergableProperty(false)]
    public MeterThresholdCollection Thresholds { get; } = new MeterThresholdCollection();

    /// <summary>Gets the named, colored portions stacked within Value, in collection order.</summary>
    [Category("Appearance"), Description("Named portions of Value, stacked in collection order and clipped to the visible total.")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), MergableProperty(false)]
    public MeterSegmentCollection Segments { get; } = new MeterSegmentCollection();

    /// <summary>Gets or sets the bar thickness in pixels. The default is 6.</summary>
    [Category("Appearance"), Description("Thickness of the capacity bar in pixels.")]
    [DefaultValue(6)]
    public int BarHeight { get => (int)GetValue(BarHeightProperty); set => SetValue(BarHeightProperty, value); }

    /// <summary>Gets or sets whether fill changes animate. The default is false.</summary>
    /// <remarks>Disabled client area animations (SystemParameters.ClientAreaAnimation) skip the transition.</remarks>
    [Category("Behavior"), Description("Animates fill changes, respecting the reduced-motion preference.")]
    [DefaultValue(false)]
    public bool Animated { get => (bool)GetValue(AnimatedProperty); set => SetValue(AnimatedProperty, value); }

    /// <summary>Gets the active threshold tone, or Primary when no threshold matches.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public MeterTone CurrentTone => Thresholds.Where(t => t.From <= Value).OrderBy(t => t.From).LastOrDefault()?.Tone ?? MeterTone.Primary;

    #endregion

    #region Implementation

    private static bool IsAmount(double amount) => double.IsFinite(amount) && amount >= 0;

    private static bool IsValidFormat(string format)
    {
        if (format is null)
        {
            return false;
        }

        try
        {
            _ = string.Format(CultureInfo.CurrentCulture, format, 0d, 100d);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void OnValueChanged(double old, double value)
    {
        // Snapshot boundaries before raising user callbacks, which may edit the collection.
        MeterThresholdEventArgs[] crossed = Thresholds
            .Where(t => value > old ? old < t.From && t.From <= value : value < t.From && t.From <= old)
            .OrderBy(t => value > old ? t.From : -t.From)
            .Select(t => new MeterThresholdEventArgs(t.From, t.Tone, old, value)).ToArray();
        if (Animated)
        {
            _animationFrom = _animation.IsRunning ? _animation.Interpolate(_animationFrom, old) : old;
            _animation.Start();
        }

        InvalidateMeasure();
        OnValueChanged(EventArgs.Empty);
        foreach (MeterThresholdEventArgs crossing in crossed)
        {
            OnThresholdCrossed(crossing);
        }
    }

    internal static Color ToneColor(DependencyObject e, MeterTone tone) => tone switch
    {
        MeterTone.Neutral => ModernTheme.Get(e, "MeterBar.Neutral", "#94A3B8", "#8A96AB"),
        MeterTone.Success => ModernTheme.Get(e, "MeterBar.Success", "#16C784", "#22C77F"),
        MeterTone.Warning => ModernTheme.Get(e, "MeterBar.Warning", "#F59A23", "#F5A83F"),
        MeterTone.Danger => ModernTheme.Get(e, "MeterBar.Danger", "#EF3340", "#F25C6A"),
        _ => ModernTheme.Get(e, "MeterBar.Primary", "#4F46E5", "#7C75FF"),
    };

    private double DisplayedValue => _animation.IsRunning ? _animation.Interpolate(_animationFrom, Value) : Value;

    private VisualFont Font => ControlFont;

    private double HeaderHeight => Label.Length > 0 || ValueText.Length > 0 ? Math.Ceiling(VisualPaint.LineHeight(this, Font)) : 0;

    /// <summary>The bounds of the track in local coordinates.</summary>
    internal Rect TrackBounds
    {
        get
        {
            double header = HeaderHeight;
            return new Rect(0, header > 0 ? header + LabelGap : 0, ActualWidth, BarHeight);
        }
    }

    /// <summary>The visible portions of the track: segments in order, then the remainder (label null).</summary>
    internal IEnumerable<(Rect Bounds, MeterTone Tone, string Label)> Portions(double value)
    {
        Rect track = TrackBounds;
        double maximum = Maximum, remaining = Math.Min(Math.Max(0, value), maximum), offset = 0;
        Rect Portion(double from, double width) =>
            new(track.Left + (from / maximum * track.Width), track.Top, width / maximum * track.Width, track.Height);

        foreach (MeterSegment segment in Segments)
        {
            double amount = Math.Min(Math.Max(0, segment.Value), remaining);
            yield return (Portion(offset, amount), segment.Tone, segment.Label);
            offset += amount;
            remaining -= amount;
        }

        yield return (Portion(offset, remaining), CurrentTone, null);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double header = HeaderHeight;
        double width = double.IsInfinity(constraint.Width) ? 300 : Math.Max(100, constraint.Width);
        return new Size(width, (header > 0 ? header + LabelGap : 0) + BarHeight);
    }

    protected override void Paint(DrawingContext dc)
    {
        double header = HeaderHeight;
        double width = ActualWidth;
        if (header > 0)
        {
            Color text = VisualPaint.WindowText(this);
            string valueText = ValueText;
            double valueWidth = Math.Min(width, Math.Ceiling(VisualPaint.Measure(this, valueText, Font).Width) + 2);
            VisualPaint.Text(dc, this, Label, Font, new Rect(0, 0, Math.Max(0, width - valueWidth - 8), header), text);
            VisualPaint.Text(dc, this, valueText, Font, new Rect(width - valueWidth, 0, valueWidth, header), VisualPaint.Alpha(text, 0.7), TextAlignment.Right);
        }

        Rect track = TrackBounds;
        double radius = Math.Min(3, track.Height / 2);
        VisualPaint.FillRound(dc, ModernTheme.Get(this, "MeterBar.Track", "#E4E7EF", "#343A46"), track, radius);
        dc.PushClip(VisualPaint.RoundRect(track, radius));
        foreach ((Rect bounds, MeterTone tone, _) in Portions(DisplayedValue))
        {
            if (bounds.Width > 0)
            {
                dc.DrawRectangle(ModernTheme.Brush(ToneColor(this, tone)), null, bounds);
            }
        }

        dc.Pop();
    }

    protected override object HitTestPart(Point point)
    {
        Rect track = TrackBounds;
        if (point.Y < track.Top || point.Y >= track.Bottom)
        {
            return null;
        }

        int index = 0;
        foreach ((Rect bounds, _, string label) in Portions(Value))
        {
            if (label is not null && bounds.Width > 0 && point.X >= bounds.Left && point.X < bounds.Right)
            {
                return index;
            }

            index++;
        }

        return null;
    }

    protected override object GetPartToolTip(object part) =>
        part is int index && index < Segments.Count && Segments[index].Label.Length > 0 ? Segments[index].Label : null;

    protected override void OnHotPartChanged(object oldPart, object newPart)
    {
        // The meter does not paint hover states; only the tooltip follows the hovered segment.
    }

    #endregion
}
