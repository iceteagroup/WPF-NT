// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

/// <summary>A cell is about to be drawn, measured or read to someone.</summary>
public class TreeDataGridCellFormattingEventArgs : TreeDataGridRowEventArgs
{
    internal TreeDataGridCellFormattingEventArgs(TreeDataGridRow row, TreeDataGridColumn column, string text) : base(row) => (Column, Text) = (column, text);

    /// <summary>The column.</summary>
    public TreeDataGridColumn Column { get; }

    /// <summary>The value in the item.</summary>
    public object? Value => Column.Definition.GetValue(Row);

    /// <summary>The text.</summary>
    public string Text { get; set; }

    /// <summary>The color of the text, null for the usual one.</summary>
    public Brush? Foreground { get; set; }

    /// <summary>The background, null for the usual one. On a selected cell the color of the selection is mixed into it.</summary>
    public Brush? Background { get; set; }

    /// <summary>The weight of the text, null for the usual one.</summary>
    public FontWeight? FontWeight { get; set; }

    /// <summary>A picture before the text, null for none.</summary>
    public ImageSource? Image { get; set; }
}

/// <summary>A cell is drawn.</summary>
public class TreeDataGridCellPaintingEventArgs : HandledEventArgs
{
    internal TreeDataGridCellPaintingEventArgs(DrawingContext drawingContext, TreeDataGridCell cell, Rect content, Brush foreground)
        => (DrawingContext, Cell, ContentBounds, Foreground) = (drawingContext, cell, content, foreground);

    /// <summary>What to draw on. The background is drawn already.</summary>
    public DrawingContext DrawingContext { get; }

    /// <summary>The cell.</summary>
    public TreeDataGridCell Cell { get; }

    /// <summary>The row.</summary>
    public TreeDataGridRow Row => Cell.Row!;

    /// <summary>The item that the row shows.</summary>
    public object Item => Row.Item;

    /// <summary>The column.</summary>
    public TreeDataGridColumn Column => Cell.Column!;

    /// <summary>Where the text would be: without the arrow of the hierarchy, which is drawn already.</summary>
    public Rect ContentBounds { get; }

    /// <summary>The color that the text would have.</summary>
    public Brush Foreground { get; }
}

/// <summary>A cell begins or ends to show a value.</summary>
public class TreeDataGridCellEventArgs : TreeDataGridRowEventArgs
{
    internal TreeDataGridCellEventArgs(TreeDataGridRow row, TreeDataGridCell cell) : base(row) => Cell = cell;

    /// <summary>The column.</summary>
    public TreeDataGridColumn Column => Cell.Column!;

    /// <summary>The cell. It is used again for other rows: what is set for one has to be taken back in <see cref="TreeDataGrid.CellClearing"/>.</summary>
    public TreeDataGridCell Cell { get; }
}

/// <summary>What is at a point of a <see cref="TreeDataGrid"/>.</summary>
public enum TreeDataGridHitTestArea
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The header of a column.</summary>
    Header,

    /// <summary>The edge of a header, with which the width of the column is changed.</summary>
    ColumnResizeGrip,

    /// <summary>A row, beside its cells.</summary>
    Row,

    /// <summary>A cell.</summary>
    Cell,

    /// <summary>The arrow that opens and closes a row.</summary>
    Expander,

    /// <summary>The box of a check box column.</summary>
    CheckBox,
}

/// <summary>What is at a point of a <see cref="TreeDataGrid"/>.</summary>
/// <param name="Area">The part.</param>
/// <param name="Row">The row, null for a header or nothing.</param>
/// <param name="Column">The column, null beside all.</param>
public readonly record struct TreeDataGridHitTestInfo(TreeDataGridHitTestArea Area, TreeDataGridRow? Row, TreeDataGridColumn? Column);
