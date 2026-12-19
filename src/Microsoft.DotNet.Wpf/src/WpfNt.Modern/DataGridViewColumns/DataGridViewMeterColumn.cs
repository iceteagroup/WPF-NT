// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Represents a read-only column that shows the numeric cell value as a horizontal bar with an optional caption;
/// the bar color follows <see cref="Thresholds"/>.
/// </summary>
/// <example>
/// <code>
/// var stock = new DataGridViewMeterColumn { DataPropertyName = "Coverage", Maximum = 2, TextMember = "StockText" };
/// stock.Thresholds.Add(new MeterThreshold(0, MeterTone.Danger));
/// stock.Thresholds.Add(new MeterThreshold(1, MeterTone.Success));
/// </code>
/// </example>
[System.Windows.Markup.ContentProperty(nameof(Thresholds))]
public partial class DataGridViewMeterColumn : DataGridViewVisualColumn
{
    /// <summary>Initializes a new meter column.</summary>
    public DataGridViewMeterColumn()
    {
        GridCollectionWatcher.Watch(Thresholds, () => NotifySettingChanged(nameof(Thresholds)));
    }

    /// <summary>Identifies the <see cref="Maximum"/> dependency property.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(DataGridViewMeterColumn), new PropertyMetadata(100d, OnChanged), v => v is double d && double.IsFinite(d) && d > 0);

