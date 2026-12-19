// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace WpfNt.Accessibility.AtSpi;

/// <summary>AT-SPI2 roles (<c>AtspiRole</c>, at-spi2-core's atspi-constants.h).</summary>
internal enum AtSpiRole : uint
{
    Invalid = 0,
    Alert = 2,
    Calendar = 5,
    CheckBox = 7,
    CheckMenuItem = 8,
    ColumnHeader = 10,
    ComboBox = 11,
    Dialog = 16,
    Filler = 20,
    Frame = 23,
    Image = 27,
    Label = 29,
    List = 31,
    ListItem = 32,
    Menu = 33,
    MenuBar = 34,
    MenuItem = 35,
    PageTab = 37,
    PageTabList = 38,
    Panel = 39,
    PasswordText = 40,
    PopupMenu = 41,
    ProgressBar = 42,
    PushButton = 43,
    RadioButton = 44,
    RadioMenuItem = 45,
    RowHeader = 47,
    ScrollBar = 48,
    ScrollPane = 49,
    Separator = 50,
    Slider = 51,
    SpinButton = 52,
    SplitPane = 53,
    StatusBar = 54,
    Table = 55,
    TableCell = 56,
    TableColumnHeader = 57,
    TableRowHeader = 58,
    Text = 61,
    ToggleButton = 62,
    ToolBar = 63,
    ToolTip = 64,
    Tree = 65,
    TreeTable = 66,
    Unknown = 67,
    Window = 69,
    Header = 71,
    Application = 75,
    Entry = 79,
    DocumentFrame = 82,
    Link = 88,
    TableRow = 90,
    TreeItem = 91,
    DocumentText = 94,
    ListBox = 98,
    Grouping = 99,
    TitleBar = 104,
}

/// <summary>AT-SPI2 states (<c>AtspiStateType</c>).</summary>
internal enum AtSpiState
{
    Active = 1,
    Armed = 2,
    Busy = 3,
    Checked = 4,
    Collapsed = 5,
    Defunct = 6,
    Editable = 7,
    Enabled = 8,
    Expandable = 9,
    Expanded = 10,
    Focusable = 11,
    Focused = 12,
    HasTooltip = 13,
    Horizontal = 14,
    Iconified = 15,
    Modal = 16,
    MultiLine = 17,
    Multiselectable = 18,
    Opaque = 19,
    Pressed = 20,
    Resizable = 21,
    Selectable = 22,
    Selected = 23,
    Sensitive = 24,
    Showing = 25,
    SingleLine = 26,
    Stale = 27,
    Transient = 28,
    Vertical = 29,
    Visible = 30,
    ManagesDescendants = 31,
    Indeterminate = 32,
    Required = 33,
    Truncated = 34,
    Animated = 35,
    InvalidEntry = 36,
    SupportsAutocompletion = 37,
    SelectableText = 38,
    IsDefault = 39,
    Visited = 40,
    Checkable = 41,
    HasPopup = 42,
    ReadOnly = 43,
}

