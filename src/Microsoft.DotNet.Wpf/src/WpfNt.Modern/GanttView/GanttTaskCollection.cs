// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace System.Windows.Controls;
/// <summary>
/// Owns tasks and validates unique identities, hierarchy and dependency graphs.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	gantt.Tasks.Add(new GanttTask { Id = "release", DependsOn = new[] { "test" } });
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="ObservableCollection{GanttTask}" />.
/// </para>
/// </remarks>
public class GanttTaskCollection : ObservableCollection<GanttTask>
{
    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Methods

    /// <summary>
    /// Inserts a task after validating ownership and both graphs.
    /// </summary>
    /// <param name="index">Insertion index.</param>
    /// <param name="item">Unowned task.</param>
    protected override void InsertItem(int index, GanttTask item)
    {
        Check(item);
        if (ids.ContainsKey(item.Id))
        {
            throw new ArgumentException("Duplicate task identity: " + item.Id);
        }

        // The existing graphs are acyclic: a new cycle has to pass through the added task.
        ids[item.Id] = item;
        try
        {
            ValidateFrom(item);
        }
        catch
        {
            ids.Remove(item.Id);
            throw;
        }

        base.InsertItem(index, item);
        Attach(item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces a task after validating ownership and both graphs.
    /// </summary>
    /// <param name="index">Replacement index.</param>
    /// <param name="item">Unowned task.</param>
    protected override void SetItem(int index, GanttTask item)
    {
        if (ReferenceEquals(item, this[index]))
        {
            return;
        }

        Check(item);
        ValidateGraph(this.Where((x, i) => i != index).Concat(new[] { item }));
        Detach(this[index]);
        base.SetItem(index, item);
        Attach(item);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes and releases a task.
    /// </summary>
    /// <param name="index">Removal index.</param>
    protected override void RemoveItem(int index)
    {
        Detach(this[index]);
        base.RemoveItem(index);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Moves a task to another position (row order follows collection order).
    /// </summary>
    /// <param name="oldIndex">Current index.</param>
    /// <param name="newIndex">New index.</param>
    protected override void MoveItem(int oldIndex, int newIndex)
    {
        base.MoveItem(oldIndex, newIndex);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes and releases all tasks.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (GanttTask task in this)
        {
            Detach(task);
        }

        base.ClearItems();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Implementation

    private readonly Dictionary<string, GanttTask> ids = new(StringComparer.Ordinal);

    private static void Check(GanttTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.Owner != null)
        {
            throw new ArgumentException("Task already has an owner.");
        }

        if (!task.Milestone && task.End <= task.Start)
        {
            throw new ArgumentException("End must follow Start.");
        }
    }

    private void Attach(GanttTask task)
    {
        task.Owner = this;
        ids[task.Id] = task;
        task.PropertyChanged += TaskChanged;
    }

    private void Detach(GanttTask task)
    {
        task.Owner = null;
        ids.Remove(task.Id);
        task.PropertyChanged -= TaskChanged;
    }

    private void TaskChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Finds an owned task by identity.</summary>
    internal GanttTask Find(string id) => id != null && ids.TryGetValue(id, out GanttTask task) ? task : null;

    internal void Validate(GanttTask changed, string parent, string[] dependencies) => ValidateGraph(this, changed, parent, dependencies);

    /// <summary>Rejects hierarchy and dependency cycles that pass through <paramref name="start"/>.</summary>
    private void ValidateFrom(GanttTask start)
    {
        foreach (bool hierarchy in new[] { true, false })
        {
            var done = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            foreach (string link in hierarchy ? new[] { start.ParentId } : start.Links)
            {
                if (!string.IsNullOrEmpty(link))
                {
                    stack.Push(link);
                }
            }

            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (id == start.Id)
                {
                    throw new ArgumentException(hierarchy ? "Hierarchy cycle." : "Dependency cycle.");
                }

                if (!done.Add(id) || !ids.TryGetValue(id, out GanttTask task))
                {
                    continue;
                }

                foreach (string link in hierarchy ? new[] { task.ParentId } : task.Links)
                {
                    if (!string.IsNullOrEmpty(link))
                    {
                        stack.Push(link);
                    }
                }
            }
        }
    }

    private static void ValidateGraph(IEnumerable<GanttTask> source, GanttTask changed = null, string parent = null, string[] dependencies = null)
    {
        GanttTask[] tasks = source.ToArray();
        var map = new Dictionary<string, GanttTask>(StringComparer.Ordinal);
        foreach (GanttTask task in tasks)
        {
            if (!map.TryAdd(task.Id, task))
            {
                throw new ArgumentException("Duplicate task identity: " + task.Id);
            }
        }

        foreach (bool hierarchy in new[] { true, false })
        {
            var done = new HashSet<string>();
            var active = new HashSet<string>();
            void Visit(string id)
            {
                if (done.Contains(id) || !map.TryGetValue(id, out GanttTask task))
                {
                    return;
                }

                if (!active.Add(id))
                {
                    throw new ArgumentException(hierarchy ? "Hierarchy cycle." : "Dependency cycle.");
                }

                string[] links = hierarchy ? new[] { task == changed ? parent : task.ParentId } : task == changed ? dependencies : task.Links;
                foreach (string link in links)
                {
                    if (!string.IsNullOrEmpty(link))
                    {
                        Visit(link);
                    }
                }

                active.Remove(id);
                done.Add(id);
            }

            foreach (GanttTask task in tasks)
            {
                Visit(task.Id);
            }
        }
    }

    #endregion
}
