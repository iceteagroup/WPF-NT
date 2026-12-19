// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using WpfNt.Accessibility.MacOS.Native;

namespace WpfNt.Accessibility.MacOS;

/// <summary>NSAccessibility roles, subroles and values of snapshot nodes (pure mapping, tested on every OS).</summary>
internal static class MacRoles
{
    /// <summary>The role and subrole of a node (AppKit's <c>NSAccessibilityRole</c> string values).</summary>
    internal static (string Role, string? Subrole) Role(AccessibleNode node) => node.ControlType switch
    {
        _ when node.ControlType == AutomationControlType.Button => ("AXButton", null),
        _ when node.ControlType == AutomationControlType.CheckBox => ("AXCheckBox", null),
        _ when node.ControlType == AutomationControlType.RadioButton => ("AXRadioButton", null),
        _ when node.ControlType == AutomationControlType.Edit => (node.MultiLine ? "AXTextArea" : "AXTextField", node.Password ? "AXSecureTextField" : null),
        _ when node.ControlType == AutomationControlType.Text => ("AXStaticText", null),
        _ when node.ControlType == AutomationControlType.ComboBox => ((node.Features & NodeFeatures.EditableText) != 0 || (node.Features & NodeFeatures.Value) != 0 && !node.ReadOnly ? "AXComboBox" : "AXPopUpButton", null),
        _ when node.ControlType == AutomationControlType.List => ("AXList", null),
        _ when node.ControlType == AutomationControlType.ListItem => ("AXStaticText", null),
        _ when node.ControlType == AutomationControlType.Menu => ("AXMenu", null),
        _ when node.ControlType == AutomationControlType.MenuBar => ("AXMenuBar", null),
        _ when node.ControlType == AutomationControlType.MenuItem => ("AXMenuItem", null),
        _ when node.ControlType == AutomationControlType.Tab => ("AXTabGroup", null),
        _ when node.ControlType == AutomationControlType.TabItem => ("AXRadioButton", "AXTabButton"),
        _ when node.ControlType == AutomationControlType.Slider => ("AXSlider", null),
        _ when node.ControlType == AutomationControlType.ProgressBar => ("AXProgressIndicator", null),
        _ when node.ControlType == AutomationControlType.ScrollBar => ("AXScrollBar", null),
        _ when node.ControlType == AutomationControlType.Spinner => ("AXIncrementor", null),
        _ when node.ControlType == AutomationControlType.Hyperlink => ("AXLink", null),
        _ when node.ControlType == AutomationControlType.Image => ("AXImage", null),
        _ when node.ControlType == AutomationControlType.ToolBar => ("AXToolbar", null),
        _ when node.ControlType == AutomationControlType.ToolTip => ("AXHelpTag", null),
        _ when node.ControlType == AutomationControlType.Tree => ("AXOutline", null),
        _ when node.ControlType == AutomationControlType.TreeItem => ("AXRow", "AXOutlineRow"),
        _ when node.ControlType == AutomationControlType.DataGrid || node.ControlType == AutomationControlType.Table => ("AXTable", null),
        _ when node.ControlType == AutomationControlType.DataItem => ("AXRow", "AXTableRow"),
        _ when node.ControlType == AutomationControlType.HeaderItem => ("AXButton", "AXSortButton"),
        _ when node.ControlType == AutomationControlType.Header => ("AXGroup", null),
        _ when node.ControlType == AutomationControlType.Document => ("AXTextArea", null),
        _ when node.ControlType == AutomationControlType.SplitButton => ("AXMenuButton", null),
        _ when node.ControlType == AutomationControlType.Separator => ("AXSplitter", null),
        _ when node.ControlType == AutomationControlType.Calendar => ("AXGroup", null),
        _ when node.ControlType == AutomationControlType.StatusBar => ("AXGroup", null),
        _ when node.ControlType == AutomationControlType.Window => ("AXGroup", null),
        _ when (node.Features & NodeFeatures.GridItem) != 0 => ("AXCell", null),
        _ => ("AXGroup", null),
    };

    /// <summary>
    /// The value of a node (autoreleased, or zero): the toggle state of check boxes and radio buttons (0, 1, 2 mixed),
    /// a range's value, the text of edits and documents, a label's text, a combo box's selection, the selection state
    /// of tabs.
    /// </summary>
    internal static nint Value(AccessibleNode node, bool staticText)
    {
        if (staticText)
        {
            return ObjC.NSString(node.Text ?? node.Name);
        }

        if (node.Toggle is { } toggle)
        {
            return ObjC.NSNumber(toggle switch { ToggleState.On => 1L, ToggleState.Indeterminate => 2L, _ => 0L });
        }

        if (node.ControlType == AutomationControlType.RadioButton || node.ControlType == AutomationControlType.TabItem)
        {
            return ObjC.NSNumber(node.Selected ? 1L : 0L);
        }

        if (node.Range is { } range)
        {
            return ObjC.NSNumber(range.Value);
        }

        if (node.Text is { } text && (node.Features & NodeFeatures.Text) != 0)
        {
            return ObjC.NSString(text);
        }

        return node.Value is { } value ? ObjC.NSString(value) : 0;
    }
}