/// <summary>Maps snapshot nodes to AT-SPI2 roles and states.</summary>
internal static class AtSpiMapping
{
    public static AtSpiRole RoleOf(AccessibleNode node, AccessibleNode? parent)
    {
        if (node.ParentId == 0)
        {
            return node.Popup
                ? (node.ControlType == AutomationControlType.Menu ? AtSpiRole.PopupMenu : node.ControlType == AutomationControlType.ToolTip ? AtSpiRole.ToolTip : AtSpiRole.Window)
                : node.Modal ? AtSpiRole.Dialog : AtSpiRole.Frame;
        }

        if ((node.Features & NodeFeatures.GridItem) != 0 && node.ControlType is not (AutomationControlType.HeaderItem or AutomationControlType.ListItem or AutomationControlType.TreeItem))
        {
            return AtSpiRole.TableCell;
        }

        bool toggle = (node.Features & NodeFeatures.Toggle) != 0;
        return node.ControlType switch
        {
            AutomationControlType.Button when toggle => AtSpiRole.ToggleButton,
            AutomationControlType.Button or AutomationControlType.SplitButton => AtSpiRole.PushButton,
            AutomationControlType.Calendar => AtSpiRole.Calendar,
            AutomationControlType.CheckBox => AtSpiRole.CheckBox,
            AutomationControlType.ComboBox => AtSpiRole.ComboBox,
            AutomationControlType.Edit when node.Password => AtSpiRole.PasswordText,
            AutomationControlType.Edit when node.MultiLine => AtSpiRole.Text,
            AutomationControlType.Edit => AtSpiRole.Entry,
            AutomationControlType.Hyperlink => AtSpiRole.Link,
            AutomationControlType.Image => AtSpiRole.Image,
            AutomationControlType.ListItem => AtSpiRole.ListItem,
            AutomationControlType.List => AtSpiRole.ListBox,
            AutomationControlType.Menu => AtSpiRole.Menu,
            AutomationControlType.MenuBar => AtSpiRole.MenuBar,
            AutomationControlType.MenuItem when toggle => AtSpiRole.CheckMenuItem,
            AutomationControlType.MenuItem => AtSpiRole.MenuItem,
            AutomationControlType.ProgressBar => AtSpiRole.ProgressBar,
            AutomationControlType.RadioButton => AtSpiRole.RadioButton,
            AutomationControlType.ScrollBar => AtSpiRole.ScrollBar,
            AutomationControlType.Slider => AtSpiRole.Slider,
            AutomationControlType.Spinner => AtSpiRole.SpinButton,
            AutomationControlType.StatusBar => AtSpiRole.StatusBar,
            AutomationControlType.Tab => AtSpiRole.PageTabList,
            AutomationControlType.TabItem => AtSpiRole.PageTab,
            AutomationControlType.Text => AtSpiRole.Label,
            AutomationControlType.ToolBar => AtSpiRole.ToolBar,
            AutomationControlType.ToolTip => AtSpiRole.ToolTip,
            AutomationControlType.Tree => AtSpiRole.Tree,
            AutomationControlType.TreeItem => AtSpiRole.TreeItem,
            AutomationControlType.Group => AtSpiRole.Grouping,
            AutomationControlType.Thumb => AtSpiRole.Filler,
            AutomationControlType.DataGrid or AutomationControlType.Table => AtSpiRole.Table,
            AutomationControlType.DataItem when parent is { ControlType: AutomationControlType.DataGrid or AutomationControlType.Table } => AtSpiRole.TableRow,
            AutomationControlType.DataItem => AtSpiRole.ListItem,
            AutomationControlType.Document => AtSpiRole.DocumentText,
            AutomationControlType.Header => AtSpiRole.Panel,
            AutomationControlType.HeaderItem when parent is { ControlType: AutomationControlType.DataItem } => AtSpiRole.TableRowHeader,
            AutomationControlType.HeaderItem => AtSpiRole.TableColumnHeader,
            AutomationControlType.TitleBar => AtSpiRole.TitleBar,
            AutomationControlType.Separator => AtSpiRole.Separator,
            AutomationControlType.Window => AtSpiRole.Window,
            AutomationControlType.Pane when (node.Features & NodeFeatures.Scroll) != 0 => AtSpiRole.ScrollPane,
            AutomationControlType.Pane or AutomationControlType.Custom => AtSpiRole.Panel,
            _ => AtSpiRole.Unknown,
        };
    }

    public static string RoleName(AtSpiRole role) => role switch
    {
        AtSpiRole.Alert => "alert",
        AtSpiRole.Calendar => "calendar",
        AtSpiRole.CheckBox => "check box",
        AtSpiRole.CheckMenuItem => "check menu item",
        AtSpiRole.ColumnHeader => "column header",
        AtSpiRole.ComboBox => "combo box",
        AtSpiRole.Dialog => "dialog",
        AtSpiRole.Filler => "filler",
        AtSpiRole.Frame => "frame",
        AtSpiRole.Image => "image",
        AtSpiRole.Label => "label",
        AtSpiRole.List => "list",
        AtSpiRole.ListItem => "list item",
        AtSpiRole.Menu => "menu",
        AtSpiRole.MenuBar => "menu bar",
        AtSpiRole.MenuItem => "menu item",
        AtSpiRole.PageTab => "page tab",
        AtSpiRole.PageTabList => "page tab list",
        AtSpiRole.Panel => "panel",
        AtSpiRole.PasswordText => "password text",
        AtSpiRole.PopupMenu => "popup menu",
        AtSpiRole.ProgressBar => "progress bar",
        AtSpiRole.PushButton => "push button",
        AtSpiRole.RadioButton => "radio button",
        AtSpiRole.RadioMenuItem => "radio menu item",
        AtSpiRole.RowHeader => "row header",
        AtSpiRole.ScrollBar => "scroll bar",
        AtSpiRole.ScrollPane => "scroll pane",
        AtSpiRole.Separator => "separator",
        AtSpiRole.Slider => "slider",
        AtSpiRole.SpinButton => "spin button",
        AtSpiRole.SplitPane => "split pane",
        AtSpiRole.StatusBar => "status bar",
        AtSpiRole.Table => "table",
        AtSpiRole.TableCell => "table cell",
        AtSpiRole.TableColumnHeader => "table column header",
        AtSpiRole.TableRowHeader => "table row header",
        AtSpiRole.Text => "text",
        AtSpiRole.ToggleButton => "toggle button",
        AtSpiRole.ToolBar => "tool bar",
        AtSpiRole.ToolTip => "tool tip",
        AtSpiRole.Tree => "tree",
        AtSpiRole.TreeTable => "tree table",
        AtSpiRole.Window => "window",
        AtSpiRole.Header => "header",
        AtSpiRole.Application => "application",
        AtSpiRole.Entry => "entry",
        AtSpiRole.DocumentFrame => "document frame",
        AtSpiRole.Link => "link",
        AtSpiRole.TableRow => "table row",
        AtSpiRole.TreeItem => "tree item",
        AtSpiRole.DocumentText => "document text",
        AtSpiRole.ListBox => "list box",
        AtSpiRole.Grouping => "grouping",
        AtSpiRole.TitleBar => "title bar",
        _ => "unknown",
    };

