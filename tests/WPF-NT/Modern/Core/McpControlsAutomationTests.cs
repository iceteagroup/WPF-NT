// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using MS.Internal.WpfNt.Automation;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The actions and data of WPF's controls that are not items controls, of the item containers and of checked items
/// (Controls.Automation.cs, ItemsControl.Automation.cs; docs/MCP.md, "Actions"). The agent has no control-specific
/// actions of its own any more: select, expand and collapse are the controls'. Headless, in process.
/// </summary>
public sealed class McpControlsAutomationTests : ModernTest
{
    private static object Act(object control, string action, params (string Name, object Value)[] arguments)
        => ((IAutomationActions)control).Invoke(action, arguments.ToDictionary(a => a.Name, a => (object)a.Value));

    private static string Fails(object control, string action, params (string Name, object Value)[] arguments)
    {
        try
        {
            Act(control, action, arguments);
        }
        catch (AutomationException ex)
        {
            return ex.Message;
        }

        throw new InvalidOperationException(action + " did not fail");
    }

    private static string Names(object control) => string.Join(",", ((IAutomationActions)control).GetActions().Select(a => a.Name));

    [Test]
    public void ToggleButtons_CheckUncheckToggle_ByRealClicks()
    {
        int clicks = 0;
        var box = new CheckBox { Content = "Agree" };
        box.Click += (_, _) => clicks++;
        var three = new CheckBox { Content = "Maybe", IsThreeState = true };
        var radio = new RadioButton { Content = "One", GroupName = "g" };
        Host(new StackPanel { Children = { box, three, radio, new RadioButton { Content = "Two", GroupName = "g" } } }, 200, 120);

        Equal("check,uncheck,toggle", Names(box));
        Act(box, "check");
        Equal(true, box.IsChecked);
        Act(box, "check");
        Equal(1, clicks);
        Act(box, "check", ("checked", false));
        Equal(false, box.IsChecked);
        Act(box, "toggle");
        Equal(true, box.IsChecked);
        Equal(3, clicks);

        Act(three, "uncheck");
        Equal(false, three.IsChecked);
        Act(three, "check");
        Equal(true, three.IsChecked);

        Act(radio, "check");
        Equal(true, radio.IsChecked);
        True(Fails(radio, "uncheck").Contains("another one of its group", StringComparison.Ordinal), "a radio button is not cleared");
    }

    [Test]
    public void Expander_And_Ranges()
    {
        var expander = new Expander { Header = "More", Content = new TextBlock { Text = "Hidden" } };
        var slider = new Slider { Minimum = 0, Maximum = 10, SmallChange = 1, LargeChange = 5, Width = 150 };
        double changed = -1;
        slider.ValueChanged += (_, e) => changed = e.NewValue;
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Value = 40, Width = 150, Height = 10 };
        Host(new StackPanel { Children = { expander, slider, progress } }, 250, 160);

        Act(expander, "expand");
        True(expander.IsExpanded, "expanded");
        Act(expander, "collapse");
        True(!expander.IsExpanded, "collapsed");

        Act(slider, "set_value", ("value", 7.5));
        Equal(7.5, slider.Value);
        Equal(7.5, changed);
        Act(slider, "decrease", ("times", 2));
        Equal(5.5, slider.Value);
        Act(slider, "increase", ("large", true));
        Equal(10.0, slider.Value);
        AutomationDataPage page = ((IAutomationData)slider).GetData(0, 10);
        Equal("Value,Minimum,Maximum,SmallChange,LargeChange", string.Join(",", page.Columns));
        Equal(10.0, page.Rows[0][0]);
        Equal("slider", page.Details!["kind"]);

