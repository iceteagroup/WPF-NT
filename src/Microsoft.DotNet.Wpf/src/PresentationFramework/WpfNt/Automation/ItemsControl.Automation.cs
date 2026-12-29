// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls
{
    // WPF NT: what automation can do with an items control and read from it (docs/MCP.md, "Actions", "Reading data"):
    // explicit implementations (no new public members) that every items control inherits; the table and the data depend on
    // the kind (DataGrid, ListView, ListBox, ComboBox, TabControl, TreeView, any other ItemsControl). A derived control that
    // implements the interfaces itself replaces them.
    public partial class ItemsControl : IAutomationActions, IAutomationData
    {
        IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => ItemsAutomation.Table(this).Infos;

        object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => ItemsAutomation.Table(this).Invoke(this, action, arguments);

        AutomationDataPage IAutomationData.GetData(int offset, int limit) => ItemsAutomation.Data(this, offset, limit, new AutomationDataOptions());

        AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => ItemsAutomation.Data(this, offset, limit, options);
    }
}

namespace MS.Internal.WpfNt.Automation
{
    using System;
    using System.Windows;
    using System.Windows.Controls;

    /// <summary>
    /// What a feature attached to a grid adds to the grid's actions and data (WpfNt.Modern's DataGridFilter and DataGridTotals, which this
    /// assembly does not know).
    /// </summary>
    internal abstract class DataGridAutomationAddition
    {
        internal static readonly DependencyProperty AdditionProperty = DependencyProperty.RegisterAttached(
            "Addition", typeof(DataGridAutomationAddition), typeof(DataGridAutomationAddition), new FrameworkPropertyMetadata(null));

        /// <summary>The actions it adds.</summary>
        internal abstract AutomationActionTable.Entry[] Actions { get; }

        /// <summary>Adds its state to the details of the grid's data.</summary>
        internal abstract void AddDetails(Dictionary<string, object?> details);

        /// <summary>The part of a column header to click for sorting (null: the header itself).</summary>
        internal abstract FrameworkElement? SortTarget(DataGridColumn column);

        /// <summary>A part beside the rows that automation finds after them, or null.</summary>
        internal virtual UIElement? Part => null;
    }

    /// <summary>The actions and data of the items controls (ItemsControl.Automation.cs), by kind.</summary>
    internal static class ItemsAutomation
    {
        private static readonly AutomationActionParameter s_item = PlatformAutomation.Parameter("item", typeof(object), "The item: its index, or its text as displayed.");
        private static readonly AutomationActionParameter s_double = PlatformAutomation.Parameter("double", typeof(bool), "A double click.", required: false);
        private static readonly AutomationActionParameter s_row = PlatformAutomation.Parameter("row", typeof(object), "The row: its index, or the text of its first column.");
        private static readonly AutomationActionParameter s_column = PlatformAutomation.Parameter("column", typeof(string), "The column: its header text, its bound property, or its index among the visible columns.");
        private static readonly AutomationActionParameter s_path = PlatformAutomation.Parameter("path", typeof(string), "The item: the path of child indexes from the roots (2/0/1), or an item's text (or a path of texts).");
        private static readonly AutomationActionParameter s_checked = PlatformAutomation.Parameter("checked", typeof(bool), "Checked (true, default) or not (false).", required: false);
        private static readonly AutomationActionParameter s_optionalPath = PlatformAutomation.Parameter("path", typeof(string), "The item (none: every item).", required: false);

        // ---------------------------------------------------------------------------------------------------------
        // Tables
        // ---------------------------------------------------------------------------------------------------------

        private static readonly AutomationActionTable s_items = new(
            AutomationActionTable.Action<ItemsControl>("click_item", "A real click on an item (scrolled into view first).", [s_item, s_double],
                (c, a) => PlatformAutomation.Click(PlatformAutomation.Container(c, PlatformAutomation.ItemIndex(c, PlatformAutomation.Required(a, "item"))), PlatformAutomation.Bool(a, "double", false))),
            AutomationActionTable.Action<ItemsControl>("scroll_to", "Scrolls an item into view.", [s_item], (c, a) =>
            {
                PlatformAutomation.Container(c, PlatformAutomation.ItemIndex(c, PlatformAutomation.Required(a, "item"))).BringIntoView();
                return null;
            }));

        private static readonly AutomationActionTable s_selector = s_items.With(
            AutomationActionTable.Action<Selector>("select", "Selects an item (the others are deselected).", [s_item], (s, a) =>
            {
                s.SelectedIndex = PlatformAutomation.ItemIndex(s, PlatformAutomation.Required(a, "item"));
                return new Dictionary<string, object?> { ["selected"] = s.SelectedIndex, ["text"] = PlatformAutomation.ItemText(s, s.SelectedIndex) };
            }));

