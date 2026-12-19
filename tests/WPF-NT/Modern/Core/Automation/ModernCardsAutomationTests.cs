// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The automation API (IAutomationActions, IAutomationData; docs/MCP.md, "Actions", "Reading data") of WpfNt.Modern's
/// cards, lists, boards and navigation: ActionCard, ActionCardList, KanbanBoard, ActivityTimeline, ApprovalTrail, Stepper,
/// OrgChart, Avatar, AvatarGroup, SegmentedButton, ChipGroup, ChipLabel, NavigationShell, NavigationBar, EmptyState. The
/// click_* actions send real input: each test checks that the control's own event ran. Headless, in process.
/// </summary>
public sealed class ModernCardsAutomationTests : ModernTest
{
    private static object Act(object control, string action, params (string Name, object Value)[] arguments)
    {
        object result = ((IAutomationActions)control).Invoke(action, arguments.ToDictionary(a => a.Name, a => (object)a.Value));
        DoEvents();
        return result;
    }

    private static AutomationDataPage Data(object control, bool values = false)
        => ((IAutomationData)control).GetData(0, 100, new AutomationDataOptions(UnderlyingValues: values));

    private static string Columns(AutomationDataPage page) => string.Join(",", page.Columns);

    private static string Actions(object control) => string.Join(",", ((IAutomationActions)control).GetActions().Select(a => a.Name));

    private static object Detail(AutomationDataPage page, string key) => page.Details![key];

