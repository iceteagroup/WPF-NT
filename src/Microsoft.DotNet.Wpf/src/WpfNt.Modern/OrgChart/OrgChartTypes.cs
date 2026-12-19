// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.ComponentModel;

namespace System.Windows.Controls;

/// <summary>
/// Specifies the direction in which hierarchy levels grow.
/// </summary>
/// <remarks>
/// <para>
/// Select one of the named values, such as <see cref="OrgChartLayout.TopDown" />, <see cref="OrgChartLayout.LeftRight" />. The member descriptions define the behavior of each value.
/// </para>
/// </remarks>
public enum OrgChartLayout
{
    /// <summary>
    /// Places children below their parent.
    /// </summary>
    TopDown,

    /// <summary>
    /// Places children to the right of their parent.
    /// </summary>
    LeftRight
}

/// <summary>
/// Supplies a node to an application-defined UserControl template.
/// </summary>
/// <remarks>
/// <para>
/// Use <see cref="Node" /> to access the state exposed by this type.
/// </para>
/// </remarks>
public interface IOrgNodeTemplate
{
    /// <summary>
    /// Gets or sets the server-side node represented by this template.
    /// </summary>
    OrgNode Node { get; set; }
}

/// <summary>
/// Provides data for hierarchy interactions.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	chart.NodeClick += (sender, e) => Console.WriteLine(e.Node.Text);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="EventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Node" /> to access the event data.
/// </para>
/// </remarks>
public class OrgNodeEventArgs : EventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data.
    /// </summary>
    /// <param name="node">Affected node.</param>
    public OrgNodeEventArgs(OrgNode node)
    {
        Node = node;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the affected node.
    /// </summary>
    public OrgNode Node { get; }

    #endregion

}

/// <summary>
/// Provides data for hierarchy interactions.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	chart.NodeMoving += (sender, e) => e.Cancel = e.Node.Id == "protected";
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="CancelEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Node" />, <see cref="OldParent" />, <see cref="Parent" /> to access the event data.
/// </para>
/// </remarks>
public class OrgNodeMoveEventArgs : CancelEventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data.
    /// </summary>
    /// <param name="node">Node being moved.</param>
    /// <param name="oldParent">Previous parent, or null for a root.</param>
    /// <param name="parent">Proposed new parent, or null for a root.</param>
    public OrgNodeMoveEventArgs(OrgNode node, OrgNode oldParent, OrgNode parent)
    {
        Node = node;
        OldParent = oldParent;
        Parent = parent;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the node being moved.
    /// </summary>
    public OrgNode Node { get; }

    /// <summary>
    /// Gets the previous parent, or null for a root.
    /// </summary>
    public OrgNode OldParent { get; }

    /// <summary>
    /// Gets the proposed new parent, or null for a root.
    /// </summary>
    public OrgNode Parent { get; }

    #endregion

}

/// <summary>
/// Provides data for hierarchy interactions.
/// </summary>
/// <example>
/// <code>
/// <![CDATA[
///	chart.ExpandChanged += (sender, e) => Console.WriteLine(e.Node.Text + ": " + e.Expanded);
/// ]]>
/// </code>
/// </example>
/// <remarks>
/// <para>
/// Derives from or implements <see cref="OrgNodeEventArgs" />.
/// </para>
/// <para>
/// Use <see cref="Expanded" /> to access the event data.
/// </para>
/// </remarks>
public class OrgNodeExpandEventArgs : OrgNodeEventArgs
{

    #region Constructors

    /// <summary>
    /// Creates event data.
    /// </summary>
    /// <param name="node">Affected node.</param>
    /// <param name="expanded">New expansion state.</param>
    public OrgNodeExpandEventArgs(OrgNode node, bool expanded) : base(node)
    {
        Expanded = expanded;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the new expansion state.
    /// </summary>
    public bool Expanded { get; }

    #endregion

}

