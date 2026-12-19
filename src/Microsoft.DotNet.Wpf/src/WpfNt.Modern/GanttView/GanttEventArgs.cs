// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;
/// <summary>
/// Identifies a task activated by the user.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	// Event arguments are supplied by GanttView events.
///	gantt.TaskClick += (sender, e) => System.Diagnostics.Debug.WriteLine(e.Task.Text);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Task" /> to access the event data.
/// </para>
/// </remarks>
public class GanttTaskEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data for the specified operation.
    /// </summary>
    /// <param name="task">The task passed to the operation.</param>
    public GanttTaskEventArgs(GanttTask task) { Task = task; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the affected task.
    /// </summary>
    public GanttTask Task { get; }

    #endregion

}

/// <summary>
/// Describes a cancellable proposed task edit before mutation.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	// Event arguments are supplied by GanttView events.
///	gantt.TaskMoving += (sender, e) => e.Cancel = e.Start < DateTime.Today;
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="CancelEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Task" />, <see cref="Start" />, <see cref="End" /> to access the event data.
/// </para>
/// </remarks>
public class GanttTaskChangeEventArgs : CancelEventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data for the specified operation.
    /// </summary>
    /// <param name="task">The task passed to the operation.</param>
    /// <param name="start">The start passed to the operation.</param>
    /// <param name="end">The end passed to the operation.</param>
    /// <param name="progress">The progress passed to the operation.</param>
    /// <param name="operation">The operation passed to the operation.</param>
    public GanttTaskChangeEventArgs(GanttTask task, DateTime start, DateTime end, double progress, string operation) { Task = task; Start = start; End = end; Progress = progress; Operation = operation; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the affected task.
    /// </summary>
    public GanttTask Task { get; }

    /// <summary>
    /// Gets the proposed start date.
    /// </summary>
    public DateTime Start { get; }

    /// <summary>
    /// Gets the proposed exclusive end date.
    /// </summary>
    public DateTime End { get; }

    /// <summary>
    /// Gets the proposed completion percentage.
    /// </summary>
    public double Progress { get; }

    /// <summary>
    /// Gets Move, Resize, or Progress.
    /// </summary>
    public string Operation { get; }

    #endregion

}

/// <summary>
/// Describes a proposed finish-to-start dependency before it is committed.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	// Event arguments are supplied by GanttView events.
///	gantt.DependencyCreated += (sender, e) => e.Cancel = e.Predecessor.Progress < 100;
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="CancelEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Predecessor" />, <see cref="Successor" /> to access the event data.
/// </para>
/// </remarks>
public class GanttDependencyEventArgs : CancelEventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data for the specified operation.
    /// </summary>
    /// <param name="predecessor">The predecessor passed to the operation.</param>
    /// <param name="successor">The successor passed to the operation.</param>
    public GanttDependencyEventArgs(GanttTask predecessor, GanttTask successor) { Predecessor = predecessor; Successor = successor; }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the prerequisite task.
    /// </summary>
    public GanttTask Predecessor { get; }

    /// <summary>
    /// Gets the dependent task.
    /// </summary>
    public GanttTask Successor { get; }

    #endregion

}

