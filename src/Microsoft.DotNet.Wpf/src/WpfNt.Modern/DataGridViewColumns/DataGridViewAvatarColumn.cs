// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// Represents a read-only column that shows an avatar (image or initials) followed by a name and a second line.
/// </summary>
/// <example>
/// <code>
/// grid.Columns.Add(new DataGridViewAvatarColumn { DataPropertyName = "Customer", SubTextMember = "City" });
/// </code>
/// </example>
public partial class DataGridViewAvatarColumn : DataGridViewVisualColumn
{
    /// <summary>Identifies the <see cref="ImageMember"/> dependency property.</summary>
    public static readonly DependencyProperty ImageMemberProperty = DependencyProperty.Register(
        nameof(ImageMember), typeof(string), typeof(DataGridViewAvatarColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="TextMember"/> dependency property.</summary>
    public static readonly DependencyProperty TextMemberProperty = DependencyProperty.Register(
        nameof(TextMember), typeof(string), typeof(DataGridViewAvatarColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="SubTextMember"/> dependency property.</summary>
    public static readonly DependencyProperty SubTextMemberProperty = DependencyProperty.Register(
        nameof(SubTextMember), typeof(string), typeof(DataGridViewAvatarColumn), new PropertyMetadata("", OnChanged, CoerceString));

    /// <summary>Identifies the <see cref="Size"/> dependency property.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(int), typeof(DataGridViewAvatarColumn), new PropertyMetadata(32, OnChanged), v => v is int i && i >= 12 && i <= 128);

    /// <summary>Identifies the <see cref="Shape"/> dependency property.</summary>
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(
        nameof(Shape), typeof(AvatarShape), typeof(DataGridViewAvatarColumn), new PropertyMetadata(AvatarShape.Circle, OnChanged), v => Enum.IsDefined((AvatarShape)v));

    /// <summary>Identifies the <see cref="AutoColor"/> dependency property.</summary>
    public static readonly DependencyProperty AutoColorProperty = DependencyProperty.Register(
        nameof(AutoColor), typeof(bool), typeof(DataGridViewAvatarColumn), new PropertyMetadata(true, OnChanged));

    /// <summary>Occurs when an avatar is clicked (or Enter/Space on the cell).</summary>
    [Category("Action"), Description("Occurs when an avatar is clicked.")]
    public event EventHandler<DataGridViewVisualCellEventArgs> AvatarClick;

    /// <summary>Raises <see cref="AvatarClick"/>.</summary>
    protected virtual void OnAvatarClick(DataGridViewVisualCellEventArgs e) => AvatarClick?.Invoke(this, e);

    /// <summary>Gets or sets the property path of the bound item with the image (an ImageSource, a file path or a URI).</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the bound item with the avatar image.")]
    public string ImageMember
    {
        get => (string)GetValue(ImageMemberProperty);
        set => SetValue(ImageMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets the property path of the name; empty uses the cell text.</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the name; empty uses the cell text.")]
    public string TextMember
    {
        get => (string)GetValue(TextMemberProperty);
        set => SetValue(TextMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets the property path of the second line.</summary>
    [DefaultValue(""), Category("Data"), Description("Property path of the second line.")]
    public string SubTextMember
    {
        get => (string)GetValue(SubTextMemberProperty);
        set => SetValue(SubTextMemberProperty, value ?? "");
    }

    /// <summary>Gets or sets the avatar size in pixels (12 to 128).</summary>
    [DefaultValue(32), Category("Appearance"), Description("Avatar size in pixels (12 to 128).")]
    public int Size
    {
        get => (int)GetValue(SizeProperty);
        set
        {
            if (value < 12 || value > 128)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            SetValue(SizeProperty, value);
        }
    }

    /// <summary>Gets or sets the avatar shape.</summary>
    [DefaultValue(AvatarShape.Circle), Category("Appearance"), Description("Avatar shape.")]
    public AvatarShape Shape
    {
        get => (AvatarShape)GetValue(ShapeProperty);
        set
        {
            GridVisualData.ValidateEnum(value);
            SetValue(ShapeProperty, value);
        }
    }

    /// <summary>Gets or sets whether initials avatars get a color derived from the name.</summary>
    [DefaultValue(true), Category("Appearance"), Description("Whether initials avatars get a color derived from the name.")]
    public bool AutoColor
    {
        get => (bool)GetValue(AutoColorProperty);
        set => SetValue(AutoColorProperty, value);
    }

    private protected override Type CellType => typeof(DataGridViewAvatarCell);

    private protected override DataGridViewVisualCell CreateCell() => new DataGridViewAvatarCell();

    /// <inheritdoc/>
    public override object Clone()
    {
        var clone = (DataGridViewAvatarColumn)base.Clone();
        clone.ImageMember = ImageMember;
        clone.TextMember = TextMember;
        clone.SubTextMember = SubTextMember;
        clone.Size = Size;
        clone.Shape = Shape;
        clone.AutoColor = AutoColor;
        return clone;
    }

    /// <summary>The initials and the color index (0-4) of a name, as the web renderer's portrait().</summary>
    internal static (string Initials, int Color) Portrait(string text)
    {
        text = (text ?? "").Trim();
        string[] parts = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        int hash = 0;
        foreach (char ch in text)
        {
            hash = unchecked((hash << 5) - hash + ch);
        }

        string initials = parts.Length == 0 ? "?"
            : (First(parts[0]) + (parts.Length > 1 ? First(parts[^1]) : "")).ToUpper(CultureInfo.CurrentCulture);
        return (initials, (int)((uint)hash % 5));

        static string First(string word) => char.IsSurrogatePair(word, 0) ? word[..2] : word[..1];
    }

    private Rect AvatarBounds(GridVisualContext c)
    {
        double s = Math.Min(Size, Math.Max(1, c.Bounds.Height));
        return new Rect(c.Bounds.X, Math.Round(c.Bounds.Y + ((c.Bounds.Height - s) / 2)), s, s);
    }

    private string NameOf(GridVisualContext c) => TextMember.Length == 0 ? c.Text : GridVisualData.Text(c.Member(TextMember));

    internal override Size MeasureCell(GridVisualContext c)
    {
        (Typeface detail, double detailSize) = GridVisualPaint.Detail(c.Cell);
        Size stack = GridVisualPaint.StackSize(c.Cell, NameOf(c), c.Typeface, c.FontSize, GridVisualData.Text(c.Member(SubTextMember)), detail, detailSize);
        return new Size(Size + 8 + stack.Width, Math.Max(Size, stack.Height));
    }

    internal override void RenderCell(DrawingContext dc, GridVisualContext c)
    {
        string name = NameOf(c);
        Rect face = AvatarBounds(c);
        (string initials, int color) = Portrait(name);
        (Color back, Color fore) = GridVisualPaint.Avatar(c.Cell, AutoColor ? color : 0);
        double radius = Shape switch { AvatarShape.Square => 0, AvatarShape.Rounded => 7, _ => face.Width / 2 };
        if (!c.Enabled)
        {
            back = ModernTheme.WithOpacity(back, 0.5);
            fore = ModernTheme.WithOpacity(fore, 0.5);
        }

        // The initials are drawn first: an image (when it loads and renders) covers them.
        ModernDraw.RoundedRect(dc, ModernTheme.Brush(back), null, face, radius);
        double fontSize = Math.Max(8, Math.Min(c.FontSize, face.Height * 0.42));
        GridVisualPaint.Text(dc, c.Cell, initials, c.Typeface, fontSize, fore, face, center: true);

        if (GridVisualPaint.Image(c.Member(ImageMember)) is ImageSource image)
        {
            dc.PushClip(ModernDraw.RoundedRect(face, radius, radius, radius, radius));
            double scale = Math.Max(face.Width / Math.Max(1, image.Width), face.Height / Math.Max(1, image.Height));
            double w = image.Width * scale, h = image.Height * scale;
            dc.DrawImage(image, new Rect(face.X + ((face.Width - w) / 2), face.Y + ((face.Height - h) / 2), w, h));
            dc.Pop();
        }

        if (Equals(c.Cell.HotPartInternal, "avatar"))
        {
            ModernDraw.RoundedRect(dc, null, ModernDraw.Pen(ModernTheme.Brush(ModernTheme.WithOpacity(fore, 0.6)), 1), face, radius);
        }

        var text = new Rect(face.Right + 8, c.Bounds.Y, Math.Max(0, c.Bounds.Right - face.Right - 8), c.Bounds.Height);
        (Typeface detail, double detailSize) = GridVisualPaint.Detail(c.Cell);
        GridVisualPaint.Stack(dc, c.Cell, text, name, c.Typeface, c.FontSize, c.ForeColor, GridVisualData.Text(c.Member(SubTextMember)), detail, detailSize, GridVisualPaint.Neutral(c.Cell));
    }

    internal override object HitTestCell(GridVisualContext c, Point point) => AvatarBounds(c).Contains(point) ? "avatar" : null;

    internal override object PartToolTip(GridVisualContext c, object part) => part is "avatar" ? NameOf(c) : null;

    internal override bool ActivatePart(DataGridViewVisualCell cell, object part)
    {
        if (part is "avatar" or "default")
        {
            var e = new DataGridViewVisualCellEventArgs(cell);
            OnAvatarClick(e);
            ExecuteCommand(e);
            return true;
        }

        return false;
    }
}

/// <summary>The cell of a <see cref="DataGridViewAvatarColumn"/>.</summary>
[System.ComponentModel.ToolboxItem(false)]
public class DataGridViewAvatarCell : DataGridViewVisualCell
{
}