        private static readonly AutomationActionTable s_listBox = s_selector.With(
            AutomationActionTable.Action<ListBox>("select_items", "Selects several items (the others are deselected).",
                [PlatformAutomation.Parameter("items", typeof(object[]), "The items: indexes or texts.")], (l, a) =>
            {
                List<int> indexes = [.. PlatformAutomation.List(a, "items").Select(i => PlatformAutomation.ItemIndex(l, i))];
                if (l.SelectionMode == SelectionMode.Single && indexes.Count > 1)
                {
                    throw new AutomationException("the list selects one item at a time (SelectionMode Single)");
                }

                l.SelectedItems.Clear();
                foreach (int i in indexes)
                {
                    l.SelectedItems.Add(l.Items[i]);
                }

                return new Dictionary<string, object?> { ["selected"] = indexes.ToArray() };
            }),
            AutomationActionTable.Action<ListBox>("ensure_visible", "Scrolls an item into view.", [s_item], (l, a) =>
            {
                l.ScrollIntoView(l.Items[PlatformAutomation.ItemIndex(l, PlatformAutomation.Required(a, "item"))]);
                return null;
            }),
            AutomationActionTable.Action<ListBox>("check", "Checks an item's check box by real clicks (or clears it, with checked false).", [s_item, s_checked], (l, a) =>
            {
                int index = PlatformAutomation.ItemIndex(l, PlatformAutomation.Required(a, "item"));
                l.ScrollIntoView(l.Items[index]);
                return ControlsAutomation.CheckItem(PlatformAutomation.Container(l, index), PlatformAutomation.Bool(a, "checked", true));
            }));

        private static readonly AutomationActionTable s_comboBox = s_selector.With(
            AutomationActionTable.Action<ComboBox>("click_item", "Opens the drop-down and clicks an item, as the user does.", [s_item], (c, a) =>
            {
                int index = PlatformAutomation.ItemIndex(c, PlatformAutomation.Required(a, "item"));
                c.IsDropDownOpen = true;
                c.UpdateLayout();
                return PlatformAutomation.Click(PlatformAutomation.Container(c, index), twice: false);
            }),
            AutomationActionTable.Action<ComboBox>("expand", "Opens the drop-down.", [], (c, _) => c.IsDropDownOpen = true),
            AutomationActionTable.Action<ComboBox>("collapse", "Closes the drop-down.", [], (c, _) => c.IsDropDownOpen = false),
            AutomationActionTable.Action<ComboBox>("type", "Types text into an editable combo box, as keys.",
                [PlatformAutomation.Parameter("text", typeof(string), "The text.")], (c, a) =>
            {
                if (!c.IsEditable)
                {
                    throw new AutomationException("the combo box is not editable: select an item");
                }

                PlatformAutomation.Type(c, PlatformAutomation.RequiredText(a, "text"));
                return new Dictionary<string, object?> { ["text"] = c.Text };
            }));

        private static readonly AutomationActionTable s_tabControl = s_selector.With(
            AutomationActionTable.Action<TabControl>("click_tab", "A real click on a tab's header.", [s_item], (t, a) =>
            {
                FrameworkElement tab = PlatformAutomation.Container(t, PlatformAutomation.ItemIndex(t, PlatformAutomation.Required(a, "item")));
                return PlatformAutomation.Click(tab, twice: false);
            }));

