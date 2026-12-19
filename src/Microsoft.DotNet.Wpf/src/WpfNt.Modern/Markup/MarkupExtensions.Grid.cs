// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

namespace System.Windows.Controls.Markup;

/// <summary>
/// The size of a grid row or column: <see cref="Auto"/> (fits its content), <see cref="Star"/> or
/// <see cref="Stars(double)"/> (a share of the space left) or a number of device-independent pixels (an <see cref="int"/>
/// or a <see cref="double"/> converts, and so does a <see cref="GridLength"/>). With
/// <c>using static System.Windows.Controls.Markup.GridSize;</c>: <c>grid.Columns(Auto, Star, Stars(2), 120)</c>.
/// </summary>
public readonly record struct GridSize(GridSizeKind Kind, double Value)
{
    /// <summary>Fits the content of the row or column.</summary>
    public static GridSize Auto => new(GridSizeKind.Auto, 1);

    /// <summary>One share of the space left by the other rows or columns.</summary>
    public static GridSize Star => new(GridSizeKind.Star, 1);

    /// <summary><paramref name="weight"/> shares of the space left by the other rows or columns.</summary>
    public static GridSize Stars(double weight) => new(GridSizeKind.Star, weight);

    /// <summary>A fixed size, in device-independent pixels.</summary>
    public static GridSize Pixels(double pixels) => new(GridSizeKind.Pixels, pixels);

    /// <summary>A fixed size, in device-independent pixels.</summary>
    public static implicit operator GridSize(int pixels) => Pixels(pixels);

    /// <summary>A fixed size, in device-independent pixels.</summary>
    public static implicit operator GridSize(double pixels) => Pixels(pixels);

    /// <summary>The same size.</summary>
    public static implicit operator GridSize(GridLength length) => length.GridUnitType switch
    {
        GridUnitType.Auto => Auto,
        GridUnitType.Star => Stars(length.Value),
        _ => Pixels(length.Value),
    };

    /// <summary>The WPF grid length.</summary>
    public static implicit operator GridLength(GridSize size) => size.Kind switch
    {
        GridSizeKind.Auto => GridLength.Auto,
        GridSizeKind.Star => new GridLength(size.Value, GridUnitType.Star),
        _ => new GridLength(size.Value, GridUnitType.Pixel),
    };
}

/// <summary>How a <see cref="GridSize"/> sizes a row or column.</summary>
public enum GridSizeKind
{
    /// <summary>Fits the content.</summary>
    Auto,

    /// <summary>A share of the space left.</summary>
    Star,

    /// <summary>A fixed number of pixels.</summary>
    Pixels,
}

public static partial class MarkupExtensions
{
    /// <summary>Defines the rows of the grid: one per size (<see cref="Grid.RowDefinitions"/>).</summary>
    public static T Rows<T>(this T grid, params GridSize[] rows) where T : Grid
    {
        grid.RowDefinitions.Clear();
        foreach (GridSize row in rows)
            grid.RowDefinitions.Add(new RowDefinition { Height = row });
        return grid;
    }

    /// <summary>Defines the columns of the grid: one per size (<see cref="Grid.ColumnDefinitions"/>).</summary>
    public static T Columns<T>(this T grid, params GridSize[] columns) where T : Grid
    {
        grid.ColumnDefinitions.Clear();
        foreach (GridSize column in columns)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = column });
        return grid;
    }

    /// <summary>Puts the element in a row of its <see cref="Grid"/> (from 0).</summary>
    public static T Row<T>(this T element, int row) where T : UIElement { Grid.SetRow(element, row); return element; }

    /// <summary>Puts the element in a row of its <see cref="Grid"/>, spanning <paramref name="span"/> rows.</summary>
    public static T Row<T>(this T element, int row, int span) where T : UIElement => element.Row(row).RowSpan(span);

    /// <summary>Puts the element in a column of its <see cref="Grid"/> (from 0).</summary>
    public static T Column<T>(this T element, int column) where T : UIElement { Grid.SetColumn(element, column); return element; }

    /// <summary>Puts the element in a column of its <see cref="Grid"/>, spanning <paramref name="span"/> columns.</summary>
    public static T Column<T>(this T element, int column, int span) where T : UIElement => element.Column(column).ColumnSpan(span);

    /// <summary>Makes the element span <paramref name="span"/> rows of its <see cref="Grid"/>.</summary>
    public static T RowSpan<T>(this T element, int span) where T : UIElement { Grid.SetRowSpan(element, span); return element; }

    /// <summary>Makes the element span <paramref name="span"/> columns of its <see cref="Grid"/>.</summary>
    public static T ColumnSpan<T>(this T element, int span) where T : UIElement { Grid.SetColumnSpan(element, span); return element; }

    /// <summary>Puts the element in a cell of its <see cref="Grid"/>: row, then column.</summary>
    public static T Cell<T>(this T element, int row, int column) where T : UIElement => element.Row(row).Column(column);
}
