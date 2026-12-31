// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Accessibility;

namespace WpfNt.Platform.Browser;

/// <summary>
/// The ARIA elements of a window from WPF's automation tree (docs/ACCESSIBILITY.md, "Browser"): the nodes of an
/// <see cref="AccessibilitySnapshot"/> by control type, without the layout nodes that have no name.
/// </summary>
internal sealed class AriaMapping
{
    private readonly AccessibilitySnapshot _snapshot;
    private readonly AccessibleNode _window;
    private readonly double _scale;
    private AriaNode _root = null!;

    private AriaMapping(AccessibilitySnapshot snapshot, AccessibleNode window, double scale)
    {
        _snapshot = snapshot;
        _window = window;
        _scale = scale > 0 ? scale : 1;
    }

    /// <summary>Gets, for each node of the window, the id of its element, or of the nearest container that has one.</summary>
    internal Dictionary<int, int> Elements { get; } = new();

    internal AriaNode Root => _root;

    /// <summary>Builds the elements of a window; <paramref name="scale"/>: device pixels per CSS pixel.</summary>
    internal static AriaMapping Build(AccessibilitySnapshot snapshot, AccessibleNode window, double scale)
    {
        var mapping = new AriaMapping(snapshot, window, scale);
        var root = new AriaNode(window.Id) { Role = window.Modal ? "dialog" : window.Popup ? "group" : "region", Bounds = mapping.BoundsOf(window) };
        root.Set("aria-label", window.Name);
        root.Set("aria-description", window.HelpText);
        if (window.Modal)
        {
            root.Set("aria-modal", true);
        }

        mapping._root = root;
        mapping.Elements[window.Id] = window.Id;
        mapping.AddChildren(window, root);
        return mapping;
    }

    private (double, double, double, double) BoundsOf(AccessibleNode node)
    {
        Rect b = node.Bounds;
        return ((b.X - _window.WindowOrigin.X) / _scale, (b.Y - _window.WindowOrigin.Y) / _scale, b.Width / _scale, b.Height / _scale);
    }

    /// <summary>The role of a node: null for static text, "" for a node without an element of its own.</summary>
    private string? RoleOf(AccessibleNode node, string? parentRole)
    {
        bool cell = (node.Features & NodeFeatures.GridItem) != 0 && parentRole is "row" or "grid";
        switch (node.ControlType)
        {
            case AutomationControlType.HeaderItem:
                return parentRole is "row" && _snapshot.Get(node.ParentId)?.ControlType == AutomationControlType.DataItem ? "rowheader" : parentRole is "row" ? "columnheader" : "button";
            case AutomationControlType.DataItem:
                return "row";
            case AutomationControlType.Header when parentRole is "grid":
                return "row";
        }

        if (cell)
        {
            return "gridcell";
        }

        switch (node.ControlType)
        {
            case AutomationControlType.Text:
                return null;
            case AutomationControlType.Button or AutomationControlType.SplitButton:
                return "button";
            case AutomationControlType.CheckBox:
                return "checkbox";
            case AutomationControlType.RadioButton:
                return "radio";
            case AutomationControlType.Hyperlink:
                return "link";
            case AutomationControlType.Edit:
                return "textbox";
            case AutomationControlType.Document:
                return (node.Features & NodeFeatures.EditableText) != 0 || node.Element is RichTextBox ? "textbox" : "document";
            case AutomationControlType.ComboBox:
                return "combobox";
            case AutomationControlType.List:
                return HasControls(node) ? "list" : "listbox";
            case AutomationControlType.ListItem:
                return parentRole is "listbox" ? "option" : "listitem";
            case AutomationControlType.DataGrid or AutomationControlType.Table:
                return "grid";
            case AutomationControlType.Tree:
                return "tree";
            case AutomationControlType.TreeItem:
                return "treeitem";
            case AutomationControlType.Tab:
                return "tablist";
            case AutomationControlType.TabItem:
                return "tab";
            case AutomationControlType.MenuBar:
                return "menubar";
            case AutomationControlType.Menu:
                return _window.Popup ? "menu" : "menubar";
            case AutomationControlType.MenuItem:
                return node.Toggle == ToggleState.On ? "menuitemcheckbox" : "menuitem";
            case AutomationControlType.ToolBar:
                return "toolbar";
            case AutomationControlType.StatusBar:
                return "status";
            case AutomationControlType.Slider:
                return "slider";
            case AutomationControlType.ProgressBar:
                return "progressbar";
            case AutomationControlType.Spinner:
                return "spinbutton";
            case AutomationControlType.ToolTip:
                return "tooltip";
            case AutomationControlType.Image:
                return node.Name.Length == 0 ? "" : "img";
            case AutomationControlType.ScrollBar or AutomationControlType.Thumb or AutomationControlType.Separator or AutomationControlType.TitleBar:
                return "";
            default:
                return node.Name.Length == 0 ? "" : "group";
        }
    }

