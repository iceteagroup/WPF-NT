// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Media;
using MS.Internal.WpfNt.Automation;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The automation API (IAutomationActions, IAutomationData) of the modern inputs, editors and dialogs: AutoSuggestBox,
/// ColorPicker, ColorPickerButton, NumericUpDown, ToggleSwitch, RatingControl, CommandPalette, QueryBuilder, DiffViewer,
/// DropZone, ContentDialog, InfoBar, MenuFlyout, notifications, Snackbar, ProgressRing and the painted grid cells (docs/MCP.md,
/// "Actions", "Reading data"). The actions send real input (clicks, keys), so the controls' events are the user's.
/// Headless, in process.
/// </summary>
public sealed class ModernInputsAutomationTests : ModernTest
{
    private static object Act(object control, string action, params (string Name, object Value)[] arguments)
        => ((IAutomationActions)control).Invoke(action, arguments.ToDictionary(a => a.Name, a => (object)a.Value));

    private static AutomationDataPage Data(object control, bool values = false) => ((IAutomationData)control).GetData(0, 100, new AutomationDataOptions(UnderlyingValues: values));

    private static string Columns(AutomationDataPage page) => string.Join(",", page.Columns);

    private static string Column(AutomationDataPage page, int column) => string.Join(",", page.Rows.Select(r => Convert.ToString(r[column], System.Globalization.CultureInfo.InvariantCulture)));

    private static string Names(object control) => string.Join(",", ((IAutomationActions)control).GetActions().Select(a => a.Name));

    private static JsonObject Call(string tool, JsonObject args) => McpTests.Call(tool, args);