        private static readonly AutomationActionTable s_treeView = new(
            AutomationActionTable.Action<TreeView>("select", "Selects an item (its parents expanded, scrolled into view).", [s_path], (t, a) =>
            {
                TreeViewItem item = PlatformAutomation.FindTreeItem(t, PlatformAutomation.RequiredText(a, "path"));
                item.IsSelected = true;
                item.BringIntoView();
                return new Dictionary<string, object?> { ["selected"] = TreePath(t, item), ["text"] = PlatformAutomation.TextOf(item) };
            }),
            AutomationActionTable.Action<TreeView>("expand", "Expands an item (none: every item).", [s_optionalPath], (t, a) => ExpandTree(t, PlatformAutomation.TextArgument(a, "path"), expand: true)),
            AutomationActionTable.Action<TreeView>("collapse", "Collapses an item (none: every item).", [s_optionalPath], (t, a) => ExpandTree(t, PlatformAutomation.TextArgument(a, "path"), expand: false)),
            AutomationActionTable.Action<TreeView>("click_node", "A real click on an item's header (its parents expanded, scrolled into view).", [s_path, s_double], (t, a) =>
            {
                TreeViewItem item = PlatformAutomation.FindTreeItem(t, PlatformAutomation.RequiredText(a, "path"));
                item.BringIntoView();
                item.UpdateLayout();
                FrameworkElement header = item.Template?.FindName("PART_Header", item) as FrameworkElement ?? item;
                return PlatformAutomation.Click(header, PlatformAutomation.Bool(a, "double", false));
            }),
            AutomationActionTable.Action<TreeView>("ensure_visible", "Expands an item's parents and scrolls it into view.", [s_path], (t, a) =>
            {
                PlatformAutomation.FindTreeItem(t, PlatformAutomation.RequiredText(a, "path")).BringIntoView();
                return null;
            }),
            AutomationActionTable.Action<TreeView>("check", "Checks an item's check box by real clicks (or clears it, with checked false).", [s_path, s_checked], (t, a) =>
            {
                TreeViewItem item = PlatformAutomation.FindTreeItem(t, PlatformAutomation.RequiredText(a, "path"));
                item.BringIntoView();
                item.UpdateLayout();
                return ControlsAutomation.CheckItem(item, PlatformAutomation.Bool(a, "checked", true));
            }));

        // A tree item addressed itself: what its tree does with it, and its own children as items.
        private static readonly AutomationActionTable s_treeViewItem = s_items.With(
            AutomationActionTable.Action<TreeViewItem>("select", "Selects this item (scrolled into view).", [], (i, _) =>
            {
                i.IsSelected = true;
                i.BringIntoView();
                return new Dictionary<string, object?> { ["selected"] = i.IsSelected };
            }),
            AutomationActionTable.Action<TreeViewItem>("expand", "Expands this item.", [], (i, _) =>
            {
                i.IsExpanded = true;
                return new Dictionary<string, object?> { ["expanded"] = i.IsExpanded };
            }),
            AutomationActionTable.Action<TreeViewItem>("collapse", "Collapses this item.", [], (i, _) =>
            {
                i.IsExpanded = false;
                return new Dictionary<string, object?> { ["expanded"] = i.IsExpanded };
            }),
            AutomationActionTable.Action<TreeViewItem>("check", "Checks this item's check box by real clicks (or clears it, with checked false).", [s_checked],
                (i, a) => ControlsAutomation.CheckItem(i, PlatformAutomation.Bool(a, "checked", true))));

        // A menu item: its submenu, its check mark (real clicks), and its own items.
        private static readonly AutomationActionTable s_menuItem = s_items.With(
            AutomationActionTable.Action<MenuItem>("expand", "Opens its submenu.", [], (m, _) =>
            {
                if (!m.HasItems)
                {
                    throw new AutomationException("the menu item has no submenu");
                }

                m.IsSubmenuOpen = true;
                return null;
            }),
            AutomationActionTable.Action<MenuItem>("collapse", "Closes its submenu.", [], (m, _) =>
            {
                m.IsSubmenuOpen = false;
                return null;
            }),
            AutomationActionTable.Action<MenuItem>("check", "Checks a checkable item (or clears it, with checked false) with a real click; nothing when it already is.", [s_checked], (m, a) =>
            {
                if (!m.IsCheckable)
                {
                    throw new AutomationException("the menu item is not checkable (IsCheckable false)");
                }

                bool wanted = PlatformAutomation.Bool(a, "checked", true);
                if (m.IsChecked != wanted)
                {
                    PlatformAutomation.Click(m, twice: false);
                }

                return new Dictionary<string, object?> { ["checked"] = m.IsChecked };
            }));

