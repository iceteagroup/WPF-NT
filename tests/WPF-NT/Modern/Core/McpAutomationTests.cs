// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Data;
using MS.Internal.WpfNt.Mcp;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The automation API (System.Windows.Automation's IAutomationActions, IAutomationData, [AutomationAction],
/// [AutomationData]) as WPF NT's controls implement it, and as the MCP tools actions, data and invoke use it
/// (docs/MCP.md, "Actions", "Reading data"). Headless, in process.
/// </summary>
public sealed class McpAutomationTests : ModernTest
{
    private static JsonObject Call(string tool, JsonObject args) => McpTests.Call(tool, args);

    private static string Rows(JsonObject data) => data["rows"]!.ToJsonString();

    private static object Act(object control, string action, params (string Name, object Value)[] arguments)
        => ((IAutomationActions)control).Invoke(action, arguments.ToDictionary(a => a.Name, a => (object)a.Value));

    /// <summary>An order of the grid tests.</summary>
    public sealed class Order
    {
        public string Customer { get; set; }

        public decimal Amount { get; set; }
    }

    [Test]
    public void ListBox_DataSelectAndRealClicks()
    {
        int changes = 0;
        var list = new ListBox { Name = "fruits", Height = 120, SelectionMode = SelectionMode.Extended, ItemsSource = new[] { "Apple", "Banana", "Cherry" } };
        list.SelectionChanged += (_, _) => changes++;
        Host(list, 200, 140);

        AutomationDataPage page = ((IAutomationData)list).GetData(0, 10);
        Equal("Text,Selected", string.Join(",", page.Columns));
        Equal(3, page.Count);
        Equal("Banana", page.Rows[1][0]);

        Act(list, "select", ("item", "Cherry"));
        Equal(2, list.SelectedIndex);
        Act(list, "select_items", ("items", new object[] { 0, "Banana" }));
        Equal(2, list.SelectedItems.Count);
        Act(list, "click_item", ("item", "Cherry"));
        DoEvents();
        Equal("Cherry", list.SelectedItem);
        True(changes >= 3, "the clicks raised SelectionChanged as the user's");

        JsonObject data = Call("data", new JsonObject { ["target"] = "fruits", ["limit"] = 2 });
        Equal("[[\"Apple\",false],[\"Banana\",false]]", Rows(data));
        Equal("true", data["more"]?.ToJsonString());
        Equal(3, global::WpfNt.Mcp.McpWire.Int(data["count"]));
    }

    [Test]
    public void ComboBox_TabControl_AndTheirClicks()
    {
        var combo = new ComboBox { Name = "colors", Width = 120, ItemsSource = new[] { "Red", "Green", "Blue" } };
        var tabs = new TabControl { Name = "tabs", Height = 80 };
        tabs.Items.Add(new TabItem { Header = "General", Name = "general" });
        tabs.Items.Add(new TabItem { Header = "_Advanced", Name = "advanced" });
        Host(new StackPanel { Children = { combo, tabs } }, 300, 160);

        Act(combo, "select", ("item", "Green"));
        Equal("Green", combo.SelectedItem);
        Act(combo, "click_item", ("item", "Blue"));
        DoEvents();
        Equal("Blue", combo.SelectedItem);
        True(!combo.IsDropDownOpen, "the click closed the drop-down");

        AutomationDataPage tabPage = ((IAutomationData)tabs).GetData(0, 10);
        Equal("Text,Name,Selected,Enabled", string.Join(",", tabPage.Columns));
        Equal("Advanced", tabPage.Rows[1][0]);
        Act(tabs, "click_tab", ("item", "Advanced"));
        DoEvents();
        Equal(1, tabs.SelectedIndex);
    }

    [Test]
    public void TreeView_PathsDataAndClicks()
    {
        var tree = new TreeView { Name = "folders", Height = 160 };
        var documents = new TreeViewItem { Header = "Documents" };
        documents.Items.Add(new TreeViewItem { Header = "Letters" });
        documents.Items.Add(new TreeViewItem { Header = "Reports" });
        tree.Items.Add(documents);
        tree.Items.Add(new TreeViewItem { Header = "Pictures" });
        Host(tree, 200, 180);

        Act(tree, "select", ("path", "0/1"));
        Equal("Reports", ((TreeViewItem)tree.SelectedItem).Header);
        AutomationDataPage page = ((IAutomationData)tree).GetData(0, 10);
        Equal("Path,Text,Level,Children,Expanded,Checked,Selected", string.Join(",", page.Columns));
        Equal("0/1", page.Rows[2][0]);
        Equal("Reports", page.Rows[2][1]);
        Equal(1, page.Rows[2][2]);
        Equal(true, page.Rows[2][6]);
        Equal("0/1", page.Details!["selected_path"]);

        Act(tree, "collapse", ("path", "Documents"));
        True(!documents.IsExpanded, "collapsed");
        Act(tree, "click_node", ("path", "Pictures"));
        DoEvents();
        Equal("Pictures", ((TreeViewItem)tree.SelectedItem).Header);
    }

    [Test]
    public void DataGrid_DataCellsSortEditAndClicks()
    {
        var orders = new ObservableCollection<Order>
        {
            new() { Customer = "Bon app'", Amount = 792.75m },
            new() { Customer = "Alfreds", Amount = 1255.72m },
            new() { Customer = "Chop-suey", Amount = 30m },
        };
        var grid = new DataGrid { Name = "orders", AutoGenerateColumns = false, Height = 200, CanUserAddRows = false, ItemsSource = orders };
        grid.Columns.Add(new DataGridTextColumn { Header = "Customer", Binding = new Binding("Customer") });
        grid.Columns.Add(new DataGridTextColumn { Header = "Amount", Binding = new Binding("Amount") { StringFormat = "C2" } });
        Host(grid, 400, 220);

        JsonObject data = Call("data", new JsonObject { ["target"] = "orders", ["values"] = true });
        Equal("grid", data["kind"]?.ToString());
        Equal("Bon app'", data["rows"]![0]![0]!.ToString());
        Equal("$792.75", data["rows"]![0]![1]!.ToString());
        Equal("792.75", data["values"]![0]![1]!.ToJsonString());
        Equal("Amount", data["columns"]![1]!["header"]?.ToString());
        JsonObject one = Call("data", new JsonObject { ["target"] = "orders", ["columns"] = new JsonArray("Customer") });
        Equal("[[\"Bon app\\u0027\"],[\"Alfreds\"],[\"Chop-suey\"]]", Rows(one));

        Act(grid, "select_cell", ("row", "Alfreds"), ("column", "Amount"));
        Equal("Amount", grid.CurrentCell.Column.Header);
        Act(grid, "select_rows", ("rows", new object[] { 0, 2 }));
        Equal(2, grid.SelectedItems.Count);

        Act(grid, "sort", ("column", "Customer"));
        DoEvents();
        Equal(ListSortDirection.Ascending, grid.Columns[0].SortDirection);
        Equal("Alfreds", ((Order)grid.Items[0]).Customer);
        Act(grid, "sort", ("column", "Customer"), ("direction", "descending"));
        DoEvents();
        Equal("Chop-suey", ((Order)grid.Items[0]).Customer);

        Act(grid, "edit_cell", ("row", "Bon app'"), ("column", "Customer"), ("text", "Bon appetit"));
        DoEvents();
        True(orders.Any(o => o.Customer == "Bon appetit"), "the edit went through the cell's editor into the item");

        Act(grid, "click_cell", ("row", 0), ("column", "Amount"));
        DoEvents();
        Equal(grid.Items[0], grid.CurrentCell.Item);

        // A request the grid cannot do is the tool's error, not an exception of the application.
        int before = McpDiagnostics.Sequence;
        try
        {
            Call("invoke", new JsonObject { ["target"] = "orders", ["action"] = "select", ["value"] = 9 });
            True(false, "a row out of range fails");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("out of range", StringComparison.Ordinal), ex.Message);
        }

        Equal(before, McpDiagnostics.Sequence);
    }

    [Test]
    public void ListView_GridViewColumns()
    {
        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Customer", DisplayMemberBinding = new Binding("Customer") });
        view.Columns.Add(new GridViewColumn { Header = "Amount", DisplayMemberBinding = new Binding("Amount") });
        var list = new ListView { Name = "orderList", Height = 120, View = view, ItemsSource = new[] { new Order { Customer = "Alfreds", Amount = 3m } } };
        Host(list, 300, 140);
        AutomationDataPage page = ((IAutomationData)list).GetData(0, 10);
        Equal("Customer,Amount,Selected", string.Join(",", page.Columns));
        Equal("Alfreds", page.Rows[0][0]);
        Equal("3", page.Rows[0][1]);
    }

    [Test]
    public void TextBox_PasswordBox_NumericUpDown()
    {
        var text = new TextBox { Name = "nameBox", Width = 150, Text = "Ada" };
        var password = new PasswordBox { Name = "secret", Width = 150 };
        var number = new NumericUpDown { Name = "quantity", Width = 150, Minimum = 0, Maximum = 10, Value = 2 };
        Host(new StackPanel { Children = { text, password, number } }, 300, 160);

        Act(text, "select_text", ("start", 0), ("length", 3));
        Act(text, "type", ("text", "Grace"));
        DoEvents();
        Equal("Grace", text.Text);
        Act(password, "type", ("text", "s3cret"));
        Equal("s3cret", password.Password);
        Act(number, "up", ("times", 3));
        Equal(5.0, number.Value);
        Act(number, "down");
        Equal(4.0, number.Value);
        Act(number, "type", ("text", "42"));
        Equal(10.0, number.Value);
    }

    /// <summary>A view that publishes an action and data of its own.</summary>
    public sealed class ReorderView : StackPanel
    {
        public sealed record Suggestion(string Product, int Units);

        public List<string> Ordered { get; } = [];

        [AutomationData("The reorder suggestions, most urgent first.")]
        public IReadOnlyList<Suggestion> Suggestions { get; } = [new("Chai", 10), new("Chang", 5)];

        [AutomationAction("Orders units of a product.")]
        public string OrderProduct(string product, int units = 1)
        {
            Ordered.Add(product + " x" + units.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return "ordered";
        }

        public void Secret() => Ordered.Add("secret");
    }

    /// <summary>A list box whose application implements the data itself (it wins over the control's).</summary>
    public sealed class KpiList : ListBox, IAutomationData
    {
        public AutomationDataPage GetData(int offset, int limit)
            => new(["Kpi", "Value"], [["Revenue", 440.6], ["Orders", 270]], 2) { Details = new Dictionary<string, object> { ["kind"] = "kpis" } };
    }

    [Test]
    public void Published_ActionsAndData_InOrder_AndPublishedOnly()
    {
        var view = new ReorderView { Name = "reorder" };
        var kpis = new KpiList { Name = "kpis", ItemsSource = new[] { "a", "b" } };
        view.Children.Add(kpis);
        Host(view, 300, 120);

        JsonObject actions = Call("actions", new JsonObject { ["target"] = "reorder" });
        JsonObject first = (JsonObject)actions["actions"]![0]!;
        Equal("OrderProduct", first["name"]?.ToString());
        Equal("application", first["from"]?.ToString());
        Equal("integer", first["arguments"]!["properties"]!["units"]!["type"]?.ToString());
        Equal("[\"product\"]", first["arguments"]!["required"]!.ToJsonString());
        True(actions["actions"]!.AsArray().Any(a => a!["name"]!.ToString() == "click" && a["from"]!.ToString() == "input"), "input actions after it");

        JsonObject ran = Call("invoke", new JsonObject { ["target"] = "reorder", ["action"] = "OrderProduct", ["arguments"] = new JsonObject { ["product"] = "Chai", ["units"] = 4 } });
        Equal("ordered", ran["result"]?.ToString());
        Equal("Chai x4", view.Ordered[0]);

        JsonObject data = Call("data", new JsonObject { ["target"] = "reorder" });
        Equal("Suggestions", data["source"]?.ToString());
        Equal("[[\"Chai\",10],[\"Chang\",5]]", Rows(data));

        // The application's own IAutomationData comes before the control's.
        JsonObject kpiData = Call("data", new JsonObject { ["target"] = "kpis" });
        Equal("kpis", kpiData["kind"]?.ToString());
        Equal("[[\"Revenue\",440.6],[\"Orders\",270]]", Rows(kpiData));
        True(kpiData["sources"]!.ToJsonString().Contains("items_source", StringComparison.Ordinal), "the bound items are a source too");
        JsonObject items = Call("data", new JsonObject { ["target"] = "kpis", ["source"] = "items_source" });
        Equal("[[\"a\"],[\"b\"]]", Rows(items));

        JsonObject tree = Call("tree", new JsonObject { ["target"] = "reorder" });
        Equal("published", tree["tree"]![0]!["actions"]?.ToString());
        Equal("published", tree["tree"]![0]!["data"]?.ToString());

        // Other public methods: allowed by default, not with PublishedActionsOnly.
        Call("invoke", new JsonObject { ["target"] = "reorder", ["action"] = "Secret" });
        Equal("secret", view.Ordered[^1]);
        AppContext.SetSwitch("System.Windows.Mcp.PublishedActionsOnly", true);
        try
        {
            Call("invoke", new JsonObject { ["target"] = "reorder", ["action"] = "Secret" });
            True(false, "refused");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("PublishedActionsOnly", StringComparison.Ordinal), ex.Message);
        }
        finally
        {
            AppContext.SetSwitch("System.Windows.Mcp.PublishedActionsOnly", false);
        }
    }

    [Test]
    public void Paths_TypeSteps_AndFindAll()
    {
        var page = new StackPanel { Name = "settingsPage", Children = { new CheckBox { Content = "One" }, new CheckBox { Content = "Two" }, new Button { Content = "Save" } } };
        Host(page, 200, 120);
        JsonObject found = Call("find", new JsonObject { ["selector"] = "settingsPage/type:CheckBox", ["all"] = true });
        Equal(2, global::WpfNt.Mcp.McpWire.Int(found["count"]));
        JsonObject one = Call("find", new JsonObject { ["selector"] = "settingsPage/type:CheckBox" });
        Equal("One", one["matches"]![0]!["text"]?.ToString());
    }
}