    /// <summary>The node's states as a 64-bit set (bit n is <see cref="AtSpiState"/> n).</summary>
    public static ulong StatesOf(AccessibleNode node, AccessibilitySnapshot snapshot)
    {
        ulong s = 0;
        void Set(AtSpiState state) => s |= 1UL << (int)state;

        if (node.Enabled)
        {
            Set(AtSpiState.Enabled);
            Set(AtSpiState.Sensitive);
        }

        if (!node.Offscreen)
        {
            Set(AtSpiState.Visible);
            Set(AtSpiState.Showing);
        }

        if (node.Focusable)
        {
            Set(AtSpiState.Focusable);
        }

        if (node.Focused && snapshot.Focused == node.Id)
        {
            Set(AtSpiState.Focused);
        }

        if (node.ParentId == 0)
        {
            if (node.Active)
            {
                Set(AtSpiState.Active);
            }

            if (node.Modal)
            {
                Set(AtSpiState.Modal);
            }

            if (!node.Popup)
            {
                Set(AtSpiState.Resizable);
            }
        }

        NodeFeatures f = node.Features;
        if ((f & NodeFeatures.Toggle) != 0)
        {
            Set(AtSpiState.Checkable);
            if (node.Toggle == ToggleState.On)
            {
                Set(AtSpiState.Checked);
                if (node.ControlType == AutomationControlType.Button)
                {
                    Set(AtSpiState.Pressed);
                }
            }
            else if (node.Toggle == ToggleState.Indeterminate)
            {
                Set(AtSpiState.Indeterminate);
            }
        }

        if ((f & NodeFeatures.SelectionItem) != 0)
        {
            Set(AtSpiState.Selectable);
            if (node.Selected)
            {
                Set(AtSpiState.Selected);
                if (node.ControlType == AutomationControlType.RadioButton)
                {
                    Set(AtSpiState.Checked);
                }
            }

            if (node.ControlType == AutomationControlType.RadioButton)
            {
                Set(AtSpiState.Checkable);
            }
        }

        if ((f & NodeFeatures.ExpandCollapse) != 0 && node.Expansion is { } expansion && expansion != ExpandCollapseState.LeafNode)
        {
            Set(AtSpiState.Expandable);
            Set(expansion == ExpandCollapseState.Collapsed ? AtSpiState.Collapsed : AtSpiState.Expanded);
        }

        if ((f & NodeFeatures.Selection) != 0 && node.MultipleSelection)
        {
            Set(AtSpiState.Multiselectable);
        }

        if ((f & NodeFeatures.Text) != 0)
        {
            Set(AtSpiState.SelectableText);
            if (node.ControlType is AutomationControlType.Edit or AutomationControlType.Document)
            {
                Set(node.MultiLine ? AtSpiState.MultiLine : AtSpiState.SingleLine);
            }
        }

        if ((f & NodeFeatures.EditableText) != 0 && !node.ReadOnly)
        {
            Set(AtSpiState.Editable);
        }
        else if (node.ReadOnly && (f & (NodeFeatures.Value | NodeFeatures.RangeValue | NodeFeatures.Text)) != 0 && node.ControlType is AutomationControlType.Edit or AutomationControlType.Document or AutomationControlType.Slider or AutomationControlType.Spinner)
        {
            Set(AtSpiState.ReadOnly);
        }

        switch (node.Orientation)
        {
            case AutomationOrientation.Horizontal:
                Set(AtSpiState.Horizontal);
                break;
            case AutomationOrientation.Vertical:
                Set(AtSpiState.Vertical);
                break;
        }

        if (node.Required)
        {
            Set(AtSpiState.Required);
        }

        if (node.IsDefault)
        {
            Set(AtSpiState.IsDefault);
        }

        if (node.HasPopup)
        {
            Set(AtSpiState.HasPopup);
        }

        if (node.HelpText.Length > 0)
        {
            Set(AtSpiState.HasTooltip);
        }

        return s;
    }

    /// <summary>The name of a state in events (<c>object:state-changed:&lt;name&gt;</c>).</summary>
    public static string StateName(AtSpiState state) => state switch
    {
        AtSpiState.MultiLine => "multi-line",
        AtSpiState.SingleLine => "single-line",
        AtSpiState.ManagesDescendants => "manages-descendants",
        AtSpiState.InvalidEntry => "invalid-entry",
        AtSpiState.SupportsAutocompletion => "supports-autocompletion",
        AtSpiState.SelectableText => "selectable-text",
        AtSpiState.IsDefault => "is-default",
        AtSpiState.HasTooltip => "has-tooltip",
        AtSpiState.HasPopup => "has-popup",
        AtSpiState.ReadOnly => "read-only",
        _ => state.ToString().ToLowerInvariant(),
    };
}