        private static readonly AutomationActionTable s_dataGrid = s_selector.With(
            AutomationActionTable.Action<DataGrid>("select", "Selects a row (the others are deselected).", [s_row], (g, a) =>
            {
                int row = Row(g, PlatformAutomation.Required(a, "row"));
                g.SelectedIndex = row;
                g.ScrollIntoView(g.Items[row]);
                return new Dictionary<string, object?> { ["selected"] = row };
            }),
            AutomationActionTable.Action<DataGrid>("select_cell", "Makes a cell the current one (and selects it, or its row).", [s_row, s_column], (g, a) =>
            {
                (object item, DataGridColumn column) = Cell(g, a);
                g.ScrollIntoView(item, column);
                var cell = new DataGridCellInfo(item, column);
                g.CurrentCell = cell;
                if (g.SelectionUnit == DataGridSelectionUnit.FullRow)
                {
                    g.SelectedItem = item;
                }
                else
                {
                    g.SelectedCells.Clear();
                    g.SelectedCells.Add(cell);
                }

                return new Dictionary<string, object?> { ["row"] = g.Items.IndexOf(item), ["column"] = Header(column) };
            }),
            AutomationActionTable.Action<DataGrid>("select_rows", "Selects several rows (the others are deselected).",
                [PlatformAutomation.Parameter("rows", typeof(object[]), "The rows: indexes or the texts of their first column.")], (g, a) =>
            {
                List<int> rows = [.. PlatformAutomation.List(a, "rows").Select(r => Row(g, r))];
                if (g.SelectionMode == DataGridSelectionMode.Single && rows.Count > 1)
                {
                    throw new AutomationException("the grid selects one row at a time (SelectionMode Single)");
                }

                g.SelectedItems.Clear();
                foreach (int r in rows)
                {
                    g.SelectedItems.Add(g.Items[r]);
                }

                return new Dictionary<string, object?> { ["selected"] = rows.ToArray() };
            }),
            AutomationActionTable.Action<DataGrid>("sort", "Sorts by a column with real clicks on its header, as the user does.",
                [s_column, PlatformAutomation.Parameter("direction", typeof(string), "ascending (default) or descending.", required: false)], (g, a) =>
            {
                DataGridColumn column = Column(g, PlatformAutomation.RequiredText(a, "column"));
                ListSortDirection wanted = (PlatformAutomation.TextArgument(a, "direction") ?? "ascending").StartsWith("desc", StringComparison.OrdinalIgnoreCase)
                    ? ListSortDirection.Descending : ListSortDirection.Ascending;
                for (int i = 0; i < 3 && column.SortDirection != wanted; i++)
                {
                    FrameworkElement header = PlatformAutomation.Descendants(g).OfType<DataGridColumnHeader>().FirstOrDefault(h => h.Column == column)
                        ?? throw new AutomationException($"the column '{Header(column)}' has no header shown");
                    PlatformAutomation.Click(Addition(g)?.SortTarget(column) ?? header, twice: false);
                    g.UpdateLayout();
                }

                return new Dictionary<string, object?> { ["column"] = Header(column), ["direction"] = column.SortDirection?.ToString() };
            }),
            AutomationActionTable.Action<DataGrid>("edit_cell", "Edits a cell as the user does: begins editing, types the text into its editor, commits with Enter (validation runs).",
                [s_row, s_column, PlatformAutomation.Parameter("text", typeof(string), "The new text.")], (g, a) =>
            {
                (object item, DataGridColumn column) = Cell(g, a);
                if (g.IsReadOnly || column.IsReadOnly)
                {
                    throw new AutomationException($"the column '{Header(column)}' is read-only");
                }

                g.ScrollIntoView(item, column);
                g.UpdateLayout();
                g.Focus();
                g.CurrentCell = new DataGridCellInfo(item, column);
                if (!g.BeginEdit())
                {
                    throw new AutomationException("the cell cannot be edited");
                }

                g.UpdateLayout();
                UIElement editor = column.GetCellContent(item) is { } content
                    ? PlatformAutomation.DescendantsAndSelf(content).OfType<TextBox>().FirstOrDefault() as UIElement ?? content
                    : throw new AutomationException("the cell has no editor");
                if (editor is TextBox box)
                {
                    box.Focus();
                    box.SelectAll();
                }

                PlatformAutomation.Type(editor, PlatformAutomation.RequiredText(a, "text"));
                PlatformAutomationInput.Press(PlatformAutomationInput.ActiveSource(), new PlatformAutomationInput.Stroke(Key.Enter, ModifierKeys.None));
                g.UpdateLayout();
                return new Dictionary<string, object?> { ["row"] = g.Items.IndexOf(item), ["column"] = Header(column), ["text"] = CellText(g, item, column) };
            }),
            AutomationActionTable.Action<DataGrid>("click_cell", "A real click on a cell (scrolled into view first).", [s_row, s_column, s_double], (g, a) =>
            {
                (object item, DataGridColumn column) = Cell(g, a);
                g.ScrollIntoView(item, column);
                g.UpdateLayout();
                FrameworkElement content = column.GetCellContent(item) ?? throw new AutomationException("the cell is not on screen");
                return PlatformAutomation.Click(content.Parent as DataGridCell ?? content, PlatformAutomation.Bool(a, "double", false));
            }),
            AutomationActionTable.Action<DataGrid>("scroll_to", "Scrolls a row (and a column) into view.",
                [s_row, PlatformAutomation.Parameter("column", typeof(string), "The column.", required: false)], (g, a) =>
            {
                object item = g.Items[Row(g, PlatformAutomation.Required(a, "row"))];
                if (PlatformAutomation.TextArgument(a, "column") is { } name)
                {
                    g.ScrollIntoView(item, Column(g, name));
                }
                else
                {
                    g.ScrollIntoView(item);
                }

                return null;
            }));

