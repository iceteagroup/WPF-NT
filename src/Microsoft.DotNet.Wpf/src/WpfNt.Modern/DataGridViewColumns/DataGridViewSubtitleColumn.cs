// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Represents a read-only column that shows the cell text with a second, smaller line read from the bound item.
/// </summary>
/// <example>
/// <code>
/// grid.Columns.Add(new DataGridViewSubtitleColumn { DataPropertyName = "Name", SubtitleMember = "Category" });
/// </code>
/// </example>
public partial class DataGridViewSubtitleColumn : DataGridViewVisualColumn
{
    /// <summary>Identifies the <see cref="SubtitleMember"/> dependency property.</summary>
    public static readonly DependencyProperty SubtitleMemberProperty = DependencyProperty.Register(
        nameof(SubtitleMember), typeof(string), typeof(DataGridViewSubtitleColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="SubtitleFont"/> dependency property.</summary>
    public static readonly DependencyProperty SubtitleFontProperty = DependencyProperty.Register(
        nameof(SubtitleFont), typeof(Typeface), typeof(DataGridViewSubtitleColumn), new PropertyMetadata(null, OnChanged));

    /// <summary>Identifies the <see cref="SubtitleFontSize"/> dependency property.</summary>
    public static readonly DependencyProperty SubtitleFontSizeProperty = DependencyProperty.Register(
        nameof(SubtitleFontSize), typeof(double), typeof(DataGridViewSubtitleColumn), new PropertyMetadata(double.NaN, OnChanged), v => v is double d && (double.IsNaN(d) || (d > 0 && double.IsFinite(d))));

    /// <summary>Identifies the <see cref="Monospace"/> dependency property.</summary>
    public static readonly DependencyProperty MonospaceProperty = DependencyProperty.Register(
        nameof(Monospace), typeof(bool), typeof(DataGridViewSubtitleColumn), new PropertyMetadata(false, OnChanged));

    /// <summary>Gets or sets the property path of the bound item shown on the second line.</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the bound item shown on the second line.")]
    public string SubtitleMember
    {
        get => (string)GetValue(SubtitleMemberProperty);
        set => SetValue(SubtitleMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets the font of the second line; null uses the theme's detail font.</summary>
    [DefaultValue(null), Category("Appearance"), Description("Font of the second line; null uses the theme's detail font.")]
    public Typeface SubtitleFont
    {
        get => (Typeface)GetValue(SubtitleFontProperty);
        set => SetValue(SubtitleFontProperty, value);
    }

    /// <summary>Gets or sets the size of the second line font (NaN: the theme's detail size).</summary>
    [Category("Appearance"), Description("Size of the second line font; NaN uses the theme's detail size.")]
    public double SubtitleFontSize
    {
        get => (double)GetValue(SubtitleFontSizeProperty);
        set => SetValue(SubtitleFontSizeProperty, value);
    }

    /// <summary>Gets or sets whether the main text uses a monospace font (codes, numbers).</summary>
    [DefaultValue(false), Category("Appearance"), Description("Whether the main text uses a monospace font.")]
    public bool Monospace
    {
        get => (bool)GetValue(MonospaceProperty);
        set => SetValue(MonospaceProperty, value);
    }

    private protected override Type CellType => typeof(DataGridViewSubtitleCell);

    private protected override DataGridViewVisualCell CreateCell() => new DataGridViewSubtitleCell();

    /// <inheritdoc/>
    public override object Clone()
    {
        var clone = (DataGridViewSubtitleColumn)base.Clone();
        clone.SubtitleMember = SubtitleMember;
        clone.SubtitleFont = SubtitleFont;
        clone.SubtitleFontSize = SubtitleFontSize;
        clone.Monospace = Monospace;
        return clone;
    }

    private (Typeface Main, Typeface Detail, double DetailSize) Fonts(GridVisualContext c)
    {
        Typeface main = Monospace ? new Typeface(GridVisualPaint.Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal) : c.Typeface;
        (Typeface detail, double size) = GridVisualPaint.Detail(c.Cell);
        return (main, SubtitleFont ?? detail, double.IsNaN(SubtitleFontSize) ? size : SubtitleFontSize);
    }

    internal override void RenderCell(DrawingContext dc, GridVisualContext c)
    {
        (Typeface main, Typeface detail, double detailSize) = Fonts(c);
        string subtitle = GridVisualData.Text(c.Member(SubtitleMember));
        GridVisualPaint.Stack(dc, c.Cell, c.Bounds, c.Text, main, c.FontSize, c.ForeColor, subtitle, detail, detailSize, GridVisualPaint.Neutral(c.Cell));
    }

    internal override Size MeasureCell(GridVisualContext c)
    {
        (Typeface main, Typeface detail, double detailSize) = Fonts(c);
        return GridVisualPaint.StackSize(c.Cell, c.Text, main, c.FontSize, GridVisualData.Text(c.Member(SubtitleMember)), detail, detailSize);
    }
}

/// <summary>The cell of a <see cref="DataGridViewSubtitleColumn"/>.</summary>
[System.ComponentModel.ToolboxItem(false)]
public class DataGridViewSubtitleCell : DataGridViewVisualCell
{
}
