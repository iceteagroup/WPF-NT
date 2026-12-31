// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;

namespace System.Windows.Controls.Suite;

/// <summary>What a <see cref="DockPane"/> is for.</summary>
public enum DockPaneKind
{
    /// <summary>A supporting pane at the edges: an explorer, properties, a log. Closing it hides it.</summary>
    Tool,

    /// <summary>What the user works on: a tab of the document area. Closing it removes it.</summary>
    Document,
}

/// <summary>Where a <see cref="DockPane"/> is.</summary>
public enum DockPaneState
{
    /// <summary>In the workspace: at an edge, beside another pane or in the document area.</summary>
    Docked,

    /// <summary>Behind a button at the edge of the workspace; it slides out over the other panes.</summary>
    AutoHidden,

    /// <summary>In a window of its own.</summary>
    Floating,

    /// <summary>Closed. It comes back where it was with <see cref="DockPane.Open"/>.</summary>
    Hidden,
}

/// <summary>An edge of the workspace or of a pane. The edges are physical: they do not swap in right-to-left.</summary>
public enum DockEdge
{
    /// <summary>The left edge.</summary>
    Left,

    /// <summary>The top edge.</summary>
    Top,

    /// <summary>The right edge.</summary>
    Right,

    /// <summary>The bottom edge.</summary>
    Bottom,
}

/// <summary>The places the user may bring a <see cref="DockPane"/> to.</summary>
[Flags]
public enum DockPlaces
{
    /// <summary>The user cannot move the pane.</summary>
    None = 0,

    /// <summary>The left side.</summary>
    Left = 1,

    /// <summary>The top.</summary>
    Top = 2,

    /// <summary>The right side.</summary>
    Right = 4,

    /// <summary>The bottom.</summary>
    Bottom = 8,

    /// <summary>The document area.</summary>
    Documents = 16,

    /// <summary>A window of its own.</summary>
    Floating = 32,

    /// <summary>Behind a button at the edge.</summary>
    AutoHide = 64,

    /// <summary>Everywhere.</summary>
    All = Left | Top | Right | Bottom | Documents | Floating | AutoHide,
}

/// <summary>What closing a <see cref="DockPane"/> does with it.</summary>
public enum DockCloseAction
{
    /// <summary>A tool pane is hidden, a document is removed.</summary>
    Default,

    /// <summary>The pane is hidden and keeps its content.</summary>
    Hide,

    /// <summary>The pane is taken out of the workspace.</summary>
    Remove,
}

/// <summary>The data of the events of a <see cref="DockWorkspace"/> about one pane.</summary>
public class DockPaneEventArgs(DockPane pane) : EventArgs
{
    /// <summary>The pane.</summary>
    public DockPane Pane { get; } = pane;
}

/// <summary>The data of <see cref="DockWorkspace.PaneClosing"/>.</summary>
public class DockPaneClosingEventArgs(DockPane pane) : CancelEventArgs
{
    /// <summary>The pane.</summary>
    public DockPane Pane { get; } = pane;
}

/// <summary>The data of <see cref="DockWorkspace.PaneStateChanged"/>.</summary>
public class DockPaneStateChangedEventArgs(DockPane pane, DockPaneState oldState) : DockPaneEventArgs(pane)
{
    /// <summary>The state before the change.</summary>
    public DockPaneState OldState { get; } = oldState;
}

/// <summary>
///  The data of <see cref="DockWorkspace.PaneRequested"/>: a layout that is being loaded names a pane that the workspace
///  does not have. Set <see cref="Pane"/> to create it, or leave it to go on without.
/// </summary>
public class DockPaneRequestedEventArgs(string name) : EventArgs
{
    /// <summary>The <see cref="DockPane.LayoutName"/> of the pane when the layout was saved.</summary>
    public string Name { get; } = name;

    /// <summary>The pane for the name.</summary>
    public DockPane? Pane { get; set; }
}

/// <summary>The data of <see cref="DockWorkspace.PaneMenuOpening"/>: change the items of the menu, or cancel it.</summary>
public class DockPaneMenuEventArgs(DockPane pane, ContextMenu menu) : CancelEventArgs
{
    /// <summary>The pane the menu is for.</summary>
    public DockPane Pane { get; } = pane;

    /// <summary>The menu that is about to open.</summary>
    public ContextMenu Menu { get; } = menu;
}