        private static DataGridAutomationAddition? Addition(DataGrid grid) => (DataGridAutomationAddition?)grid.GetValue(DataGridAutomationAddition.AdditionProperty);

        /// <summary>The table of a control's kind.</summary>
        internal static AutomationActionTable Table(ItemsControl control) => control switch
        {
            TreeViewItem => s_treeViewItem,
            MenuItem => s_menuItem,
            DataGrid grid => Addition(grid) is { } addition ? s_dataGrid.With(addition.Actions) : s_dataGrid,
            TreeView => s_treeView,
            ComboBox => s_comboBox,
            TabControl => s_tabControl,
            ListBox => s_listBox,
            Selector => s_selector,
            _ => s_items,
        };

        // ---------------------------------------------------------------------------------------------------------
        // Data
        // ---------------------------------------------------------------------------------------------------------

        internal static AutomationDataPage Data(ItemsControl control, int offset, int limit, AutomationDataOptions options)
        {
            offset = Math.Max(0, offset);
            return control switch
            {
                DataGrid grid => GridData(grid, offset, limit, options),
                TreeView tree => TreeData(tree, offset, limit),
                ListView { View: GridView view } list => ListViewData(list, view, offset, limit, options),
                TabControl tabs => TabData(tabs, offset, limit),
                _ => ItemsData(control, offset, limit, options),
            };
        }

        /// <summary>The items as displayed (DisplayMemberPath, templates), and whether each is selected (selectors).</summary>
        private static AutomationDataPage ItemsData(ItemsControl control, int offset, int limit, AutomationDataOptions options)
        {
            var selector = control as Selector;
            var rows = new List<IReadOnlyList<object?>>();
            var values = options.UnderlyingValues ? new List<IReadOnlyList<object?>>() : null;
            for (int i = offset; i < Math.Min(control.Items.Count, offset + limit); i++)
            {
                object? text = PlatformAutomation.Cell(PlatformAutomation.ItemText(control, i));
                rows.Add(selector is null ? [text] : [text, IsSelected(selector, i)]);
                if (values is not null)
                {
                    object? item = control.Items[i] is DependencyObject ? null : control.Items[i];
                    values.Add(selector is null ? [PlatformAutomation.Cell(item)] : [PlatformAutomation.Cell(item), IsSelected(selector, i)]);
                }
            }

            var details = new Dictionary<string, object?> { ["kind"] = control.GetType().Name };
            if (selector is not null)
            {
                details["selected_index"] = selector.SelectedIndex;
            }

            if (control is ComboBox combo)
            {
                details["text"] = combo.Text;
                details["editable"] = combo.IsEditable;
                details["drop_down_open"] = combo.IsDropDownOpen;
            }

            if (control is ListBox listBox)
            {
                details["selection_mode"] = listBox.SelectionMode.ToString();
            }

            return new AutomationDataPage(selector is null ? ["Text"] : ["Text", "Selected"], rows, control.Items.Count) { Values = values, Details = details };
        }

        private static bool IsSelected(Selector selector, int index) => selector switch
        {
            ListBox list => list.SelectedItems.Contains(list.Items[index]),
            MultiSelector multi => multi.SelectedItems.Contains(multi.Items[index]),
            _ => selector.SelectedIndex == index,
        };

        private static AutomationDataPage TabData(TabControl tabs, int offset, int limit)
        {
            var rows = new List<IReadOnlyList<object?>>();
            for (int i = offset; i < Math.Min(tabs.Items.Count, offset + limit); i++)
            {
                var tab = tabs.Items[i] as TabItem ?? tabs.ItemContainerGenerator.ContainerFromIndex(i) as TabItem;
                rows.Add([PlatformAutomation.Cell(PlatformAutomation.ItemText(tabs, i)), tab?.Name, tabs.SelectedIndex == i, tab?.IsEnabled ?? true]);
            }

            return new AutomationDataPage(["Text", "Name", "Selected", "Enabled"], rows, tabs.Items.Count)
            {
                Details = new Dictionary<string, object?> { ["kind"] = "tabs", ["selected_index"] = tabs.SelectedIndex },
            };
        }

