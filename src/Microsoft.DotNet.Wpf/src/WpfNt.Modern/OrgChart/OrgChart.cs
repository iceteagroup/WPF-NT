// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

/// <summary>
/// Displays an interactive hierarchy of people, departments, or assets.
/// </summary>
/// <remarks>
/// Multiple roots form a forest. Unknown parent identities are displayed as roots until the parent
/// is added. Root depth is zero. Branch visibility is separate from node ownership.
/// Dragging proposes a move only on drop; the control raises NodeMoving and then NodeMoved if accepted.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	var chart = new OrgChart { AllowDragReparent = true, CollapseBelow = 2 };
///	chart.Nodes.Add(new OrgNode { Id = "operations", Text = "Nadia", SubText = "VP Operations" });
///	chart.Nodes.Add(new OrgNode { Id = "support", ParentId = "operations", Text = "Leila" });
///	chart.NodeMoving += (sender, e) => e.Cancel = e.Node.Id == "operations";
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Nodes)), DefaultEvent(nameof(NodeClick))]
[Description("Displays an interactive organization hierarchy.")]
[System.Windows.Markup.ContentProperty(nameof(Nodes))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class OrgChart : ModernControl
{
    #region Constructors

    static OrgChart()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(OrgChart), new FrameworkPropertyMetadata(typeof(OrgChart)));
        FocusableProperty.OverrideMetadata(typeof(OrgChart), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(OrgChart), new FrameworkPropertyMetadata(true));
    }

    /// <summary>
    /// Creates an empty, top-down hierarchy with all branches initially expanded.
    /// </summary>
    public OrgChart()
    {
        // A pinch zooms it (Ctrl+wheel notches, docs/TOUCH.md).
        WpfNt.Windows.Input.TouchGestures.SetZoomsWithWheel(this, true);
        Nodes = new OrgNodeCollection();
        Nodes.Changed += NodesChanged;
        InitializeView();
    }

    #endregion

    #region Events

    /// <summary>
    /// Occurs when a node is activated with the pointer or keyboard.
    /// </summary>
    [Category("Action"), Description("Occurs when a node is activated.")]
    public event EventHandler<OrgNodeEventArgs> NodeClick;

    /// <summary>
    /// Raises NodeClick for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnNodeClick(OrgNodeEventArgs e) => NodeClick?.Invoke(this, e);

    /// <summary>
    /// Occurs when a node is double-clicked.
    /// </summary>
    [Category("Action"), Description("Occurs when a node is double-clicked.")]
    public event EventHandler<OrgNodeEventArgs> NodeDoubleClick;

    /// <summary>
    /// Raises NodeDoubleClick for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnNodeDoubleClick(OrgNodeEventArgs e) => NodeDoubleClick?.Invoke(this, e);

    /// <summary>
    /// Occurs before a valid proposed reparent operation; set Cancel to reject it.
    /// </summary>
    [Category("Action"), Description("Occurs before reparenting; set Cancel to reject the proposal.")]
    public event EventHandler<OrgNodeMoveEventArgs> NodeMoving;

    /// <summary>
    /// Raises NodeMoving for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnNodeMoving(OrgNodeMoveEventArgs e) => NodeMoving?.Invoke(this, e);

    /// <summary>
    /// Occurs after a reparent operation has been committed.
    /// </summary>
    [Category("Action"), Description("Occurs after the parent change is committed.")]
    public event EventHandler<OrgNodeMoveEventArgs> NodeMoved;

    /// <summary>
    /// Raises NodeMoved for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnNodeMoved(OrgNodeMoveEventArgs e) => NodeMoved?.Invoke(this, e);

    /// <summary>
    /// Occurs after a branch is expanded or collapsed through SetExpanded or the user.
    /// </summary>
    [Category("Action"), Description("Occurs after a branch expansion state changes.")]
    public event EventHandler<OrgNodeExpandEventArgs> ExpandChanged;

    /// <summary>
    /// Raises ExpandChanged for subscribers and derived controls.
    /// </summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnExpandChanged(OrgNodeExpandEventArgs e) => ExpandChanged?.Invoke(this, e);

    #endregion

    #region Dependency properties

    /// <summary>Identifies the <see cref="ChartLayout"/> dependency property.</summary>
    public static readonly DependencyProperty ChartLayoutProperty = DependencyProperty.Register(
        nameof(ChartLayout), typeof(OrgChartLayout), typeof(OrgChart),
        new FrameworkPropertyMetadata(OrgChartLayout.TopDown, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((OrgChart)d).InvalidateLayout()),
        v => Enum.IsDefined((OrgChartLayout)v));

    /// <summary>Identifies the <see cref="CollapseBelow"/> dependency property.</summary>
    public static readonly DependencyProperty CollapseBelowProperty = DependencyProperty.Register(
        nameof(CollapseBelow), typeof(int), typeof(OrgChart),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => { var c = (OrgChart)d; c.expansion.Clear(); c.InvalidateNodes(); }),
        v => (int)v >= -1);

    /// <summary>Identifies the <see cref="NodeTemplate"/> dependency property.</summary>
    public static readonly DependencyProperty NodeTemplateProperty = DependencyProperty.Register(
        nameof(NodeTemplate), typeof(Type), typeof(OrgChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => { var c = (OrgChart)d; c.DisposeTemplates(); c.InvalidateNodes(); }),
        TemplateTypes.IsValid);

    /// <summary>Identifies the <see cref="AllowDragReparent"/> dependency property.</summary>
    public static readonly DependencyProperty AllowDragReparentProperty = DependencyProperty.Register(
        nameof(AllowDragReparent), typeof(bool), typeof(OrgChart),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="ReportText"/> dependency property.</summary>
    public static readonly DependencyProperty ReportTextProperty = DependencyProperty.Register(
        nameof(ReportText), typeof(string), typeof(OrgChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="ReportsText"/> dependency property.</summary>
    public static readonly DependencyProperty ReportsTextProperty = DependencyProperty.Register(
        nameof(ReportsText), typeof(string), typeof(OrgChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="CollapseBranchText"/> dependency property.</summary>
    public static readonly DependencyProperty CollapseBranchTextProperty = DependencyProperty.Register(
        nameof(CollapseBranchText), typeof(string), typeof(OrgChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="ExpandBranchText"/> dependency property.</summary>
    public static readonly DependencyProperty ExpandBranchTextProperty = DependencyProperty.Register(
        nameof(ExpandBranchText), typeof(string), typeof(OrgChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    #endregion

    #region Properties

    /// <summary>
    /// Gets the owned nodes in sibling and root display order.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    [Category("Data"), Description("The owned hierarchy nodes in display order.")]
    public OrgNodeCollection Nodes { get; }

    /// <summary>
    /// Gets or sets the hierarchy direction.
    /// </summary>
    [DefaultValue(OrgChartLayout.TopDown), Category("Appearance"), Description("The direction of hierarchy levels.")]
    public OrgChartLayout ChartLayout
    {
        get => (OrgChartLayout)GetValue(ChartLayoutProperty);
        set => SetValue(ChartLayoutProperty, value);
    }

    /// <summary>
    /// Gets or sets the depth whose branches initially collapse; -1 expands all levels and roots have depth zero.
    /// </summary>
    /// <remarks>
    /// Zero shows only roots. One shows roots and their children. Explicit SetExpanded calls override
    /// this default. Changing this property clears all overrides and applies the new default.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///	chart.CollapseBelow = 1;
    ///	chart.SetExpanded(chart.Nodes[1], true); // Open a branch at the collapsed level.
    /// ]]>
    /// </code>
    /// </example>
    [DefaultValue(-1), Category("Behavior"), Description("The initial collapse depth; -1 expands all levels, roots have depth zero.")]
    public int CollapseBelow
    {
        get => (int)GetValue(CollapseBelowProperty);
        set => SetValue(CollapseBelowProperty, value);
    }

    /// <summary>
    /// Gets or sets the concrete UserControl type used as node content, or null for the standard presentation.
    /// </summary>
    /// <remarks>
    /// The type needs a public parameterless constructor. OrgChart owns the instances and drops them when
    /// their nodes become hidden or removed, or the template type changes. Tag and DataContext receive the OrgNode;
    /// implement IOrgNodeTemplate to receive node updates. The template's desired size determines node geometry.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///	chart.NodeTemplate = typeof(EmployeeNodeControl); // UserControl implementing IOrgNodeTemplate.
    /// ]]>
    /// </code>
    /// </example>
    [DefaultValue(null), Category("Appearance"), Description("The UserControl type used for custom node content.")]
    [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type NodeTemplate
    {
        get => TemplateTypes.Annotated(GetValue(NodeTemplateProperty));
        set => SetValue(NodeTemplateProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the user may drag a node onto a new parent; defaults to false.
    /// </summary>
    [DefaultValue(false), Category("Behavior"), Description("Whether dragging may propose a new parent.")]
    public bool AllowDragReparent
    {
        get => (bool)GetValue(AllowDragReparentProperty);
        set => SetValue(AllowDragReparentProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "{0} report" text.
    /// </summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text.
    /// {0} is the direct report count. Literal braces can be written as <c>{{</c> and <c>}}</c>.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} report”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string ReportText
    {
        get => (string)GetValue(ReportTextProperty);
        set => SetValue(ReportTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "{0} reports" text.
    /// </summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text.
    /// {0} is the direct report count. Literal braces can be written as <c>{{</c> and <c>}}</c>.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “{0} reports”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string ReportsText
    {
        get => (string)GetValue(ReportsTextProperty);
        set => SetValue(ReportsTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Collapse branch" text.
    /// </summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Collapse branch”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string CollapseBranchText
    {
        get => (string)GetValue(CollapseBranchTextProperty);
        set => SetValue(CollapseBranchTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized override for the "Expand branch" text.
    /// </summary>
    /// <remarks>
    /// The default is null, which selects the built-in text. An empty string suppresses the text.
    /// </remarks>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Overrides the built-in caption “Expand branch”. Null selects the current UI culture; an empty string suppresses the caption.")]
    public string ExpandBranchText
    {
        get => (string)GetValue(ExpandBranchTextProperty);
        set => SetValue(ExpandBranchTextProperty, value);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the effective expansion state, including CollapseBelow and explicit branch overrides.
    /// </summary>
    /// <param name="node">An owned node.</param>
    /// <returns>Whether children are shown when this node is visible.</returns>
    public bool IsExpanded(OrgNode node)
    {
        RequireOwned(node);
        return expansion.TryGetValue(node, out bool expanded) ? expanded : CollapseBelow < 0 || Depth(node) < CollapseBelow;
    }

    /// <summary>
    /// Expands or collapses a branch and raises ExpandChanged when the effective state changes.
    /// </summary>
    /// <param name="node">An owned node.</param>
    /// <param name="expanded">Whether to show its children.</param>
    public void SetExpanded(OrgNode node, bool expanded)
    {
        bool old = IsExpanded(node);
        expansion[node] = expanded;
        if (old == expanded)
        {
            return;
        }

        InvalidateNodes();
        OnExpandChanged(new OrgNodeExpandEventArgs(node, expanded));
    }

    /// <summary>
    /// Proposes a reparent operation through the same cancelable events as a drop.
    /// </summary>
    /// <remarks>
    /// Parent may be null to promote a node to a root. Programmatic moves do not require
    /// AllowDragReparent or an enabled control. Self-parenting and cycles return false.
    /// Reentrant moves and hierarchy mutations during NodeMoving invalidate the original proposal.
    /// </remarks>
    /// <param name="node">An owned node to move.</param>
    /// <param name="parent">An owned new parent, or null for a root.</param>
    /// <returns>True only when the move commits.</returns>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///	chart.MoveNode(chart.Nodes[1], chart.Nodes[0]);
    ///	chart.MoveNode(chart.Nodes[1], null); // Promote to a root.
    /// ]]>
    /// </code>
    /// </example>
    public bool MoveNode(OrgNode node, OrgNode parent)
    {
        RequireOwned(node);
        if (parent != null)
        {
            RequireOwned(parent);
        }

        if (moving || ReferenceEquals(node, parent) || node.ParentId == (parent?.Id ?? ""))
        {
            return false;
        }

        try
        {
            Nodes.ValidateParent(node, parent?.Id ?? "");
        }
        catch (ArgumentException)
        {
            return false;
        }

        var args = new OrgNodeMoveEventArgs(node, ParentOf(node), parent);
        int before = revision;
        moving = true;
        try
        {
            OnNodeMoving(args);
            if (args.Cancel || before != revision || node.Owner != Nodes || (parent != null && parent.Owner != Nodes) ||
                (userMove && (!IsEnabled || !AllowDragReparent)))
            {
                return false;
            }

            node.ParentId = parent?.Id ?? "";
            OnNodeMoved(args);
            return true;
        }
        finally
        {
            moving = false;
        }
    }

    #endregion

    #region Implementation

    private int revision;
    private bool moving, buildingTemplates, userMove;
    private readonly Dictionary<OrgNode, bool> expansion = new();
    private readonly Dictionary<OrgNode, FrameworkElement> templates = new();

    private void RequireOwned(OrgNode node)
    {
        if (node == null || node.Owner != Nodes)
        {
            throw new ArgumentException("Node must belong to this chart.", nameof(node));
        }
    }

    private OrgNode ParentOf(OrgNode node)
    {
        if (string.IsNullOrEmpty(node.ParentId))
        {
            return null;
        }

        foreach (OrgNode n in Nodes)
        {
            if (n.Id == node.ParentId)
            {
                return n;
            }
        }

        return null;
    }

    private int Depth(OrgNode node)
    {
        int depth = 0;
        while ((node = ParentOf(node)) != null)
        {
            depth++;
        }

        return depth;
    }

    private bool IsNodeVisible(OrgNode node)
    {
        while ((node = ParentOf(node)) != null)
        {
            if (!IsExpanded(node))
            {
                return false;
            }
        }

        return true;
    }

    private void NodesChanged(object sender, EventArgs e) => InvalidateNodes();

    private void InvalidateNodes()
    {
        unchecked
        {
            revision++;
        }

        foreach (OrgNode node in expansion.Keys.Where(n => n.Owner != Nodes).ToArray())
        {
            expansion.Remove(node);
        }

        ReconcileTemplates();
        InvalidateLayout();
    }

    private void DisposeTemplates()
    {
        foreach (FrameworkElement control in templates.Values)
        {
            RemoveVisualChild(control);
            (control as IDisposable)?.Dispose();
        }

        templates.Clear();
    }

    private void ReconcileTemplates()
    {
        if (buildingTemplates)
        {
            return;
        }

        buildingTemplates = true;
        try
        {
            HashSet<OrgNode> visible = NodeTemplate == null ? new HashSet<OrgNode>() : new HashSet<OrgNode>(Nodes.Where(IsNodeVisible));
            foreach (OrgNode node in templates.Keys.Where(n => !visible.Contains(n)).ToArray())
            {
                FrameworkElement control = templates[node];
                templates.Remove(node);
                RemoveVisualChild(control);
                (control as IDisposable)?.Dispose();
            }

            foreach (OrgNode node in visible)
            {
                if (!templates.TryGetValue(node, out FrameworkElement control))
                {
                    control = TemplateTypes.Create(NodeTemplate);
                    control.Tag = node;
                    control.DataContext = node;
                    if (control is IOrgNodeTemplate template)
                    {
                        template.Node = node;
                    }

                    templates.Add(node, control);
                    AddVisualChild(control);
                }
                else if (control is IOrgNodeTemplate template)
                {
                    template.Node = node;
                }
            }
        }
        finally
        {
            buildingTemplates = false;
        }
    }

    #endregion
}
