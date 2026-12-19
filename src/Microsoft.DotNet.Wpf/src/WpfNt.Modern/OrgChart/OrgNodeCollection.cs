// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace System.Windows.Controls;

/// <summary>
/// Owns ordered hierarchy nodes, enforcing unique identities and acyclic parent relationships. Notifies changes
/// (<see cref="System.Collections.Specialized.INotifyCollectionChanged"/>).
/// </summary>
/// <remarks>
/// Each node belongs to at most one collection. Siblings and roots follow collection order.
/// Children can be added before their parents. Removing a parent leaves its children as roots.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	chart.Nodes.Add(new OrgNode { Id = "team", Text = "Operations" });
///	chart.Nodes.Add(new OrgNode { ParentId = "team", Text = "Support" });
/// ]]>
/// </code>
/// </example>
public class OrgNodeCollection : ObservableCollection<OrgNode>
{

    #region Events

    internal event EventHandler Changed;

    #endregion

    #region Methods

    /// <summary>
    /// Validates and inserts an unowned node.
    /// </summary>
    /// <param name="index">Insertion index.</param>
    /// <param name="item">Node to own.</param>
    protected override void InsertItem(int index, OrgNode item)
    {
        ValidateItem(item);
        ValidateGraph(this.Concat(new[] { item }));
        base.InsertItem(index, item); Attach(item); Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces an owned node after validating the resulting hierarchy.
    /// </summary>
    /// <param name="index">Replacement index.</param>
    /// <param name="item">New unowned node.</param>
    protected override void SetItem(int index, OrgNode item)
    {
        if (ReferenceEquals(this[index], item)) return;
        ValidateItem(item);
        ValidateGraph(this.Where((x, i) => i != index).Concat(new[] { item }));
        var old = this[index]; base.SetItem(index, item); Detach(old); Attach(item); Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes a node and releases its ownership without removing descendants.
    /// </summary>
    /// <param name="index">Removal index.</param>
    protected override void RemoveItem(int index)
    {
        var old = this[index]; base.RemoveItem(index); Detach(old); Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Moves a node to another position (sibling and root order follow collection order).
    /// </summary>
    /// <param name="oldIndex">Current index.</param>
    /// <param name="newIndex">New index.</param>
    protected override void MoveItem(int oldIndex, int newIndex)
    {
        base.MoveItem(oldIndex, newIndex); Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes all nodes and releases their ownership.
    /// </summary>
    protected override void ClearItems()
    {
        foreach (var node in this) Detach(node);
        base.ClearItems(); Changed?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    #region Implementation

    private static void ValidateItem(OrgNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner != null) throw new ArgumentException("The node already belongs to a collection.", nameof(item));
    }

    internal void ValidateParent(OrgNode node, string parent) => ValidateGraph(this, node, parent);

    private static void ValidateGraph(IEnumerable<OrgNode> nodes, OrgNode changed = null, string parent = null)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in nodes)
            if (!map.TryAdd(node.Id, ReferenceEquals(node, changed) ? parent : node.ParentId))
                throw new ArgumentException("Duplicate OrgNode.Id: " + node.Id);
        var complete = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in map.Keys)
        {
            var path = new HashSet<string>(StringComparer.Ordinal);
            var next = id;
            while (map.TryGetValue(next, out var nextParent) && !complete.Contains(next))
            {
                if (!path.Add(next)) throw new ArgumentException("ParentId would create a hierarchy cycle.");
                next = nextParent;
            }
            complete.UnionWith(path);
        }
    }

    private void Attach(OrgNode node) { node.Owner = this; node.PropertyChanged += NodeChanged; }

    private void Detach(OrgNode node) { node.Owner = null; node.PropertyChanged -= NodeChanged; }

    private void NodeChanged(object sender, PropertyChangedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    internal void Release()
    {
        foreach (var node in this) Detach(node);
        Changed = null;
    }

    #endregion

}
