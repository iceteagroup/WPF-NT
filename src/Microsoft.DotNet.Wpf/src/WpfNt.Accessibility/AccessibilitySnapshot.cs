// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace WpfNt.Accessibility;

/// <summary>
/// WPF's automation tree at one moment, as the platform bridges read it (the model of the Android and iOS bridges,
/// shared by the desktop bridges): the UI thread walks the automation peers of the visible windows and records each
/// node's role, name, state, bounds and patterns; a platform thread answers from it without touching WPF.
/// </summary>
internal sealed class AccessibilitySnapshot
{
    public AccessibilitySnapshot(Dictionary<int, AccessibleNode> nodes, int[] windows, int focused)
    {
        Nodes = nodes;
        Windows = windows;
        Focused = focused;
    }

    /// <summary>Gets the nodes by id.</summary>
    public Dictionary<int, AccessibleNode> Nodes { get; }

    /// <summary>Gets the ids of the window nodes (top-level windows, then popups), the children of the application.</summary>
    public int[] Windows { get; }

    /// <summary>Gets the id of the node with the keyboard focus, or 0.</summary>
    public int Focused { get; }

    public AccessibleNode? Get(int id) => Nodes.TryGetValue(id, out AccessibleNode? node) ? node : null;
}

/// <summary>What a node supports (its automation patterns and text).</summary>
[System.Flags]
internal enum NodeFeatures
{
    None = 0,
    Invoke = 1,
    Toggle = 2,
    SelectionItem = 4,
    ExpandCollapse = 8,
    Value = 16,
    RangeValue = 32,
    Scroll = 64,
    Selection = 128,
    Text = 256,
    EditableText = 512,
    Grid = 1024,
    GridItem = 2048,
}

/// <summary>One automation peer in a snapshot. Bounds are screen device pixels.</summary>
internal sealed class AccessibleNode
{
    public AccessibleNode(int id, int parentId, AutomationPeer peer, UIElement element)
    {
        Id = id;
        ParentId = parentId;
        Peer = peer;
        Element = element;
    }

    public int Id { get; }

    /// <summary>Gets the parent's id; 0 for windows (their parent is the application).</summary>
    public int ParentId { get; }

    /// <summary>Gets the id of the window node the node is in.</summary>
    public int WindowId { get; set; }

    public List<int> Children { get; } = new();

    /// <summary>Gets the peer (UI thread only).</summary>
    public AutomationPeer Peer { get; }

    /// <summary>Gets the element that shows the node, or the nearest one for a drawn part (UI thread only).</summary>
    public UIElement Element { get; }

    public AutomationControlType ControlType { get; set; }

    public string Name { get; set; } = string.Empty;

    public string HelpText { get; set; } = string.Empty;

    public string AutomationId { get; set; } = string.Empty;

    public string ClassName { get; set; } = string.Empty;

    public string ItemStatus { get; set; } = string.Empty;

    public string AcceleratorKey { get; set; } = string.Empty;

    public string AccessKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the bounds on the screen (device pixels).</summary>
    public Rect Bounds { get; set; }

    /// <summary>Gets or sets the window's origin on the screen (device pixels).</summary>
    public Point WindowOrigin { get; set; }

    public bool Enabled { get; set; }

    public bool Focusable { get; set; }

    public bool Focused { get; set; }

    public bool Offscreen { get; set; }

    public bool Password { get; set; }

    public bool Required { get; set; }

    public bool IsDefault { get; set; }

    public bool MultiLine { get; set; }

    public bool ReadOnly { get; set; }

    public bool HasPopup { get; set; }

    public AutomationOrientation Orientation { get; set; }

    public NodeFeatures Features { get; set; }

    public ToggleState? Toggle { get; set; }

    public bool Selected { get; set; }

    public ExpandCollapseState? Expansion { get; set; }

    public string? Value { get; set; }

    public (double Minimum, double Maximum, double Value, double SmallChange)? Range { get; set; }

    public bool MultipleSelection { get; set; }

    /// <summary>Gets or sets the text (Text interface): an edit's value, a label's name, a document's text, the selection of a named combo box.</summary>
    public string? Text { get; set; }

    /// <summary>Gets or sets the caret offset in <see cref="Text"/>, or -1.</summary>
    public int Caret { get; set; } = -1;

    /// <summary>Gets or sets the selected text range (start, end), when there is one.</summary>
    public (int Start, int End)? TextSelection { get; set; }

    public (int Rows, int Columns)? Grid { get; set; }

    public (int Row, int Column, int RowSpan, int ColumnSpan)? GridItem { get; set; }

    public AutomationLiveSetting LiveSetting { get; set; }

    /// <summary>Gets or sets the id of the node that labels this one (<c>AutomationProperties.LabeledBy</c>), or 0.</summary>
    public int LabeledBy { get; set; }

    /// <summary>Window nodes: whether the window is active, a dialog (owned and modal) or a popup.</summary>
    public bool Active { get; set; }

    public bool Modal { get; set; }

    public bool Popup { get; set; }
}