    /// <summary>Identifies the <see cref="MaximumMember"/> dependency property.</summary>
    public static readonly DependencyProperty MaximumMemberProperty = DependencyProperty.Register(
        nameof(MaximumMember), typeof(string), typeof(DataGridViewMeterColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="TextMember"/> dependency property.</summary>
    public static readonly DependencyProperty TextMemberProperty = DependencyProperty.Register(
        nameof(TextMember), typeof(string), typeof(DataGridViewMeterColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="ShowText"/> dependency property.</summary>
    public static readonly DependencyProperty ShowTextProperty = DependencyProperty.Register(
        nameof(ShowText), typeof(bool), typeof(DataGridViewMeterColumn), new PropertyMetadata(true, OnChanged));

    /// <summary>Identifies the <see cref="BarHeight"/> dependency property.</summary>
    public static readonly DependencyProperty BarHeightProperty = DependencyProperty.Register(
        nameof(BarHeight), typeof(int), typeof(DataGridViewMeterColumn), new PropertyMetadata(5, OnChanged), v => v is int i && i >= 1 && i <= 64);

    /// <summary>Gets or sets the value of a full bar.</summary>
    [DefaultValue(100d), Category("Appearance"), Description("The value of a full bar.")]
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set
        {
            if (!double.IsFinite(value) || value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(MaximumProperty, value);
        }
    }

    /// <summary>Gets or sets the property path of a per-row maximum (overrides <see cref="Maximum"/> when positive).</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of a per-row maximum.")]
    public string MaximumMember
    {
        get => (string)GetValue(MaximumMemberProperty);
        set => SetValue(MaximumMemberProperty, value ?? "");
    }

    /// <summary>Identifies the <see cref="ToneMember"/> dependency property.</summary>
    public static readonly DependencyProperty ToneMemberProperty = DependencyProperty.Register(
        nameof(ToneMember), typeof(string), typeof(DataGridViewMeterColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>
    /// Gets or sets the property path of a per-row tone (a MeterTone, another tone enum or its name), which wins over
    /// <see cref="Thresholds"/> (the web renderer's per-row "tone").
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Property path of a per-row tone.")]
    public string ToneMember
    {
        get => (string)GetValue(ToneMemberProperty);
        set => SetValue(ToneMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets the property path of the caption; empty shows "value / maximum".</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the caption under the bar.")]
    public string TextMember
    {
        get => (string)GetValue(TextMemberProperty);
        set => SetValue(TextMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets whether the caption is shown under the bar.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Whether the caption is shown under the bar.")]
    public bool ShowText
    {
        get => (bool)GetValue(ShowTextProperty);
        set => SetValue(ShowTextProperty, value);
    }

    /// <summary>Gets or sets the bar height in pixels (1 to 64).</summary>
    [DefaultValue(5), Category("Appearance"), Description("Bar height in pixels (1 to 64).")]
    public int BarHeight
    {
        get => (int)GetValue(BarHeightProperty);
        set
        {
            if (value < 1 || value > 64)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(BarHeightProperty, value);
        }
    }

    /// <summary>Gets the value thresholds that select the bar tone (the last one whose From is reached).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public MeterThresholdCollection Thresholds { get; } = new MeterThresholdCollection();

    private protected override Type CellType => typeof(DataGridViewMeterCell);

    private protected override DataGridViewVisualCell CreateCell() => new DataGridViewMeterCell();

    /// <inheritdoc/>
    public override object Clone()
    {
        var clone = (DataGridViewMeterColumn)base.Clone();
        clone.Maximum = Maximum;
        clone.MaximumMember = MaximumMember;
        clone.TextMember = TextMember;
        clone.ShowText = ShowText;
        clone.BarHeight = BarHeight;
        clone.ToneMember = ToneMember;
        foreach (MeterThreshold item in Thresholds)
        {
            clone.Thresholds.Add(new MeterThreshold(item.From, item.Tone));
        }

        return clone;
    }

    /// <summary>The tone of a value: the last threshold (by From) whose From is reached, else primary.</summary>
    internal MeterTone ToneOf(double value) =>
        Thresholds.Where(t => t.From <= value).OrderBy(t => t.From).LastOrDefault()?.Tone ?? MeterTone.Primary;

    private (double Value, double Max, string Text) Data(GridVisualContext c)
    {
        double value = GridVisualData.Number(c.Value);
        double max = GridVisualData.Number(c.Member(MaximumMember), Maximum);
        if (max <= 0)
        {
            max = Maximum;
        }

        string text = !ShowText ? ""
            : TextMember.Length > 0 ? GridVisualData.Text(c.Member(TextMember))
            : string.Format(CultureInfo.CurrentCulture, "{0:N1} / {1:N1}", value, max);
        return (value, max, text);
    }

    internal override Size MeasureCell(GridVisualContext c)
    {
        (_, _, string text) = Data(c);
        (Typeface detail, double detailSize) = GridVisualPaint.Detail(c.Cell);
        double width = Math.Max(60, GridVisualPaint.Width(c.Cell, text, detail, detailSize));
        return new Size(width, BarHeight + (text.Length > 0 ? 3 + GridVisualPaint.LineHeight(c.Cell, detail, detailSize) : 0));
    }

    internal override void RenderCell(DrawingContext dc, GridVisualContext c)
    {
        (double value, double max, string text) = Data(c);
        double ratio = max > 0 && double.IsFinite(value) ? Math.Clamp(value / max, 0, 1) : 0;

        (Typeface detail, double detailSize) = GridVisualPaint.Detail(c.Cell);
        double detailHeight = GridVisualPaint.LineHeight(c.Cell, detail, detailSize);
        int bar = BarHeight;
        double total = bar + (text.Length > 0 ? 3 + detailHeight : 0);
        double y = Math.Round(c.Bounds.Y + ((c.Bounds.Height - total) / 2));
        var track = new Rect(c.Bounds.X, y, c.Bounds.Width, bar);
        double radius = Math.Min(3, bar / 2.0);
        Color trackColor = GridVisualPaint.Track(c.Cell);
        ModernDraw.RoundedRect(dc, ModernTheme.Brush(trackColor), null, track, radius);
        double fill = Math.Round(track.Width * ratio);
        if (fill > 0)
        {
            Color color = GridVisualPaint.Tone(c.Cell, GridVisualData.Tone(c.Member(ToneMember), ToneOf(value)).ToString());

            // The fill is clipped by the rounded track (overflow: hidden).
            dc.PushClip(ModernDraw.RoundedRect(track, radius, radius, radius, radius));
            dc.DrawRectangle(ModernTheme.Brush(c.Enabled ? color : ModernTheme.WithOpacity(color, 0.5)), null, new Rect(track.X, track.Y, fill, bar));
            dc.Pop();
        }

        if (text.Length > 0)
        {
            GridVisualPaint.Text(dc, c.Cell, text, detail, detailSize, GridVisualPaint.Neutral(c.Cell), new Rect(c.Bounds.X, y + bar + 3, c.Bounds.Width, detailHeight));
        }
    }
}

/// <summary>The cell of a <see cref="DataGridViewMeterColumn"/>.</summary>
[System.ComponentModel.ToolboxItem(false)]
public class DataGridViewMeterCell : DataGridViewVisualCell
{
}

/// <summary>Calls back on changes of a collection and of its items (INotifyCollectionChanged / INotifyPropertyChanged).</summary>
internal static class GridCollectionWatcher
{
    internal static void Watch(object collection, Action changed)
    {
        void ItemChanged(object sender, PropertyChangedEventArgs e) => changed();

        if (collection is System.Collections.IEnumerable items)
        {
            foreach (object item in items)
            {
                if (item is INotifyPropertyChanged npc)
                {
                    npc.PropertyChanged += ItemChanged;
                }
            }
        }

        if (collection is INotifyCollectionChanged ncc)
        {
            ncc.CollectionChanged += (s, e) =>
            {
                foreach (object item in e.OldItems ?? (System.Collections.IList)Array.Empty<object>())
                {
                    if (item is INotifyPropertyChanged npc)
                    {
                        npc.PropertyChanged -= ItemChanged;
                    }
                }

                foreach (object item in e.NewItems ?? (System.Collections.IList)Array.Empty<object>())
                {
                    if (item is INotifyPropertyChanged npc)
                    {
                        npc.PropertyChanged += ItemChanged;
                    }
                }

                changed();
            };
        }
    }
}