    /// <summary>
    /// Whether the items of a list have controls in them (a button, a text box): the content of an option of a list box is
    /// only its name for assistive technologies, so such a list is a plain list.
    /// </summary>
    private bool HasControls(AccessibleNode list)
    {
        foreach (int id in list.Children)
        {
            if (_snapshot.Get(id) is { ControlType: AutomationControlType.ListItem } item && Contains(item))
            {
                return true;
            }
        }

        return false;

        bool Contains(AccessibleNode node)
        {
            foreach (int id in node.Children)
            {
                if (_snapshot.Get(id) is { } child
                    && ((child.Focusable && (child.Features & (NodeFeatures.Invoke | NodeFeatures.Toggle | NodeFeatures.EditableText | NodeFeatures.RangeValue | NodeFeatures.ExpandCollapse | NodeFeatures.Selection)) != 0) || Contains(child)))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void AddChildren(AccessibleNode container, AriaNode parent)
    {
        foreach (int id in container.Children)
        {
            if (_snapshot.Get(id) is { } child)
            {
                Add(child, parent);
            }
        }
    }

    private void Add(AccessibleNode node, AriaNode parent, int level = 1)
    {
        string? role = RoleOf(node, parent.Role);
        if (role is { Length: 0 } || (role is null or "rowheader" && string.IsNullOrEmpty(node.Name)))
        {
            Elements[node.Id] = parent.Id;
            if (node.ControlType is not (AutomationControlType.ScrollBar or AutomationControlType.Thumb or AutomationControlType.TitleBar))
            {
                AddChildren(node, parent);
            }

            return;
        }

        // The text box of an editable combo box is the element of both.
        AccessibleNode owner = node;
        if (role is "combobox" && Child(node, AutomationControlType.Edit) is { } edit)
        {
            Elements[node.Id] = edit.Id;
            node = edit;
        }

        var result = new AriaNode(node.Id) { Role = role, Bounds = BoundsOf(owner) };
        Elements[node.Id] = node.Id;
        parent.Children.Add(result);
        if (role is null)
        {
            result.Text = node.Name;
            result.Set("aria-description", node.HelpText);
            Leaf(node, node.Id);
            AddLinks(node, parent, result);
            return;
        }

        // The name of a row is the text of its data object unless the application names it: its cells say more.
        result.Set("aria-label", role is "row" && (owner.Element is null || AutomationProperties.GetName(owner.Element).Length == 0) ? null : role is "gridcell" && !string.IsNullOrEmpty(owner.Value) ? owner.Value : owner.Name.Length > 0 ? owner.Name : node.Name);
        result.Set("aria-description", owner.ItemStatus.Length == 0 ? owner.HelpText : owner.HelpText.Length == 0 ? owner.ItemStatus : owner.HelpText + ", " + owner.ItemStatus);
        result.Set("aria-keyshortcuts", ShortcutOf(owner));
        if (!owner.Enabled)
        {
            result.Set("aria-disabled", true);
        }

        if (node.Focusable && node.Enabled)
        {
            result.Flags |= AriaNodeFlags.Focusable;
        }

        if ((owner.Features & (NodeFeatures.Invoke | NodeFeatures.Toggle | NodeFeatures.SelectionItem | NodeFeatures.ExpandCollapse)) != 0)
        {
            result.Flags |= AriaNodeFlags.Clickable;
        }

        AddState(owner, node, role, level, result);
        switch (role)
        {
            // Their content is their name or value.
            case "button" or "checkbox" or "radio" or "link" or "textbox" or "spinbutton" or "slider" or "progressbar" or "img" or "option" or "columnheader":
                Leaf(node, node.Id);
                break;
            case "combobox":
                Leaf(owner, node.Id);
                AddPopup(owner, AutomationControlType.ListItem, "listbox");
                break;
            case "menuitem" or "menuitemcheckbox":
                Leaf(node, node.Id);
                AddPopup(owner, AutomationControlType.MenuItem, "menu");
                break;
            case "treeitem":
                // The items of an item follow it, with their level.
                Leaf(node, node.Id);
                foreach (int id in node.Children)
                {
                    if (_snapshot.Get(id) is { ControlType: AutomationControlType.TreeItem } inner)
                    {
                        Add(inner, parent, level + 1);
                    }
                }

                break;
            case "tab":
                // The content of the selected tab is under its header in WPF: it follows the tabs.
                AddPage(node);
                break;
            default:
                AddChildren(node, result);
                break;
        }
    }

    /// <summary>The hyperlinks in a text follow it; a text that is only a link is the link.</summary>
    private void AddLinks(AccessibleNode text, AriaNode parent, AriaNode element)
    {
        foreach (int id in text.Children)
        {
            if (_snapshot.Get(id) is { ControlType: AutomationControlType.Hyperlink } link)
            {
                if (link.Name == element.Text)
                {
                    parent.Children.Remove(element);
                    Elements[text.Id] = link.Id;
                }

                Add(link, parent);
            }
        }
    }

    /// <summary>The items an open combo box or menu shows in its popup: an element of their own, above the window.</summary>
    private void AddPopup(AccessibleNode owner, AutomationControlType type, string role)
    {
        AriaNode? popup = null;
        Rect bounds = Rect.Empty;
        foreach (int id in owner.Children)
        {
            if (_snapshot.Get(id) is { } item && item.ControlType == type)
            {
                bounds.Union(item.Bounds);
                popup ??= new AriaNode(-owner.Id) { Role = role };
            }
        }

        if (popup is null)
        {
            return;
        }

        popup.Set("aria-label", owner.Name);
        popup.Bounds = ((bounds.X - _window.WindowOrigin.X) / _scale, (bounds.Y - _window.WindowOrigin.Y) / _scale, bounds.Width / _scale, bounds.Height / _scale);
        _root.Children.Add(popup);
        foreach (int id in owner.Children)
        {
            if (_snapshot.Get(id) is { } item && item.ControlType == type)
            {
                Add(item, popup);
            }
        }
    }

    private void AddPage(AccessibleNode tab)
    {
        if (!tab.Selected || tab.Children.Count == 0 || _snapshot.Get(tab.ParentId) is not { } tabs)
        {
            Leaf(tab, tab.Id);
            return;
        }

        var page = new AriaNode(-tab.Id) { Role = "tabpanel", Bounds = BoundsOf(tabs) };
        page.Set("aria-label", tab.Name);
        AddChildren(tab, page);

        // The text of the header is the name of the tab: not again as content.
        page.Children.RemoveAll(child => child.Role is null && child.Text == tab.Name);
        if (page.Children.Count > 0)
        {
            Container(_root, tab.ParentId)?.Children.Add(page);
        }
    }

    /// <summary>The element that holds the element <paramref name="id"/>.</summary>
    private static AriaNode? Container(AriaNode node, int id)
    {
        foreach (AriaNode child in node.Children)
        {
            if (child.Id == id)
            {
                return node;
            }

            if (Container(child, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void Leaf(AccessibleNode node, int element)
    {
        foreach (int id in node.Children)
        {
            if (_snapshot.Get(id) is { } child)
            {
                Elements[id] = element;
                Leaf(child, element);
            }
        }
    }

    private AccessibleNode? Child(AccessibleNode node, AutomationControlType type)
    {
        foreach (int id in node.Children)
        {
            if (_snapshot.Get(id) is { } child && child.ControlType == type)
            {
                return child;
            }
        }

        return null;
    }

    private static string Checked(ToggleState? state) => state switch { ToggleState.On => "true", ToggleState.Indeterminate => "mixed", _ => "false" };

    private void AddState(AccessibleNode owner, AccessibleNode node, string role, int level, AriaNode result)
    {
        bool selectable = (owner.Features & NodeFeatures.SelectionItem) != 0;
        switch (role)
        {
            case "checkbox" or "menuitemcheckbox":
                result.Set("aria-checked", Checked(owner.Toggle));
                break;
            case "radio":
                result.Set("aria-checked", owner.Selected || owner.Toggle == ToggleState.On);
                break;
            case "button" when owner.Toggle is { } toggle:
                result.Set("aria-pressed", Checked(toggle));
                break;
            case "button" when selectable:
                result.Set("aria-pressed", owner.Selected);
                break;
            case "listitem" when owner.Selected:
                result.Set("aria-current", true);
                break;
            case "option" or "treeitem" or "row" or "gridcell" when selectable:
                result.Set("aria-selected", owner.Selected);
                break;
            case "tab":
                result.Set("aria-selected", owner.Selected);
                break;
            case "listbox" or "tree" or "grid" when owner.MultipleSelection:
                result.Set("aria-multiselectable", true);
                break;
            case "status":
                // What changes in a status bar (a clock, a progress) is not spoken unless the application announces it.
                result.Set("aria-live", "off");
                break;
            case "slider" when owner.Orientation == AutomationOrientation.Vertical:
                result.Set("aria-orientation", "vertical");
                break;
        }

        if (owner.Expansion is { } expansion and not ExpandCollapseState.LeafNode)
        {
            result.Set("aria-expanded", expansion != ExpandCollapseState.Collapsed);
        }

        if (role is "combobox")
        {
            result.Set("aria-haspopup", "listbox");
        }
        else if (owner.HasPopup && role is "button" or "menuitem")
        {
            result.Set("aria-haspopup", "menu");
        }

        int headers = 0;
        if (role is "grid" && owner.Grid is { } grid)
        {
            headers = Child(owner, AutomationControlType.Header) is null ? 0 : 1;
            result.Set("aria-rowcount", grid.Rows + headers);
            result.Set("aria-colcount", grid.Columns);
        }

        if (role is "gridcell" && owner.GridItem is { } cell)
        {
            AccessibleNode? table = _snapshot.Get(owner.ParentId);
            while (table is not null && table.Grid is null)
            {
                table = _snapshot.Get(table.ParentId);
            }

            headers = table is not null && Child(table, AutomationControlType.Header) is not null ? 1 : 0;
            result.Set("aria-rowindex", cell.Row + 1 + headers);
            result.Set("aria-colindex", cell.Column + 1);
            if (cell.RowSpan > 1)
            {
                result.Set("aria-rowspan", cell.RowSpan);
            }

            if (cell.ColumnSpan > 1)
            {
                result.Set("aria-colspan", cell.ColumnSpan);
            }
        }

        if (role is "treeitem")
        {
            result.Set("aria-level", level);
        }

        if (role is "option" or "treeitem" or "tab" or "listitem" && owner.Element is { } container && ItemsControl.ItemsControlFromItemContainer(container) is { } items
            && items.ItemContainerGenerator.IndexFromContainer(container) is >= 0 and int index)
        {
            result.Set("aria-posinset", index + 1);
            result.Set("aria-setsize", items.Items.Count);
        }

        if (role is "textbox" or "combobox" or "spinbutton")
        {
            if (!node.Password)
            {
                result.Text = ((node.Features & NodeFeatures.Text) != 0 ? node.Text : owner.Value ?? (owner.Element as ComboBox)?.Text)?.Replace("\r\n", "\n", StringComparison.Ordinal);
            }

            if ((node.Features & NodeFeatures.Text) != 0 && node.Element is TextBox or PasswordBox or RichTextBox)
            {
                result.Flags |= AriaNodeFlags.TextField | (node.Password ? AriaNodeFlags.Password : 0);
            }

            if (node.ReadOnly && role is "textbox")
            {
                result.Set("aria-readonly", true);
            }

            if (node.MultiLine)
            {
                result.Set("aria-multiline", true);
            }
        }

        if (owner.Required)
        {
            result.Set("aria-required", true);
        }

        if (owner.Element is { } element && owner.Peer is UIElementAutomationPeer && Validation.GetHasError(element))
        {
            result.Set("aria-invalid", true);
        }

        if (role is "slider" or "progressbar" or "spinbutton" && owner.Range is { } range)
        {
            result.Set("aria-valuemin", range.Minimum);
            result.Set("aria-valuemax", range.Maximum);
            if (owner.Element is not ProgressBar { IsIndeterminate: true })
            {
                result.Set("aria-valuenow", Math.Round(range.Value, 6));
            }
        }
    }

    /// <summary>"Ctrl+S" as aria-keyshortcuts wants it ("Control+S"), or "Alt+S" for the access key S.</summary>
    private static string? ShortcutOf(AccessibleNode node)
    {
        if (node.AcceleratorKey.Length > 0)
        {
            return node.AcceleratorKey.Contains(' ', StringComparison.Ordinal) ? null : node.AcceleratorKey.Replace("Ctrl+", "Control+", StringComparison.OrdinalIgnoreCase);
        }

        // (The access keys of default and cancel buttons are the characters of Enter and Escape.)
        return node.AccessKey is [var key] && char.IsLetterOrDigit(key) ? "Alt+" + char.ToUpperInvariant(key) : null;
    }
}