        /// <summary>A list view with a GridView: its columns (headers), the texts the cells show.</summary>
        private static AutomationDataPage ListViewData(ListView list, GridView view, int offset, int limit, AutomationDataOptions options)
        {
            List<(GridViewColumn Column, int Index)> columns = [.. view.Columns.Select((c, i) => (c, i))
                .Where(x => PlatformAutomation.Wanted(options.Columns, BindingPath(x.c.DisplayMemberBinding), PlatformAutomation.Text(x.c.Header), x.i))];
            var rows = new List<IReadOnlyList<object?>>();
            var values = options.UnderlyingValues ? new List<IReadOnlyList<object?>>() : null;
            for (int i = offset; i < Math.Min(list.Items.Count, offset + limit); i++)
            {
                object item = list.Items[i];
                var row = new List<object?>();
                var raw = values is null ? null : new List<object?>();
                foreach ((GridViewColumn column, int index) in columns)
                {
                    object? value = BindingPath(column.DisplayMemberBinding) is { Length: > 0 } path ? Safe(() => PlatformAutomation.PathValue(item, path)) : null;
                    string? shown = value is not null ? Format(column.DisplayMemberBinding, value)
                        : RealizedText(list.ItemContainerGenerator.ContainerFromIndex(i), index);
                    row.Add(PlatformAutomation.Cell(shown));
                    raw?.Add(PlatformAutomation.Cell(value));
                }

                row.Add(list.SelectedItems.Contains(item));
                raw?.Add(list.SelectedItems.Contains(item));
                rows.Add(row);
                values?.Add(raw!);
            }

            return new AutomationDataPage([.. columns.Select(c => PlatformAutomation.Text(c.Column.Header)), "Selected"], rows, list.Items.Count)
            {
                Values = values,
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = "list_view",
                    ["selected_index"] = list.SelectedIndex,
                    ["columns"] = columns.Select(c => (object)new Dictionary<string, object?> { ["index"] = c.Index, ["header"] = PlatformAutomation.Text(c.Column.Header), ["property"] = BindingPath(c.Column.DisplayMemberBinding) })
                        .Append(new Dictionary<string, object?> { ["header"] = "Selected" }).ToArray(),
                },
            };

            static string? RealizedText(DependencyObject? container, int column)
            {
                if (container is null)
                {
                    return null;
                }

                GridViewRowPresenter? presenter = PlatformAutomation.Descendants(container).OfType<GridViewRowPresenter>().FirstOrDefault();
                return presenter is not null && column < VisualTreeHelper.GetChildrenCount(presenter)
                    ? TextIn(VisualTreeHelper.GetChild(presenter, column)) : null;
            }
        }

        /// <summary>Every item depth first (as far as containers exist): Path, Text, Level, Children, Expanded, Checked, Selected.</summary>
        private static AutomationDataPage TreeData(TreeView tree, int offset, int limit)
        {
            var rows = new List<IReadOnlyList<object?>>();
            int index = 0;
            Walk(tree, "", 0);
            return new AutomationDataPage(["Path", "Text", "Level", "Children", "Expanded", "Checked", "Selected"], rows, index)
            {
                Details = new Dictionary<string, object?>
                {
                    ["kind"] = "tree",
                    ["selected_path"] = tree.SelectedItem is not null && FindContainer(tree, tree.SelectedItem) is { } selected ? TreePath(tree, selected) : null,
                    ["note"] = "the children of an item whose container was never generated (never expanded) are counted but not listed",
                },
            };

            void Walk(ItemsControl parent, string prefix, int level)
            {
                for (int i = 0; i < parent.Items.Count; i++)
                {
                    string path = prefix.Length == 0 ? i.ToString(CultureInfo.InvariantCulture) : prefix + "/" + i.ToString(CultureInfo.InvariantCulture);
                    var item = parent.ItemContainerGenerator.ContainerFromIndex(i) as TreeViewItem;
                    if (index >= offset && index < offset + limit)
                    {
                        rows.Add([path, PlatformAutomation.Cell(PlatformAutomation.ItemText(parent, i)), level, item?.Items.Count, item?.IsExpanded, CheckOf(item), item?.IsSelected ?? false]);
                    }

                    index++;
                    if (item is not null)
                    {
                        Walk(item, path, level + 1);
                    }
                }
            }
        }

