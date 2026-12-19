// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Receives the bound record when a custom UserControl is created or refreshed.
/// </summary>
/// <remarks>
/// CardTemplate accepts any concrete UserControl with a public parameterless constructor.
/// Implement this interface to populate its contents. The board also assigns Tag to the record.
/// The board owns and disposes templates; store persistent state in the data source.
/// </remarks>
public interface IKanbanCardTemplate
{

    /// <summary>
    /// Gets or sets the record displayed by this template.
    /// </summary>
    object DataItem { get; set; }
}

/// <summary>
/// Identifies a bound card and its current column.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	board.CardClick += (sender, e) => MessageBox.Show(e.Item.ToString());
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Item" />, <see cref="Column" /> to access the event data.
/// </para>
/// </remarks>
public class KanbanCardEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes card event data.
    /// </summary>
    /// <param name="item">Bound record.</param>
    /// <param name="column">Current column.</param>
    public KanbanCardEventArgs(object item, KanbanColumn column) { Item = item; Column = column; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the original source record.
    /// </summary>
    public object Item { get; }

    /// <summary>
    /// Gets the current column.
    /// </summary>
    public KanbanColumn Column { get; }

    #endregion

}

/// <summary>
/// Describes a proposed or completed move. Cancel is honored only by CardMoving.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	board.CardMoving += (sender, e) => e.Cancel = e.Column.Value == "done" && !CanComplete(e.Item);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="CancelEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Item" />, <see cref="OldColumn" />, <see cref="Column" /> to access the event data.
/// </para>
/// </remarks>
public class KanbanCardMoveEventArgs : CancelEventArgs
{

    #region Constructors

    /// <summary>
    /// Initializes an immutable move request with a mutable cancellation flag.
    /// </summary>
    /// <param name="item">Bound record.</param>
    /// <param name="oldColumn">Source column, or null for an unmapped record.</param>
    /// <param name="column">Destination column.</param>
    /// <param name="index">Zero-based destination position after removing the moving card.</param>
    public KanbanCardMoveEventArgs(object item, KanbanColumn oldColumn, KanbanColumn column, int index)
    { Item = item; OldColumn = oldColumn; Column = column; Index = index; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the source record.
    /// </summary>
    public object Item { get; }

    /// <summary>
    /// Gets the original column.
    /// </summary>
    public KanbanColumn OldColumn { get; }

    /// <summary>
    /// Gets the requested destination column.
    /// </summary>
    public KanbanColumn Column { get; }

    /// <summary>
    /// Gets the zero-based destination position after removal of the moving item.
    /// </summary>
    public int Index { get; }

    #endregion

}