    private static void Same(object expected, object actual, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(actual))] string expression = null)
        => True(ReferenceEquals(expected, actual), $"{expression}: expected {expected ?? "null"}, got {actual ?? "null"}");

    // ---------------------------------------------------------------------------------------------------------
    // Cards
    // ---------------------------------------------------------------------------------------------------------

    [Test]
    public void ActionCard_ClicksHeaderAndCommands()
    {
        var card = new ActionCard { Title = "Rotate certificates", Description = "12 gateways", Badge = "Due", Selectable = true };
        card.Actions.Add(new CardAction { Name = "snooze", Text = "Snooze" });
        card.Actions.Add(new CardAction { Name = "run", Text = "Run now", Primary = true });
        int clicks = 0;
        string action = null;
        card.Click += (_, _) => clicks++;
        card.ActionClick += (_, e) => action = e.Action.Name;
        Host(card, 520, 140);

        Equal("click,click_action,select", Actions(card));
        Act(card, "click");
        Equal(1, clicks);
        True(card.Selected, "the real click toggled the selectable card");
        Act(card, "click_action", ("action", "Run now"));
        Equal("run", action);
        Act(card, "click_action", ("action", 0));
        Equal("snooze", action);
        Equal(1, clicks);
        Act(card, "select", ("selected", false));
        True(!card.Selected, "deselected");

        AutomationDataPage page = Data(card);
        Equal("Name,Text,Primary,Enabled", Columns(page));
        Equal(2, page.Count);
        Equal("Run now", page.Rows[1][1]);
        Equal(true, page.Rows[1][2]);
        Equal("card", Detail(page, "kind"));
        Equal("Rotate certificates", Detail(page, "title"));
    }

    public sealed class Milestone
    {
        public string Title { get; set; }

        public string Description { get; set; }

        public string Meta { get; set; }

        public string Badge { get; set; }
    }

    [Test]
    public void ActionCardList_VirtualRowsAndClicksFarDown()
    {
        var list = new ActionCardList { WindowSize = 8 };
        list.CardCreated += (_, e) => e.Card.Actions.Add(new CardAction { Name = "view", Text = "View" });
        list.DataSource = Enumerable.Range(1, 40).Select(i => new Milestone { Title = "Milestone " + i, Description = "Step " + i, Meta = "Roadmap", Badge = i % 2 == 0 ? "Late" : "" }).ToList();
        int clicked = -1;
        list.ItemClick += (_, e) => clicked = e.Index;
        Host(list, 540, 360);

        AutomationDataPage page = Data(list);
        Equal("Title,Description,Meta,Badge", Columns(page));
        Equal(40, page.Count);
        Equal("Milestone 30", page.Rows[29][0]);
        Equal("Late", page.Rows[29][3]);
        Equal("cards", Detail(page, "kind"));

        Act(list, "click_item", ("item", "Milestone 30"));
        Equal(29, clicked);
        ActionCard card = list.GetCard(35);
        True(card is null || card.Actions.Count == 1, "cards have their action");
        string action = null;
        Act(list, "scroll_to", ("item", 35));
        list.GetCard(35).ActionClick += (_, e) => action = e.Action.Name;
        Act(list, "click_action", ("item", 35), ("action", "view"));
        Equal("view", action);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boards
    // ---------------------------------------------------------------------------------------------------------

    public sealed class Job
    {
        public string Title { get; set; } = "";

        public string Status { get; set; } = "";

        public string Tag { get; set; } = "";

        public string Owner { get; set; } = "";

        public double? Progress { get; set; }

        public int Order { get; set; }
    }

    private static (KanbanBoard Board, List<Job> Jobs) Board()
    {
        var board = new KanbanBoard { Name = "board", TitleMember = "Title", StatusMember = "Status", TagMember = "Tag", AvatarMember = "Owner", ProgressMember = "Progress", OrderMember = "Order" };
        board.Columns.Add(new KanbanColumn { Text = "Backlog", Value = "todo" });
        board.Columns.Add(new KanbanColumn { Text = "In progress", Value = "doing", WipLimit = 2 });
        board.Columns.Add(new KanbanColumn { Text = "Done", Value = "done" });
        List<Job> jobs =
        [
            new() { Title = "Design the login page", Status = "todo", Tag = "Design", Owner = "Ada Lovelace", Order = 0 },
            new() { Title = "Database migration", Status = "todo", Tag = "Backend", Order = 1 },
            new() { Title = "Write release notes", Status = "todo", Order = 2 },
            new() { Title = "Payment provider", Status = "doing", Progress = 60, Order = 0 },
            new() { Title = "Dark mode", Status = "done", Progress = 100, Order = 0 },
        ];
        board.DataSource = jobs;
        return (board, jobs);
    }

    [Test]
    public void KanbanBoard_DataClicksMovesAndMore()
    {
        (KanbanBoard board, List<Job> jobs) = Board();
        board.MaxVisibleCards = 2;
        object clicked = null;
        object doubled = null;
        int moved = 0;
        board.CardClick += (_, e) => clicked = e.Item;
        board.CardDoubleClick += (_, e) => doubled = e.Item;
        board.CardMoved += (_, _) => moved++;
        Host(board, 900, 460);

        AutomationDataPage page = Data(board, values: true);
        Equal("Column,Position,Title,Tag,Meta,Avatar,Progress,Shown", Columns(page));
        Equal(5, page.Count);
        Equal("Backlog", page.Rows[0][0]);
        Equal("Design the login page", page.Rows[0][2]);
        Equal(false, page.Rows[2][7]);
        Equal(60.0, page.Rows[3][6]);
        Equal("doing", page.Values![3][0]);
        Equal("kanban", Detail(page, "kind"));
        Equal(3, ((object[])Detail(page, "lanes")).Length);

        Act(board, "click_card", ("card", "Payment provider"));
        Same(jobs[3], clicked);
        Act(board, "click_card", ("card", "Dark mode"), ("double", true));
        Same(jobs[4], doubled);

        Act(board, "show_more", ("column", "Backlog"));
        Equal(true, Data(board).Rows[2][7]);

        var result = (Dictionary<string, object>)Act(board, "move_card", ("card", "Write release notes"), ("column", "doing"), ("index", 0));
        Equal(true, result["moved"]);
        Equal(1, moved);
        Equal("doing", jobs[2].Status);
        Equal("In progress", Data(board).Rows[2][0]);

        // The WIP limit (2) of "In progress" refuses a third card, as a drop.
        result = (Dictionary<string, object>)Act(board, "move_card", ("card", "Dark mode"), ("column", "In progress"));
        Equal(false, result["moved"]);
        Equal("done", jobs[4].Status);
    }

    [Test]
    public void KanbanBoard_ThroughTheMcpTools()
    {
        (KanbanBoard board, List<Job> jobs) = Board();
        Host(board, 900, 460);

        JsonObject data = McpTests.Call("data", new JsonObject { ["target"] = "board", ["limit"] = 2 });
        Equal("kanban", data["kind"]?.ToString());
        Equal("[\"Backlog\",0,\"Design the login page\",\"Design\",\"\",\"Ada Lovelace\",null,true]", ((JsonArray)data["rows"]!)[0]!.ToJsonString());
        McpTests.Call("invoke", new JsonObject { ["target"] = "board", ["action"] = "move_card", ["arguments"] = new JsonObject { ["card"] = "Dark mode", ["column"] = "Backlog" } });
        Equal("todo", jobs[4].Status);
        try
        {
            McpTests.Call("invoke", new JsonObject { ["target"] = "board", ["action"] = "click_card", ["arguments"] = new JsonObject { ["card"] = "No such card" } });
            True(false, "an unknown card fails");
        }
        catch (global::WpfNt.Mcp.McpToolException ex)
        {
            True(ex.Message.Contains("no card 'No such card'"), ex.Message);
        }
    }

    [Test]
    public void ActivityTimeline_RowsClicksAndLoadMore()
    {
        ActivityTimeline timeline = TimelineTests.Create();
        TimelineItem clicked = null;
        int loads = 0;
        timeline.ItemClick += (_, e) => clicked = e.Item;
        timeline.LoadMore += (_, _) => loads++;
        Host(timeline, 420, 600);

        AutomationDataPage page = Data(timeline, values: true);
        Equal("Time,Title,Description,Group,Tone,Tag", Columns(page));
        Equal(4, page.Count);
        Equal("Payment captured", page.Rows[1][1]);
        Equal(page.Rows[0][3], page.Rows[1][3]);
        True(!Equals(page.Rows[1][3], page.Rows[2][3]), "the entries of the next day are under another heading");
        Equal(new DateTime(2026, 3, 9, 11, 15, 0), page.Values![1][0]);
        Equal("timeline", Detail(page, "kind"));

        Act(timeline, "click_item", ("item", "Shipment delayed"));
        Same(timeline.Items[2], clicked);
        Act(timeline, "load_more");
        Equal(1, loads);
    }

    [Test]
    public void ApprovalTrail_StepsAndDecisions()
    {
        var trail = new ApprovalTrail();
        trail.Steps.Add(new ApprovalStep { Text = "Maria Lopez", SubText = "Team lead", State = ApprovalState.Approved, Comment = "Budget fits." });
        trail.Steps.Add(new ApprovalStep { Text = "Ken Adams", SubText = "Finance", State = ApprovalState.Pending });
        trail.Steps.Add(new ApprovalStep { Text = "Sofia Rossi", SubText = "Director", State = ApprovalState.Waiting });
        ApprovalStep step = null, comment = null, approved = null, rejected = null;
        trail.StepClick += (_, e) => step = e.Step;
        trail.CommentClick += (_, e) => comment = e.Step;
        trail.Approved += (_, e) => approved = e.Step;
        trail.Rejected += (_, e) => rejected = e.Step;
        Host(trail, 640, 360);

        AutomationDataPage page = Data(trail, values: true);
        Equal("Text,SubText,State,Date,Comment,Pending", Columns(page));
        Equal(3, page.Count);
        Equal(true, page.Rows[1][5]);
        Equal("Pending", page.Values![1][2]);
        Equal("approval_trail", Detail(page, "kind"));
        Equal(1, Detail(page, "pending"));

        Act(trail, "click_step", ("step", "Sofia Rossi"));
        Same(trail.Steps[2], step);
        Act(trail, "click_comment", ("step", 0));
        Same(trail.Steps[0], comment);
        Act(trail, "reject");
        Same(trail.Steps[1], rejected);
        Act(trail, "approve");
        Same(trail.Steps[1], approved);
    }

    [Test]
    public void Stepper_NextPreviousGoToAndClicks()
    {
        var stepper = new Stepper { AllowStepClick = true };
        stepper.Steps.Add(new Step { Text = "Account" });
        stepper.Steps.Add(new Step { Text = "Billing" });
        stepper.Steps.Add(new Step { Text = "Delivery", Optional = true });
        stepper.Steps.Add(new Step { Text = "Review" });
        stepper.ActiveIndex = 0;
        int validations = 0;
        Step clicked = null;
        stepper.Validating += (_, _) => validations++;
        stepper.StepClick += (_, e) => clicked = e.Step;
        Host(stepper, 640, 120);

        Equal("next,previous,go_to,click_step", Actions(stepper));
        Act(stepper, "next");
        Equal(1, stepper.ActiveIndex);
        Equal(StepState.Completed, stepper.Steps[0].State);
        Act(stepper, "previous");
        Equal(0, stepper.ActiveIndex);
        Act(stepper, "go_to", ("step", "Billing"));
        Equal(1, stepper.ActiveIndex);
        Equal(3, validations);
        Act(stepper, "click_step", ("step", "Account"));
        Same(stepper.Steps[0], clicked);
        Equal(0, stepper.ActiveIndex);
        Throws<AutomationException>(() => Act(stepper, "go_to", ("step", "Review")));

        AutomationDataPage page = Data(stepper, values: true);
        Equal("Text,Description,State,Optional,Active,Clickable", Columns(page));
        Equal(true, page.Rows[0][4]);
        Equal("Completed", page.Values![0][2]);
        Equal(true, page.Rows[2][3]);
        Equal("steps", Detail(page, "kind"));
        Equal(0, Detail(page, "active_index"));
    }

    [Test]
    public void OrgChart_TreeRowsSelectExpandAndClicks()
    {
        var chart = new OrgChart();
        chart.Nodes.Add(new OrgNode { Id = "ceo", Text = "Maya Chen", SubText = "CEO" });
        chart.Nodes.Add(new OrgNode { Id = "product", ParentId = "ceo", Text = "Eli Morgan", SubText = "Product" });
        chart.Nodes.Add(new OrgNode { Id = "sales", ParentId = "ceo", Text = "Noah Patel", SubText = "Sales" });
        chart.Nodes.Add(new OrgNode { Id = "design", ParentId = "product", Text = "Ava Brooks", SubText = "Design" });
        OrgNode clicked = null, doubled = null;
        int expands = 0;
        chart.NodeClick += (_, e) => clicked = e.Node;
        chart.NodeDoubleClick += (_, e) => doubled = e.Node;
        chart.ExpandChanged += (_, _) => expands++;
        Host(chart, 900, 520);

        AutomationDataPage page = Data(chart);
        Equal("Path,Text,SubText,Id,Level,Children,Expanded,Shown,Selected", Columns(page));
        Equal(4, page.Count);
        Equal("0/0/0", page.Rows[2][0]);
        Equal("Ava Brooks", page.Rows[2][1]);
        Equal(2, page.Rows[2][4]);
        Equal(1, page.Rows[1][5]);
        Equal("org_chart", Detail(page, "kind"));

        Act(chart, "select", ("path", "Maya Chen/Noah Patel"));
        Same(chart.Nodes[2], clicked);
        Equal("0/1", Detail(Data(chart), "selected_path"));

        Act(chart, "collapse", ("path", "0/0"));
        True(!chart.IsExpanded(chart.Nodes[1]), "collapsed");
        Equal(false, Data(chart).Rows[2][7]);
        Act(chart, "click_node", ("path", "design"));
        True(chart.IsExpanded(chart.Nodes[1]), "its parent was expanded first");
        Same(chart.Nodes[3], clicked);
        Equal(2, expands);
        Act(chart, "click_node", ("path", "0"), ("double", true));
        Same(chart.Nodes[0], doubled);
        Throws<AutomationException>(() => Act(chart, "move_node", ("path", "design"), ("parent", "sales")));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Avatars, segments, chips
    // ---------------------------------------------------------------------------------------------------------

    [Test]
    public void Avatar_AndAvatarGroup_Clicks()
    {
        var avatar = new Avatar { Text = "Ada Lovelace", Label = "Ada" };
        int avatarClicks = 0;
        avatar.Click += (_, _) => avatarClicks++;
        var group = new AvatarGroup { MaxVisible = 3 };
        foreach (string name in new[] { "Francesca Longo", "Nadia Duarte", "Kenji Watanabe", "Omar Haddad", "Lena Berg" })
        {
            group.Items.Add(new AvatarItem { Text = name });
        }

        int item = -1, overflow = 0;
        group.ItemClick += (_, e) => item = e.Index;
        group.OverflowClick += (_, _) => overflow++;
        Host(new StackPanel { Children = { avatar, group } }, 300, 120);

        Act(avatar, "click");
        Equal(1, avatarClicks);
        Act(group, "click_item", ("item", "Nadia Duarte"));
        Equal(1, item);
        Act(group, "click_item", ("item", 0));
        Equal(0, item);
        Act(group, "click_overflow");
        Equal(1, overflow);
        Throws<AutomationException>(() => Act(group, "click_item", ("item", "Lena Berg")));

        AutomationDataPage page = Data(group);
        Equal("Text,Label,SubLabel,Presence,Shown", Columns(page));
        Equal(5, page.Count);
        Equal(false, page.Rows[4][4]);
        Equal("avatars", Detail(page, "kind"));
        Equal(2, Detail(page, "hidden"));
    }

    [Test]
    public void SegmentedButton_SelectChecksAndClicks()
    {
        var segments = new SegmentedButton();
        foreach (string text in new[] { "Day", "Week", "Month" })
        {
            segments.Items.Add(new Segment { Text = text, Value = text.ToLowerInvariant() });
        }

        int changes = 0;
        Segment clicked = null;
        segments.SelectionChanged += (_, _) => changes++;
        segments.ItemClick += (_, e) => clicked = e.Item;
        Host(segments, 300, 60);

        Act(segments, "click_item", ("item", "Week"));
        Same(segments.Items[1], clicked);
        Equal(1, segments.SelectedIndex);
        Act(segments, "select", ("item", "Month"));
        Equal(2, segments.SelectedIndex);
        True(changes >= 2, "SelectionChanged");
        Throws<AutomationException>(() => Act(segments, "select_items", ("items", new object[] { 0, 1 })));

        AutomationDataPage page = Data(segments, values: true);
        Equal("Text,Value,Count,Enabled,Selected", Columns(page));
        Equal(true, page.Rows[2][4]);
        Equal("month", page.Values![2][1]);
        Equal("segments", Detail(page, "kind"));
        Equal("One", Detail(page, "selection_mode"));
    }

    [Test]
    public void ChipGroup_AndChipLabel_ChecksRemovesAndClicks()
    {
        var chips = new ChipGroup { Closable = true, SelectionMode = SegmentSelectionMode.Multiple };
        foreach (string text in new[] { "Alpha", "Beta", "Gamma" })
        {
            chips.Items.Add(new Segment { Text = text });
        }

        Segment clicked = null, closed = null;
        chips.ItemClick += (_, e) => clicked = e.Item;
        chips.ChipClosed += (_, e) => closed = e.Item;
        var chip = new ChipLabel { Text = "Urgent", Selectable = true, Closable = true };
        int chipClicks = 0, chipCloses = 0;
        chip.Click += (_, _) => chipClicks++;
        chip.CloseClick += (_, _) => chipCloses++;
        Host(new StackPanel { Children = { chips, chip } }, 400, 140);

        True(Actions(chips).EndsWith(",remove"), Actions(chips));
        Act(chips, "click_item", ("item", "Alpha"));
        Same(chips.Items[0], clicked);
        Act(chips, "check", ("item", "Gamma"), ("checked", true));
        Equal("0,2", string.Join(",", chips.SelectedIndices));
        Act(chips, "select_items", ("items", new object[] { "Beta", "Gamma" }));
        Equal("1,2", string.Join(",", chips.SelectedIndices));
        Segment beta = chips.Items[1];
        Act(chips, "remove", ("item", "Beta"));
        Same(beta, closed);
        Equal(2, chips.Items.Count);

        AutomationDataPage page = Data(chips);
        Equal("chips", Detail(page, "kind"));
        Equal(true, Detail(page, "closable"));
        Equal("Gamma", page.Rows[1][0]);

        Act(chip, "click");
        Equal(1, chipClicks);
        True(chip.Selected, "the click toggled the selectable chip");
        Act(chip, "close");
        Equal(1, chipCloses);
        Equal(1, chipClicks);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Navigation
    // ---------------------------------------------------------------------------------------------------------

    [Test]
    public void NavigationShell_NavigateSelectAndBack()
    {
        var shell = new NavigationShell { IsSettingsVisible = true, DisplayMode = NavigationShellDisplayMode.Left, Content = new TextBlock { Text = "content" } };
        shell.MenuItems.Add(new NavigationShellItem { Content = "Inbox", Badge = 4 });
        shell.MenuItems.Add(new NavigationShellItem { Content = "Sent" });
        shell.FooterItems.Add(new NavigationShellItem { Content = "Help" });
        int invoked = 0;
        shell.ItemInvoked += (_, _) => invoked++;
        Host(shell, 1100, 600);

        AutomationDataPage page = Data(shell);
        Equal("Text,Area,Selected,Enabled,Badge,Page", Columns(page));
        Equal(4, page.Count);
        Equal("Inbox", page.Rows[0][0]);
        Equal("4", page.Rows[0][4]);
        Equal("footer", page.Rows[2][1]);
        Equal("settings", page.Rows[3][1]);
        Equal("navigation", Detail(page, "kind"));

        Act(shell, "navigate", ("item", "Sent"));
        Equal(1, invoked);
        Equal("Sent", ((NavigationShellItem)shell.SelectedItem).Content);
        Equal(true, Data(shell).Rows[1][2]);
        True(shell.CanGoBack, "the previous section is in the history");
        Act(shell, "back");
        Equal("Inbox", ((NavigationShellItem)shell.SelectedItem).Content);
        Act(shell, "select", ("item", "Settings"));
        Same(shell.SettingsItem, shell.SelectedContainer);
        Equal(1, invoked);
        Act(shell, "collapse");
        True(!shell.IsPaneOpen, "the pane closed");
    }

    [Test]
    public void NavigationBar_BackCommandsAndData()
    {
        var bar = new NavigationBar { Title = "Orders", BackButtonVisibility = NavigationBarBackButtonVisibility.Visible };
        int saves = 0, backs = 0;
        var save = new Button { Content = "Save" };
        save.Click += (_, _) => saves++;
        bar.PrimaryCommands.Add(save);
        bar.SecondaryCommands.Add(new MenuItem { Header = "Export" });
        bar.BackRequested += (_, e) =>
        {
            backs++;
            e.Cancel = true;
        };
        Host(bar, 600, 80);

        AutomationDataPage page = Data(bar);
        Equal("Text,Area,Enabled", Columns(page));
        Equal(2, page.Count);
        Equal("Save", page.Rows[0][0]);
        Equal("secondary", page.Rows[1][1]);
        Equal("navigation_bar", Detail(page, "kind"));
        Equal("Orders", Detail(page, "title"));

        Act(bar, "back");
        Equal(1, backs);
        Act(bar, "click_command", ("command", "Save"));
        Equal(1, saves);
    }

    [Test]
    public void EmptyState_ActionButtons()
    {
        var empty = new EmptyState { Title = "No orders", ActionText = "Create an order" };
        int actions = 0;
        empty.ActionClick += (_, _) => actions++;
        Host(empty, 400, 300);

        Act(empty, "click_action");
        Equal(1, actions);
        AutomationException error = Throws<AutomationException>(() => Act(empty, "click_secondary_action"));
        True(error.Message.Contains("no secondary action"), error.Message);
    }

    [Test]
    public void Errors_AreAutomationExceptions()
    {
        (KanbanBoard board, _) = Board();
        Host(board, 900, 460);
        AutomationException error = Throws<AutomationException>(() => Act(board, "click_card", ("card", 42)));
        True(error.Message.Contains("out of range"), error.Message);
        error = Throws<AutomationException>(() => Act(board, "fly"));
        True(error.Message.Contains("has no action 'fly'"), error.Message);
        error = Throws<AutomationException>(() => Act(board, "show_more", ("column", "Done")));
        True(error.Message.Contains("shows all its cards"), error.Message);
    }
}