        /// <summary>A check box in an item's header (trees with check boxes are templates in WPF), or null.</summary>
        private static bool? CheckOf(TreeViewItem? item)
        {
            if (item?.Template?.FindName("PART_Header", item) is not DependencyObject header)
            {
                return null;
            }

            return PlatformAutomation.Descendants(header).OfType<CheckBox>().FirstOrDefault()?.IsChecked;
        }

        /// <summary>The visible columns in display order (or those asked for): the displayed texts; the bound values on request.</summary>
        private static AutomationDataPage GridData(DataGrid grid, int offset, int limit, AutomationDataOptions options)
        {
            List<DataGridColumn> visible = VisibleColumns(grid);
            List<(DataGridColumn Column, int Index)> columns = [.. visible.Select((c, i) => (c, i))
                .Where(x => PlatformAutomation.Wanted(options.Columns, PropertyOf(x.c), Header(x.c), x.i))];
            List<object> items = [.. grid.Items.Cast<object>().Where(i => i != CollectionView.NewItemPlaceholder)];
            var rows = new List<IReadOnlyList<object?>>();
            var values = options.UnderlyingValues ? new List<IReadOnlyList<object?>>() : null;
            for (int r = offset; r < Math.Min(items.Count, offset + limit); r++)
            {
                rows.Add([.. columns.Select(c => (object?)PlatformAutomation.Cell(CellText(grid, items[r], c.Column)))]);
                values?.Add([.. columns.Select(c => PlatformAutomation.Cell(CellValue(items[r], c.Column)))]);
            }

            DataGridCellInfo current = grid.CurrentCell;
            var details = new Dictionary<string, object?>
            {
                ["kind"] = "grid",
                ["columns"] = columns.Select(c => (object)new Dictionary<string, object?>
                {
                    ["index"] = c.Index,
                    ["header"] = Header(c.Column),
                    ["property"] = PropertyOf(c.Column),
                    ["type"] = c.Column.GetType().Name,
                    ["sort"] = c.Column.SortDirection?.ToString(),
                    ["read_only"] = grid.IsReadOnly || c.Column.IsReadOnly,
                }).ToArray(),
                ["current"] = current.IsValid && current.Item is not null
                    ? new Dictionary<string, object?> { ["row"] = items.IndexOf(current.Item), ["column"] = Header(current.Column) }
                    : null,
                ["selected_rows"] = grid.SelectedItems.Cast<object>().Select(i => items.IndexOf(i)).Where(i => i >= 0).ToArray(),
            };
            Addition(grid)?.AddDetails(details);
            return new AutomationDataPage([.. columns.Select(c => Header(c.Column) ?? PropertyOf(c.Column) ?? c.Index.ToString(CultureInfo.InvariantCulture))], rows, items.Count)
            {
                Values = values,
                Details = details,
            };
        }

        // ---------------------------------------------------------------------------------------------------------
        // Grid helpers
        // ---------------------------------------------------------------------------------------------------------