        Equal("", Names(progress));
        Equal("progress", ((IAutomationData)progress).GetData(0, 10).Details!["kind"]);
        Equal(40.0, ((IAutomationData)progress).GetData(0, 10).Rows[0][0]);
    }

    [Test]
    public void DatePicker_And_Calendar()
    {
        var picker = new DatePicker { Width = 160 };
        var calendar = new Calendar { DisplayDate = new DateTime(2026, 5, 1), SelectionMode = CalendarSelectionMode.SingleRange };
        DateTime? clicked = null;
        calendar.SelectedDatesChanged += (_, _) => clicked = calendar.SelectedDate;
        Host(new StackPanel { Children = { picker, calendar } }, 300, 320);

        Act(picker, "select_date", ("date", "2026-05-31"));
        Equal(new DateTime(2026, 5, 31), picker.SelectedDate);
        AutomationDataPage pickerData = ((IAutomationData)picker).GetData(0, 1);
        Equal("2026-05-31", pickerData.Rows[0][0]);
        Act(picker, "type", ("text", "2026-06-15"));
        DoEvents();
        Equal(new DateTime(2026, 6, 15), picker.SelectedDate);
        True(Fails(picker, "select_date", ("date", "not a date")).Contains("is not a date", StringComparison.Ordinal), "a bad date");

        Act(calendar, "click_day", ("date", "2026-05-12"));
        DoEvents();
        Equal(new DateTime(2026, 5, 12), clicked);
        Act(calendar, "select_dates", ("start", "2026-05-20"), ("end", "2026-05-22"));
        Equal(3, calendar.SelectedDates.Count);
        AutomationDataPage days = ((IAutomationData)calendar).GetData(19, 3);
        Equal(31, days.Count);
        Equal("2026-05-20", days.Rows[0][0]);
        Equal(true, days.Rows[0][1]);
        Equal("2026-05", days.Details!["month"]);
    }

    [Test]
    public void RichTextBox_TypeAndBlocks()
    {
        var document = new FlowDocument(new Paragraph(new Run("First paragraph")));
        document.Blocks.Add(new Paragraph(new Run("Second")));
        var rich = new RichTextBox { Document = document, Width = 250, Height = 100 };
        Host(rich, 300, 120);

        AutomationDataPage page = ((IAutomationData)rich).GetData(0, 10);
        Equal(2, page.Count);
        Equal("First paragraph", page.Rows[0][2]);
        Equal("Paragraph", page.Rows[1][1]);
        Act(rich, "select_all");
        Act(rich, "type", ("text", "Replaced"));
        DoEvents();
        Equal("Replaced", ((IAutomationData)rich).GetData(0, 10).Rows[0][2]);
    }

    [Test]
    public void ItemContainers_MenuItems_AndCheckedItems()
    {
        var list = new ListBox { Name = "tasks", Height = 100 };
        list.Items.Add(new ListBoxItem { Content = new CheckBox { Content = "Write" } });
        list.Items.Add(new ListBoxItem { Content = "Read" });
        var tabs = new TabControl { Height = 60 };
        var second = new TabItem { Header = "Second" };
        tabs.Items.Add(new TabItem { Header = "First" });
        tabs.Items.Add(second);
        var tree = new TreeView { Height = 100 };
        var root = new TreeViewItem { Header = new CheckBox { Content = "Root" } };
        var leaf = new TreeViewItem { Header = "Leaf" };
        root.Items.Add(leaf);
        tree.Items.Add(root);
        var view = new MenuItem { Header = "_View" };
        var grid = new MenuItem { Header = "_Grid", IsCheckable = true };
        view.Items.Add(grid);
        var menu = new Menu { Items = { view } };
        Host(new StackPanel { Children = { menu, list, tabs, tree } }, 300, 340);

        var read = (ListBoxItem)list.Items[1];
        Act(read, "select");
        Equal(1, list.SelectedIndex);
        Act(list, "check", ("item", 0));
        Equal(true, ((CheckBox)((ListBoxItem)list.Items[0]).Content).IsChecked);
        True(Fails(list, "check", ("item", 1)).Contains("no check box", StringComparison.Ordinal), "an item without a check box");

        Act(second, "select");
        Equal(1, tabs.SelectedIndex);

        Act(tree, "check", ("path", "0"));
        Equal(true, ((CheckBox)root.Header).IsChecked);
        Act(root, "expand");
        True(root.IsExpanded, "expanded");
        Act(leaf, "select");
        Equal(leaf, tree.SelectedItem);
        Act(root, "collapse");
        True(!root.IsExpanded, "collapsed");

        Act(view, "expand");
        DoEvents();
        True(view.IsSubmenuOpen, "the submenu opened");
        Act(grid, "check");
        DoEvents();
        True(grid.IsChecked, "checked by a real click");
        True(Fails(view, "check").Contains("not checkable", StringComparison.Ordinal), "a submenu header is not checkable");
    }

    /// <summary>An order with a list in a cell (a sparkline's values).</summary>
    public sealed class Trend
    {
        public string Name { get; set; }

        public double[] Values { get; set; }
    }

    [Test]
    public void GridCells_WithLists_ReadAsTheirValues()
    {
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, Height = 100, ItemsSource = new[] { new Trend { Name = "Chai", Values = [1, 2.5, 3] } } };
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new System.Windows.Data.Binding("Name") });
        grid.Columns.Add(new DataGridTemplateColumn { Header = "Trend", SortMemberPath = "Values" });
        Host(grid, 300, 120);
        AutomationDataPage page = ((IAutomationData)grid).GetData(0, 10);
        Equal("1, 2.5, 3", page.Rows[0][1]);
    }

    [Test]
    public void TheAgent_HasNoControlSpecificActions()
    {
        var expander = new Expander { Name = "moreExpander", Header = "More", Content = new TextBlock { Text = "x" } };
        Host(expander, 200, 100);
        JsonObject actions = McpTests.Call("actions", new JsonObject { ["target"] = "moreExpander" });
        var listed = actions["actions"]!.AsArray().Select(a => a!["name"] + ":" + a["from"]).ToList();
        True(listed.Contains("expand:control"), string.Join(", ", listed));
        True(!listed.Any(a => a.EndsWith(":input", StringComparison.Ordinal) && (a.StartsWith("expand", StringComparison.Ordinal) || a.StartsWith("select", StringComparison.Ordinal))),
            "no select or expand among the agent's input actions");
        JsonObject done = McpTests.Call("invoke", new JsonObject { ["target"] = "moreExpander", ["action"] = "expand" });
        True(expander.IsExpanded, "expanded through the tool");
        Equal("true", done["expanded"]?.ToJsonString());
    }
}
