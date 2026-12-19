// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Represents a read-only column that shows the cell text as a chip (status pill) whose tone comes from the bound
/// item (<see cref="ToneMember"/>) or from <see cref="ToneMap"/>.
/// </summary>
/// <example>
/// <code>
/// var status = new DataGridViewChipColumn { DataPropertyName = "Status", ShowDot = true };
/// status.ToneMap["Shipped"] = ChipTone.Success;
/// status.ToneMap["Overdue"] = ChipTone.Danger;
/// </code>
/// </example>
public partial class DataGridViewChipColumn : DataGridViewVisualColumn
{
    private readonly GridToneMap _toneMap;

    /// <summary>Initializes a new chip column.</summary>
    public DataGridViewChipColumn()
    {
        _toneMap = new GridToneMap(() => NotifySettingChanged(nameof(ToneMap)));
    }

    /// <summary>Identifies the <see cref="Variant"/> dependency property.</summary>
    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(ChipVariant), typeof(DataGridViewChipColumn), new PropertyMetadata(ChipVariant.Soft, OnChanged), v => Enum.IsDefined((ChipVariant)v));

    /// <summary>Identifies the <see cref="ShowDot"/> dependency property.</summary>
    public static readonly DependencyProperty ShowDotProperty = DependencyProperty.Register(
        nameof(ShowDot), typeof(bool), typeof(DataGridViewChipColumn), new PropertyMetadata(false, OnChanged));

    /// <summary>Identifies the <see cref="ToneMember"/> dependency property.</summary>
    public static readonly DependencyProperty ToneMemberProperty = DependencyProperty.Register(
        nameof(ToneMember), typeof(string), typeof(DataGridViewChipColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="Closable"/> dependency property.</summary>
    public static readonly DependencyProperty ClosableProperty = DependencyProperty.Register(
        nameof(Closable), typeof(bool), typeof(DataGridViewChipColumn), new PropertyMetadata(false, OnChanged));

    /// <summary>Identifies the <see cref="CloseText"/> dependency property.</summary>
    public static readonly DependencyProperty CloseTextProperty = DependencyProperty.Register(
        nameof(CloseText), typeof(string), typeof(DataGridViewChipColumn), new PropertyMetadata(null, OnChanged));

    /// <summary>Occurs when a chip is clicked (or Enter/Space on the cell).</summary>
    [Category("Action"), Description("Occurs when a chip is clicked.")]
    public event EventHandler<DataGridViewVisualCellEventArgs> ChipClick;

    /// <summary>Occurs when the close button of a closable chip is clicked (or Delete on the cell).</summary>
    [Category("Action"), Description("Occurs when the close button of a chip is clicked.")]
    public event EventHandler<DataGridViewVisualCellEventArgs> ChipClosed;

    /// <summary>Raises <see cref="ChipClick"/>.</summary>
    protected virtual void OnChipClick(DataGridViewVisualCellEventArgs e) => ChipClick?.Invoke(this, e);

    /// <summary>Raises <see cref="ChipClosed"/>.</summary>
    protected virtual void OnChipClosed(DataGridViewVisualCellEventArgs e) => ChipClosed?.Invoke(this, e);

    /// <summary>Gets or sets the chip style: soft (tinted), filled or outline.</summary>
    [DefaultValue(ChipVariant.Soft), Category("Appearance"), Description("Chip style: soft, filled or outline.")]
    public ChipVariant Variant
    {
        get => (ChipVariant)GetValue(VariantProperty);
        set
        {
            GridVisualData.ValidateEnum(value);
            SetValue(VariantProperty, value);
        }
    }

    /// <summary>Gets or sets whether a dot in the tone color precedes the text.</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether a dot precedes the text.")]
    public bool ShowDot
    {
        get => (bool)GetValue(ShowDotProperty);
        set => SetValue(ShowDotProperty, value);
    }

    /// <summary>Gets or sets the property path of the bound item that holds the tone (a ChipTone or its name).</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the bound item that holds the tone.")]
    public string ToneMember
    {
        get => (string)GetValue(ToneMemberProperty);
        set => SetValue(ToneMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets whether chips show a close button (raising <see cref="ChipClosed"/>).</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether chips show a close button.")]
    public bool Closable
    {
        get => (bool)GetValue(ClosableProperty);
        set => SetValue(ClosableProperty, value);
    }

    /// <summary>Gets the tones of cell texts (case insensitive), used when <see cref="ToneMember"/> gives none.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IDictionary<string, ChipTone> ToneMap => _toneMap;

    /// <summary>Gets or sets the accessible text (tooltip) of the close button ("{0}" is the chip text).</summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Accessible text of the close button.")]
    public string CloseText
    {
        get => (string)GetValue(CloseTextProperty);
        set => SetValue(CloseTextProperty, value);
    }

    private protected override Type CellType => typeof(DataGridViewChipCell);

    private protected override DataGridViewVisualCell CreateCell() => new DataGridViewChipCell();

    /// <inheritdoc/>
    public override object Clone()
    {
        var clone = (DataGridViewChipColumn)base.Clone();
        clone.Variant = Variant;
        clone.ShowDot = ShowDot;
        clone.ToneMember = ToneMember;
        clone.Closable = Closable;
        foreach (KeyValuePair<string, ChipTone> pair in ToneMap)
        {
            clone.ToneMap.Add(pair.Key, pair.Value);
        }

        clone.CloseText = CloseText;
        return clone;
    }

    /// <summary>The tone of a cell: <see cref="ToneMember"/>, else <see cref="ToneMap"/>, else neutral.</summary>
    internal ChipTone ToneOf(object value, object item)
    {
        ChipTone tone = ToneMap.TryGetValue(GridVisualData.Text(value), out ChipTone mapped) ? mapped : ChipTone.Neutral;
        return GridVisualData.Tone(GridVisualData.Member(item, ToneMember), tone);
    }

    // Layout of the chip: the pill and the close button (or empty rectangles), as the renderer's inline-flex chip
    // (padding 3/8, border 1, gap 5, a 6 px dot).
    private (Rect Chip, Rect Close) Layout(GridVisualContext c)
    {
        if (string.IsNullOrEmpty(c.Text))
        {
            return (Rect.Empty, Rect.Empty);
        }

        (Typeface typeface, double size) = GridVisualPaint.Chip(c.Cell);
        double text = Math.Ceiling(GridVisualPaint.Width(c.Cell, c.Text, typeface, size));
        double close = Closable ? Math.Ceiling(GridVisualPaint.Width(c.Cell, "×", typeface, size)) : 0;
        double width = 16 + 2 + (ShowDot ? 11 : 0) + text + (Closable ? 5 + close : 0);
        double height = Math.Ceiling(GridVisualPaint.LineHeight(c.Cell, typeface, size)) + 6 + 2;
        width = Math.Min(width, c.Bounds.Width);
        var chip = new Rect(c.Bounds.X, Math.Round(c.Bounds.Y + ((c.Bounds.Height - height) / 2)), Math.Max(0, width), height);
        Rect closeBounds = Closable ? new Rect(chip.Right - 9 - close - 2, chip.Y, close + 6, height) : Rect.Empty;
        return (chip, closeBounds);
    }

    internal override Size MeasureCell(GridVisualContext c)
    {
        if (string.IsNullOrEmpty(c.Text))
        {
            return default;
        }

        (Typeface typeface, double size) = GridVisualPaint.Chip(c.Cell);
        double text = Math.Ceiling(GridVisualPaint.Width(c.Cell, c.Text, typeface, size));
        double close = Closable ? Math.Ceiling(GridVisualPaint.Width(c.Cell, "×", typeface, size)) : 0;
        return new Size(16 + 2 + (ShowDot ? 11 : 0) + text + (Closable ? 5 + close : 0), Math.Ceiling(GridVisualPaint.LineHeight(c.Cell, typeface, size)) + 8);
    }

    internal override void RenderCell(DrawingContext dc, GridVisualContext c)
    {
        (Rect chip, Rect close) = Layout(c);
        if (chip.IsEmpty || chip.Width <= 0)
        {
            return;
        }

        string tone = ToneOf(c.Value, c.Item).ToString();
        Color toneColor = GridVisualPaint.Tone(c.Cell, tone);
        (Color back, Color fore, Color border) = Variant switch
        {
            ChipVariant.Filled => (toneColor, Colors.White, Colors.Transparent),
            ChipVariant.Outline => (Colors.Transparent, toneColor, toneColor),
            _ => (GridVisualPaint.Soft(c.Cell, tone), toneColor, Colors.Transparent),
        };

        if (!c.Enabled)
        {
            back = ModernTheme.WithOpacity(back, 0.5);
            fore = ModernTheme.WithOpacity(fore, 0.5);
            border = ModernTheme.WithOpacity(border, 0.5);
        }

        double radius = chip.Height / 2;
        ModernDraw.RoundedRect(dc, back.A > 0 ? ModernTheme.Brush(back) : null, border.A > 0 ? ModernDraw.Pen(ModernTheme.Brush(border), 1) : null, chip, radius);

        (Typeface typeface, double size) = GridVisualPaint.Chip(c.Cell);
        double x = chip.X + 9;
        double right = Closable ? close.X : chip.Right - 9;
        if (ShowDot)
        {
            dc.DrawEllipse(ModernTheme.Brush(fore), null, new Point(x + 3, chip.Y + (chip.Height / 2)), 3, 3);
            x += 11;
        }

        GridVisualPaint.Text(dc, c.Cell, c.Text, typeface, size, fore, new Rect(x, chip.Y, Math.Max(0, right - x), chip.Height));
        if (Closable)
        {
            if (Equals(c.Cell.HotPartInternal, "close"))
            {
                dc.DrawEllipse(ModernTheme.Brush(ModernTheme.WithOpacity(fore, 0.16)), null, new Point(close.X + (close.Width / 2), close.Y + (close.Height / 2)), 7, 7);
            }

            GridVisualPaint.Text(dc, c.Cell, "×", typeface, size, fore, close, center: true);
        }
    }

    internal override object HitTestCell(GridVisualContext c, Point point)
    {
        (Rect chip, Rect close) = Layout(c);
        return !close.IsEmpty && close.Contains(point) ? "close" : !chip.IsEmpty && chip.Contains(point) ? "chip" : null;
    }

    internal override object PartToolTip(GridVisualContext c, object part) =>
        part is "close" ? string.Format(CultureInfo.CurrentCulture, ControlText.Get("DataGridViewChipColumn.CloseText", CloseText), c.Text) : null;

    internal override bool ActivatePart(DataGridViewVisualCell cell, object part)
    {
        switch (part)
        {
            case "chip" or "default":
            {
                var e = new DataGridViewVisualCellEventArgs(cell);
                OnChipClick(e);
                ExecuteCommand(e);
                return true;
            }

            case "close" when Closable:
            {
                var e = new DataGridViewVisualCellEventArgs(cell);
                OnChipClosed(e);
                ExecuteCommand(e);
                return true;
            }

            default:
                return false;
        }
    }
}

/// <summary>The cell of a <see cref="DataGridViewChipColumn"/>.</summary>
[System.ComponentModel.ToolboxItem(false)]
public class DataGridViewChipCell : DataGridViewVisualCell
{
}

/// <summary>The case-insensitive text-to-tone map of a chip column; changes re-render the column.</summary>
internal sealed class GridToneMap : IDictionary<string, ChipTone>
{
    private readonly Dictionary<string, ChipTone> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action _changed;

    internal GridToneMap(Action changed) => _changed = changed;

    public ChipTone this[string key]
    {
        get => _values[key];
        set
        {
            GridVisualData.ValidateEnum(value);
            if (_values.TryGetValue(key, out ChipTone old) && old == value)
            {
                return;
            }

            _values[key] = value;
            _changed();
        }
    }

    public ICollection<string> Keys => _values.Keys;

    public ICollection<ChipTone> Values => _values.Values;

    public int Count => _values.Count;

    public bool IsReadOnly => false;

    public void Add(string key, ChipTone value)
    {
        GridVisualData.ValidateEnum(value);
        _values.Add(key, value);
        _changed();
    }

    public void Add(KeyValuePair<string, ChipTone> item) => Add(item.Key, item.Value);

    public void Clear()
    {
        if (_values.Count > 0)
        {
            _values.Clear();
            _changed();
        }
    }

    public bool Contains(KeyValuePair<string, ChipTone> item) => ((ICollection<KeyValuePair<string, ChipTone>>)_values).Contains(item);

    public bool ContainsKey(string key) => _values.ContainsKey(key);

    public void CopyTo(KeyValuePair<string, ChipTone>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, ChipTone>>)_values).CopyTo(array, arrayIndex);

    public IEnumerator<KeyValuePair<string, ChipTone>> GetEnumerator() => _values.GetEnumerator();

    public bool Remove(string key)
    {
        bool removed = _values.Remove(key);
        if (removed)
        {
            _changed();
        }

        return removed;
    }

    public bool Remove(KeyValuePair<string, ChipTone> item) => Contains(item) && Remove(item.Key);

    public bool TryGetValue(string key, out ChipTone value) => _values.TryGetValue(key, out value);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