        private static List<DataGridColumn> VisibleColumns(DataGrid grid)
            => [.. grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex)];

        internal static string? Header(DataGridColumn? column) => column?.Header switch
        {
            null => null,
            DependencyObject element => PlatformAutomation.TextOf(element) ?? TextIn(element),
            var header => PlatformAutomation.Text(header),
        };

        /// <summary>The property a column shows: its binding's path, else its SortMemberPath.</summary>
        private static string? PropertyOf(DataGridColumn column)
            => (column as DataGridBoundColumn)?.Binding is Binding { Path.Path: { Length: > 0 } path } ? path
                : string.IsNullOrEmpty(column.SortMemberPath) ? null : column.SortMemberPath;

        internal static DataGridColumn Column(DataGrid grid, string name)
        {
            List<DataGridColumn> visible = VisibleColumns(grid);
            return visible.FirstOrDefault(c => string.Equals(PlatformAutomation.Plain(Header(c)), PlatformAutomation.Plain(name), StringComparison.OrdinalIgnoreCase))
                ?? visible.FirstOrDefault(c => string.Equals(PropertyOf(c), name, StringComparison.OrdinalIgnoreCase))
                ?? (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < visible.Count ? visible[index] : null)
                ?? throw new AutomationException($"the grid has no column '{name}' ({string.Join(", ", visible.Select(c => Header(c) ?? PropertyOf(c)))})");
        }

        private static int Row(DataGrid grid, object row)
        {
            int count = grid.Items.Count;
            if (row is int or long or short or double or float or decimal)
            {
                int index = Convert.ToInt32(row, CultureInfo.InvariantCulture);
                return index >= 0 && index < count ? index : throw new AutomationException($"row {index} is out of range ({count} rows)");
            }

            string wanted = PlatformAutomation.Text(row);
            DataGridColumn? first = VisibleColumns(grid).FirstOrDefault();
            for (int i = 0; first is not null && i < count; i++)
            {
                if (CellText(grid, grid.Items[i], first) == wanted)
                {
                    return i;
                }
            }

            return int.TryParse(wanted, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= 0 && parsed < count
                ? parsed : throw new AutomationException($"no row '{wanted}' in the first column ({count} rows)");
        }

        private static (object Item, DataGridColumn Column) Cell(DataGrid grid, IReadOnlyDictionary<string, object?> arguments)
            => (grid.Items[Row(grid, PlatformAutomation.Required(arguments, "row"))], Column(grid, PlatformAutomation.RequiredText(arguments, "column")));

        /// <summary>The value behind a cell: its binding's path (or SortMemberPath) of the item.</summary>
        private static object? CellValue(object item, DataGridColumn column)
            => PropertyOf(column) is { } path ? Safe(() => PlatformAutomation.PathValue(item, path)) : null;

        /// <summary>The text a cell shows: the realized cell's text, else the bound value formatted as its binding does.</summary>
        internal static string? CellText(DataGrid grid, object item, DataGridColumn column)
        {
            if (column.GetCellContent(item) is { } content && TextIn(content) is { } shown)
            {
                return shown;
            }

            object? value = CellValue(item, column);
            return value is null ? null : Format((column as DataGridBoundColumn)?.Binding, value);
        }

        private static string? BindingPath(BindingBase? binding) => binding is Binding { Path.Path: { Length: > 0 } path } ? path : null;

        private static string Format(BindingBase? binding, object value)
            => value is IEnumerable list and not string
                ? string.Join(", ", list.Cast<object?>().Take(50).Select(v => Convert.ToString(v, CultureInfo.CurrentCulture)))
                : binding?.StringFormat is { Length: > 0 } format
                ? string.Format(CultureInfo.CurrentCulture, format.Contains('{', StringComparison.Ordinal) ? format : "{0:" + format + "}", value)
                : Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";

        private static object? Safe(Func<object?> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        }

        /// <summary>The text an element shows: its own, else its text blocks (a few, joined).</summary>
        internal static string? TextIn(DependencyObject element)
        {
            if (PlatformAutomation.TextOf(element) is { Length: > 0 } own)
            {
                return own;
            }

            List<string> texts = [.. PlatformAutomation.DescendantsAndSelf(element).OfType<TextBlock>().Where(t => !string.IsNullOrWhiteSpace(t.Text)).Select(t => t.Text).Take(4)];
            return texts.Count == 0 ? null : string.Join(" ", texts);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Tree helpers
        // ---------------------------------------------------------------------------------------------------------

        private static object? ExpandTree(TreeView tree, string? path, bool expand)
        {
            if (path is null)
            {
                SetAll(tree, expand);
                return null;
            }

            TreeViewItem item = PlatformAutomation.FindTreeItem(tree, path);
            item.IsExpanded = expand;
            return new Dictionary<string, object?> { ["item"] = TreePath(tree, item), ["expanded"] = item.IsExpanded };

            static void SetAll(ItemsControl parent, bool expand)
            {
                for (int i = 0; i < parent.Items.Count; i++)
                {
                    if (parent.ItemContainerGenerator.ContainerFromIndex(i) is TreeViewItem item)
                    {
                        item.IsExpanded = expand;
                        if (expand)
                        {
                            item.UpdateLayout();
                        }

                        SetAll(item, expand);
                    }
                }
            }
        }

        /// <summary>The path of indexes of a tree item (2/0/1).</summary>
        internal static string TreePath(TreeView tree, TreeViewItem item)
        {
            var parts = new List<string>();
            for (DependencyObject? current = item; current is TreeViewItem container;)
            {
                ItemsControl parent = ItemsControl.ItemsControlFromItemContainer(container);
                if (parent is null)
                {
                    break;
                }

                parts.Insert(0, parent.ItemContainerGenerator.IndexFromContainer(container).ToString(CultureInfo.InvariantCulture));
                current = parent;
            }

            return string.Join("/", parts);
        }

        private static TreeViewItem? FindContainer(ItemsControl parent, object item)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem found)
            {
                return found;
            }

            for (int i = 0; i < parent.Items.Count; i++)
            {
                if (parent.ItemContainerGenerator.ContainerFromIndex(i) is TreeViewItem child && FindContainer(child, item) is { } deeper)
                {
                    return deeper;
                }
            }

            return null;
        }
    }
}