    [Test]
    public void NumericUpDown_RealTypingClicksData_AndErrors()
    {
        var number = new NumericUpDown { Name = "quantity", Width = 160, Minimum = 0, Maximum = 10, Value = 2 };
        int changes = 0;
        number.ValueChanged += (_, _) => changes++;
        Host(new StackPanel { Children = { number } }, 300, 100);

        Equal("type,up,down", Names(number));
        Act(number, "up", ("times", 2));
        Equal(4.0, number.Value);
        Equal(2, changes); // two real clicks on the up button
        Act(number, "type", ("text", "7"));
        Equal(7.0, number.Value);
        Equal("7", number.TextBox.Text);

        AutomationDataPage page = Data(number);
        Equal("Value,Minimum,Maximum,Text", Columns(page));
        Equal(7.0, page.Rows[0][0]);
        Equal("number", page.Details["kind"]);

        // What the control cannot take is an AutomationException (the tool's error), not a change.
        AutomationException error = Throws<AutomationException>(() => Act(number, "type", ("text", "abc")));
        True(error.Message.Contains("not a number", StringComparison.Ordinal), error.Message);
        Equal(7.0, number.Value);
        Throws<AutomationException>(() => Act(number, "spin"));
        try
        {
            Call("invoke", new JsonObject { ["target"] = "quantity", ["action"] = "type", ["arguments"] = new JsonObject { ["text"] = "x" } });
            True(false, "refused");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("not a number", StringComparison.Ordinal), ex.Message);
        }
    }

    [Test]
    public void AutoSuggestBox_TypeSelectChooseSubmit()
    {
        string[] fruits = ["Apple", "Apricot", "Avocado", "Banana"];
        var box = new AutoSuggestBox { Name = "fruit", Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        var reasons = new List<AutoSuggestionBoxTextChangeReason>();
        var chosen = new List<object>();
        var submitted = new List<(string Query, object Chosen)>();
        box.TextChanged += (sender, args) =>
        {
            reasons.Add(args.Reason);
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                sender.ItemsSource = fruits.Where(f => f.StartsWith(sender.Text, StringComparison.OrdinalIgnoreCase)).ToList();
            }
        };
        box.SuggestionChosen += (_, args) => chosen.Add(args.SelectedItem);
        box.QuerySubmitted += (_, args) => submitted.Add((args.QueryText, args.ChosenSuggestion));
        Host(new StackPanel { Children = { box } }, 400, 300);

        Act(box, "type", ("text", "ap"));
        DoEvents();
        Equal("ap", box.Text);
        True(reasons.Contains(AutoSuggestionBoxTextChangeReason.UserInput), "typed as the user");
        AutomationDataPage page = Data(box);
        Equal("Text,Selected", Columns(page));
        Equal("Apple,Apricot", Column(page, 0));
        Equal("suggestions", page.Details["kind"]);

        Act(box, "select", ("item", "Apricot"));
        Equal("Apricot", chosen[^1]);
        Equal("Apricot", box.Text);
        Act(box, "submit");
        Equal(("Apricot", (object)"Apricot"), submitted[^1]);

        Act(box, "type", ("text", "a"));
        DoEvents();
        Equal(3, Data(box).Count);
        Act(box, "choose_suggestion", ("item", "Avocado"));
        DoEvents();
        Equal("Avocado", box.Text);
        Equal(("Avocado", (object)"Avocado"), submitted[^1]); // the real click submitted it
        Throws<AutomationException>(() => Act(box, "choose_suggestion", ("item", "Cherry")));
    }

    [Test]
    public void ColorPicker_SetColorPickAndButton()
    {
        var picker = new ColorPicker { Width = 300 };
        var button = new ColorPickerButton { Color = Colors.White };
        var changes = new List<Color>();
        picker.ColorChanged += (_, e) => changes.Add(e.NewColor);
        Host(new StackPanel { Children = { picker, button } }, 360, 560);

        Act(picker, "set_color", ("color", "#FF8000"));
        Equal(Color.FromRgb(0xFF, 0x80, 0x00), picker.Color);
        Equal(Color.FromRgb(0xFF, 0x80, 0x00), changes[^1]); // typed into the hex box, Enter committed it
        AutomationDataPage page = Data(picker);
        Equal("Hex,R,G,B,A", Columns(page));
        Equal("#FFFF8000", page.Rows[0][0]); // IsAlphaEnabled: #AARRGGBB
        Equal(128, page.Rows[0][2]);
        Equal("color", page.Details["kind"]);

        Act(picker, "pick", ("saturation", 0.0), ("brightness", 1.0));
        DoEvents();
        True(picker.Saturation < 0.05 && picker.Value > 0.95, $"the click picked white ({picker.Saturation}, {picker.Value})");
        True(changes.Count >= 2, "the click changed the color");
        Throws<AutomationException>(() => Act(picker, "set_color", ("color", "not a color")));

        Act(button, "set_color", ("color", "Red"));
        DoEvents();
        Equal(Colors.Red, button.Color);
        True(!button.Flyout.IsOpen, "closed again");
        Act(button, "open");
        True(button.Flyout.IsOpen, "the click opened the flyout");
        Act(button, "close");
        DoEvents();
        True(!button.Flyout.IsOpen, "closed");
        Equal("#FF0000", Data(button).Rows[0][0]);
    }

    [Test]
    public void ToggleSwitch_Rating_ProgressRing()
    {
        var toggle = new ToggleSwitch { Header = "Wi-Fi" };
        var rating = new RatingControl { MaxRating = 5, HorizontalAlignment = HorizontalAlignment.Left };
        var ring = new ProgressRing { IsIndeterminate = false, Value = 40, Width = 40, Height = 40 };
        int toggled = 0;
        double rated = -1;
        toggle.Toggled += (_, _) => toggled++;
        rating.ValueChanged += (_, e) => rated = e.NewValue;
        Host(new StackPanel { Children = { toggle, rating, ring } }, 300, 200);

        Act(toggle, "toggle");
        DoEvents();
        True(toggle.IsOn, "on");
        Equal(1, toggled);
        Act(toggle, "check", ("checked", true));
        Equal(1, toggled); // already on: no click
        Act(toggle, "check", ("checked", false));
        True(!toggle.IsOn, "off");
        Equal(false, Data(toggle).Rows[0][0]);

        Act(rating, "rate", ("value", 4));
        Equal(4.0, rating.Value);
        Equal(4.0, rated);
        Equal(4.0, Data(rating).Rows[0][0]);
        Throws<AutomationException>(() => Act(rating, "rate", ("value", 9)));

        AutomationDataPage progress = Data(ring);
        Equal("Value,Minimum,Maximum,Active,Indeterminate", Columns(progress));
        Equal(40.0, progress.Rows[0][0]);
    }

    [Test]
    public void CommandPalette_OpenFilterRunSelect()
    {
        var editor = new TextBox { Width = 200 };
        Host(new Grid { Children = { editor } }, 760, 520);
        editor.Focus();
        DoEvents();
        using CommandPalette palette = CommandPaletteTests.Create();
        var executed = new List<string>();
        var queries = new List<string>();
        palette.CommandExecuted += (_, e) => executed.Add(e.Command.Text);
        palette.QueryChanged += (_, e) => queries.Add(e.Query);

        // Closed: every command.
        AutomationDataPage all = Data(palette);
        Equal("Text,Shortcut,Group,Description,Enabled,Selected", Columns(all));
        Equal(5, all.Count);
        Equal("commands", all.Details["kind"]);

        Act(palette, "open");
        DoEvents();
        True(palette.IsOpen, "the shortcut opened it");
        Act(palette, "filter", ("text", "people"));
        DoEvents();
        Equal("Invite member", Column(Data(palette), 0));
        Equal("people", queries[^1]);

        // The popup's content has the palette's actions and data.
        True(Names(palette.PopupControl).Contains("run_command", StringComparison.Ordinal), "the popup content's actions");
        Act(palette.PopupControl, "run_command", ("command", "Toggle dark mode"));
        DoEvents();
        Equal("Toggle dark mode", executed[^1]); // filtered by its text, then a real click on its row
        True(!palette.IsOpen, "closed after running");

        Act(palette, "open", ("query", "pro"));
        DoEvents();
        Act(palette, "select", ("command", "Open recent"));
        Equal("Open recent", Data(palette).Details["selected"]);
        Act(palette, "submit");
        DoEvents();
        Equal("Open recent", executed[^1]);
        Act(palette, "open");
        Act(palette, "close");
        True(!palette.IsOpen, "Escape closed it");
        Throws<AutomationException>(() => Act(palette, "run_command", ("command", "Archive project")));
        Act(palette, "close");
    }

    [Test]
    public void QueryBuilder_RulesGroupsAndData()
    {
        var builder = new QueryBuilder { Name = "query", Width = 560 };
        builder.Fields.Add(new FilterField("Name", "Name"));
        builder.Fields.Add(new FilterField("Amount", "Amount", FilterFieldType.Number));
        builder.Fields.Add(new FilterField("Status", "Status", FilterFieldType.Choice, ["Open", "Won", "Lost"]));
        int added = 0, removed = 0;
        builder.RuleAdded += (_, _) => added++;
        builder.RuleRemoved += (_, _) => removed++;
        Host(builder, 620, 460);

        Act(builder, "add_rule", ("field", "Amount"), ("operator", ">="), ("value", "100"));
        Equal(1, added);
        Equal("([Amount] >= 100)", builder.ToExpression());
        Act(builder, "add_rule", ("field", "Status"), ("value", "Won"));
        Equal("([Amount] >= 100 AND [Status] = 'Won')", builder.ToExpression());
        Act(builder, "set_combinator", ("combinator", "any"));
        Equal(QueryLogic.Or, builder.Root.Logic);
        Act(builder, "add_group");
        Act(builder, "add_rule", ("group", "0"), ("field", "Name"), ("operator", "Contains"), ("value", "Ltd"));
        Equal("([Amount] >= 100 OR [Status] = 'Won' OR ([Name] CONTAINS 'Ltd'))", builder.ToExpression());
        Act(builder, "set_rule", ("rule", 0), ("value", "250"));
        Equal("250", builder.Root.Rules[0].Value);

        AutomationDataPage page = Data(builder, values: true);
        Equal("Group,Rule,Field,Operator,Value,Combinator", Columns(page));
        Equal("root,root,0", Column(page, 0));
        Equal("Amount,Status,Name", Column(page, 2));
        Equal("GreaterThanOrEqual", page.Values[0][3]);
        Equal(builder.ToExpression(), page.Details["expression"]);

        Act(builder, "remove_rule", ("rule", 1));
        Equal(1, removed);
        Act(builder, "remove_group", ("group", "0"));
        Equal("([Amount] >= 250)", builder.ToExpression());

        JsonObject data = Call("data", new JsonObject { ["target"] = "query" });
        Equal("query", data["kind"]?.ToString());
        try
        {
            Call("invoke", new JsonObject { ["target"] = "query", ["action"] = "add_rule", ["arguments"] = new JsonObject { ["group"] = "7" } });
            True(false, "refused");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("no group", StringComparison.Ordinal), ex.Message);
        }
    }

    [Test]
    public void DiffViewer_ChangesClicksRevert()
    {
        DiffViewer viewer = DiffViewerTests.Create();
        var events = new List<string>();
        viewer.FieldClick += (_, e) => events.Add("field:" + e.Field.Name);
        viewer.RevertClick += (_, e) => events.Add("revert:" + e.Field.Name);
        Host(viewer, 620, 320);

        AutomationDataPage page = Data(viewer);
        Equal("Field,Old,New,Changed", Columns(page));
        Equal("Company,Status,Owner,Region", Column(page, 0));
        Equal("Northwind Labs", page.Rows[0][2]);
        Equal("True,True,False,True", Column(page, 3));
        Equal(3, page.Details["changes"]);

        Equal("Company", ((Dictionary<string, object>)Act(viewer, "next_change"))["field"]);
        Equal("Status", ((Dictionary<string, object>)Act(viewer, "next_change"))["field"]);
        Equal("Region", ((Dictionary<string, object>)Act(viewer, "next_change"))["field"]); // Owner is unchanged
        Equal("Status", ((Dictionary<string, object>)Act(viewer, "previous_change"))["field"]);
        Equal("Status", Data(viewer).Details["current"]);

        Act(viewer, "click_field", ("field", "Owner"));
        Act(viewer, "revert", ("field", "Company"));
        Equal("field:Owner,revert:Company", string.Join(",", events));
        Throws<AutomationException>(() => Act(viewer, "revert", ("field", "Region")));
        Act(viewer, "show_unchanged", ("show", false));
        True(!viewer.ShowUnchanged, "the toggle hid the unchanged");
    }

    [Test]
    public void DropZone_AddFilesClickRemove()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wpfnt-dropzone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string report = Path.Combine(folder, "report.csv");
            string empty = Path.Combine(folder, "empty.txt");
            File.WriteAllText(report, "a,b\n1,2\n");
            File.WriteAllText(empty, "");
            var zone = new DropZone { UploadMode = DropZoneUploadMode.Manual };
            var events = new List<string>();
            zone.FilesAdded += (_, e) => events.Add("added:" + e.File.Name);
            zone.ValidationFailed += (_, e) => events.Add("failed:" + e.File.Name);
            zone.FileClick += (_, e) => events.Add("click:" + e.File.Name);
            zone.FileRemoved += (_, e) => events.Add("removed:" + e.File.Name);
            Host(zone, 560, 360);

            Act(zone, "add_files", ("paths", new object[] { report, empty }));
            DoEvents();
            Equal("added:report.csv,failed:empty.txt", string.Join(",", events));
            AutomationDataPage page = Data(zone, values: true);
            Equal("Name,Size,Type,Status,Message", Columns(page));
            Equal("report.csv,empty.txt", Column(page, 0));
            Equal("CSV", page.Rows[0][2]);
            Equal("Invalid", page.Rows[1][3]);
            Equal(8L, page.Values[0][1]);
            Equal("files", page.Details["kind"]);

            Act(zone, "click_file", ("file", "report.csv"));
            Act(zone, "remove_file", ("file", "report.csv"));
            Equal("click:report.csv", events[^2]);
            Equal("removed:report.csv", events[^1]);
            Throws<AutomationException>(() => Act(zone, "click_file", ("file", "missing.pdf")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void ContentDialog_InfoBar_ButtonsByRealClicks()
    {
        var bar = new InfoBar { Title = "Saved", Message = "The order was saved.", Severity = InfoBarSeverity.Success, IsOpen = true, IsClosable = true };
        var host = new StackPanel { Children = { bar } };
        Host(host, 600, 420);
        Window window = Window.GetWindow(host);
        int closeClicks = 0;
        bar.CloseButtonClick += (_, _) => closeClicks++;

        AutomationDataPage info = Data(bar);
        Equal("Severity,Title,Message,Open", Columns(info));
        Equal("Success", info.Rows[0][0]);
        Act(bar, "close");
        Equal(1, closeClicks);
        True(!bar.IsOpen, "the close button closed it");
        Throws<AutomationException>(() => Act(bar, "close"));

        var dialog = new ContentDialog { Title = "Delete?", Content = "It cannot be undone.", PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
        int primary = 0;
        dialog.PrimaryButtonClick += (_, _) => primary++;
        Task<ContentDialogResult> shown = dialog.ShowAsync(window);
        DoEvents();
        AutomationDataPage page = Data(dialog);
        Equal("Title,Content,PrimaryButton,SecondaryButton,CloseButton,DefaultButton", Columns(page));
        Equal("Delete?", page.Rows[0][0]);
        Equal("It cannot be undone.", page.Rows[0][1]);
        Equal(null, page.Rows[0][3]);
        Throws<AutomationException>(() => Act(dialog, "secondary"));
        Act(dialog, "primary");
        DoEvents();
        Equal(1, primary);
        True(shown.IsCompleted && shown.Result == ContentDialogResult.Primary, "closed with Primary");
        Throws<AutomationException>(() => Act(dialog, "primary"));
    }

    [Test]
    public void MenuFlyout_Notifications_Snackbar()
    {
        var sort = new Button { Content = "Sort", Width = 100, HorizontalAlignment = HorizontalAlignment.Left };
        var byName = new RadioMenuFlyoutItem { Text = "By name", GroupName = "sort", IsChecked = true };
        var byDate = new RadioMenuFlyoutItem { Text = "By date", GroupName = "sort" };
        var export = new MenuFlyoutSubItem { Text = "Export" };
        var pdf = new MenuFlyoutItem { Text = "PDF" };
        export.Items.Add(pdf);
        var menu = new MenuFlyout { Items = { byName, byDate, new MenuFlyoutSeparator(), export } };
        Flyouts.SetFlyout(sort, menu);
        var clicks = new List<string>();
        byDate.Click += (_, _) => clicks.Add("date");
        pdf.Click += (_, _) => clicks.Add("pdf");
        var panel = new StackPanel { Children = { sort } };
        HeadlessWindow headless = Host(panel, 600, 420);
        Window window = Window.GetWindow(panel);
        try
        {
            MenuAndNotifications(menu, sort, headless, window, byName, byDate, clicks);
        }
        finally
        {
            menu.Hide();
            System.Windows.Input.Mouse.Capture(null);
        }
    }

    private static void MenuAndNotifications(MenuFlyout menu, Button sort, HeadlessWindow headless, Window window, RadioMenuFlyoutItem byName, RadioMenuFlyoutItem byDate, List<string> clicks)
    {
        AutomationDataPage items = Data(menu);
        Equal("Path,Text,Kind,Checked,Enabled,Shortcut", Columns(items));
        Equal("0,1,2,3,3/0", Column(items, 0));
        Equal("radio,radio,separator,submenu,item", Column(items, 2));
        Throws<AutomationException>(() => Act(menu, "click_item", ("item", "By date"))); // never shown: no target

        Point at = CenterOf(sort);
        headless.Click(at.X, at.Y);
        DoEvents();
        True(menu.IsOpen, "the button opened the menu");
        Act(menu, "click_item", ("item", "By date"));
        DoEvents();
        Equal("date", clicks[^1]);
        True(byDate.IsChecked && !byName.IsChecked, "the radio item checked");
        Act(menu, "click_item", ("item", "Export > PDF"));
        DoEvents();
        Equal("pdf", clicks[^1]);

        // Notifications and snackbars.
        NotificationHost notifications = NotificationHost.For(window);
        int opened = 0, closedNote = 0;
        notifications.Show("Saved", "Order 7 was saved.", InfoBarSeverity.Success, TimeSpan.Zero, onClick: () => opened++);
        notifications.Show("Shipped", "Order 8 left.", InfoBarSeverity.Informational, TimeSpan.Zero, onClose: () => closedNote++);
        DoEvents();
        Equal("Saved,Shipped", Column(Data(notifications), 0));
        Act(notifications, "close", ("item", "Shipped"));
        Equal(1, closedNote);
        Act(notifications, "click_item", ("item", "Saved"));
        DoEvents();
        Equal(1, opened);
        Equal(0, notifications.Shown.Count);

        int undone = 0;
        Snackbar snackbar = Snackbar.Show(window, "Deleted", "Undo", () => undone++, TimeSpan.FromMinutes(1));
        DoEvents();
        Equal("Deleted", Data(snackbar).Rows[0][0]);
        Act(snackbar, "click_action");
        Equal(1, undone);
        True(!snackbar.IsOpen, "the action closed it");
    }

    /// <summary>A row of the actions grid.</summary>
    public sealed class Order
    {
        public string Customer { get; set; }
    }

    [Test]
    public void DataGridViewActionsCell_ClickActionAndOverflow()
    {
        var actions = new DataGridViewActionsColumn { Header = "Actions", Overflow = 2, Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
        actions.Actions.Add(new CardAction { Name = "view", Text = "View" });
        actions.Actions.Add(new CardAction { Name = "ship", Text = "Ship" });
        actions.Actions.Add(new CardAction { Name = "archive", Text = "Archive" });
        var orders = new List<Order> { new() { Customer = "Alfreds" }, new() { Customer = "Bon app'" } };
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 44, ItemsSource = orders };
        grid.Columns.Add(new DataGridTextColumn { Header = "Customer", Binding = new System.Windows.Data.Binding("Customer"), Width = 140 });
        grid.Columns.Add(actions);
        var clicked = new List<(string Action, object Item)>();
        actions.ActionClick += (_, e) => clicked.Add((e.Action.Name, e.DataBoundItem));
        Host(grid, 640, 200);

        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(1);
        var cell = (DataGridViewVisualCell)actions.GetCellContent(row);
        True(Names(cell).Contains("click_action", StringComparison.Ordinal), "an actions cell clicks its actions");
        AutomationDataPage parts = Data(cell);
        Equal("Part,Name,Enabled", Columns(parts));
        Equal("View,Ship,…", Column(parts, 0));
        Equal("cell", parts.Details["kind"]);

        Act(cell, "click_action", ("action", "Ship"));
        DoEvents();
        Equal(("ship", (object)orders[1]), clicked[^1]);
        Act(cell, "click_action", ("action", "archive"));
        DoEvents();
        Equal(("archive", (object)orders[1]), clicked[^1]); // through the overflow menu
        Act(cell, "click_part", ("part", "view"));
        DoEvents();
        Equal(("view", (object)orders[1]), clicked[^1]);
        Throws<AutomationException>(() => Act(cell, "click_action", ("action", "Delete")));
    }
}
