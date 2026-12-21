// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using NT.Reactor;

namespace System.Windows.Controls.Reactor;

/// <summary>Children and layout: the hand-written methods of <see cref="Node{T}"/>.</summary>
public static class NodeExtensions
{
    /// <summary>Adds children to the element's default slot: a panel's children, an items control's items, a content
    /// control's content. Null children are skipped (<c>show ? TextBlock() : null</c>).</summary>
    public static Node<T> Children<T>(this Node<T> node, params VisualNode?[] children) where T : DependencyObject, new()
    {
        node.AddChildren(null, children);
        return node;
    }

    /// <summary>Adds children to the element's default slot.</summary>
    public static Node<T> Children<T>(this Node<T> node, IEnumerable<VisualNode?> children) where T : DependencyObject, new()
    {
        node.AddChildren(null, children);
        return node;
    }

    /// <summary>Sets the content of a content control to a node.</summary>
    public static Node<T> Content<T>(this Node<T> node, VisualNode? content) where T : ContentControl, new()
    {
        node.AddChildren(WpfSlots.Content, [content]);
        return node;
    }

    /// <summary>Sets the child of a decorator (<see cref="Border"/>, <see cref="Viewbox"/>) to a node.</summary>
    public static Node<T> Child<T>(this Node<T> node, VisualNode? child) where T : Decorator, new()
    {
        node.AddChildren(WpfSlots.Child, [child]);
        return node;
    }

    /// <summary>Sets the header of a headered control (<see cref="GroupBox"/>, <see cref="Expander"/>,
    /// <see cref="TabItem"/>, <see cref="MenuItem"/>) to a node.</summary>
    public static Node<T> Header<T>(this Node<T> node, VisualNode? header) where T : Control, new()
    {
        node.AddChildren(WpfSlots.Header, [header]);
        return node;
    }

    /// <summary>The rows of a grid: <c>.Rows("Auto, *, 2*, 40")</c>.</summary>
    public static Node<T> Rows<T>(this Node<T> node, string rows) where T : Grid, new()
    {
        node.SetProperty(GridDefinitions.RowsKey, rows);
        return node;
    }

    /// <summary>The columns of a grid: <c>.Columns("Auto, *")</c>.</summary>
    public static Node<T> Columns<T>(this Node<T> node, string columns) where T : Grid, new()
    {
        node.SetProperty(GridDefinitions.ColumnsKey, columns);
        return node;
    }

    /// <summary>Puts the element in a cell of its grid.</summary>
    public static Node<T> Cell<T>(this Node<T> node, int row, int column, int rowSpan = 1, int columnSpan = 1) where T : UIElement, new()
        => node.GridRow(row).GridColumn(column).GridRowSpan(rowSpan).GridColumnSpan(columnSpan);

    /// <summary>Sets a property through its key (a dependency property the generated methods do not cover).</summary>
    public static Node<T> Set<T>(this Node<T> node, DependencyProperty property, object? value) where T : DependencyObject, new()
    {
        node.SetProperty(GridDefinitions.KeyOf(property), value);
        return node;
    }
}
