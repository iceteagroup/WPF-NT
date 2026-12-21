// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace ThemeBuilder.Preview;

/// <summary>
/// The controls the preview shows in the theme, on four pages: controls; lists and data; menus and containers; type
/// and the modern controls (the gallery of DesktopThemeTests).
/// </summary>
internal static class PreviewGallery
{
    public static TabControl Create(out ContextMenu contextMenu, out FrameworkElement contextTarget, out Button hoverButton)
    {
        var tabs = new TabControl { Margin = new Thickness(12) };
        tabs.Items.Add(new TabItem { Header = "Controls", Content = Scroll(Controls(out hoverButton)) });
        tabs.Items.Add(new TabItem { Header = "Lists and data", Content = Scroll(Lists()) });
        tabs.Items.Add(new TabItem { Header = "Menus and containers", Content = Scroll(Menus(out contextMenu, out contextTarget)) });
        tabs.Items.Add(new TabItem { Header = "Type and modern", Content = Scroll(TypeAndModern()) });
        tabs.SelectedIndex = 0;
        return tabs;
    }

    private static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(16, 12, 16, 12),
    };

    private static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, style);
        return element;
    }

    private static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        foreach (UIElement child in children)
        {
            if (child is FrameworkElement fe && fe.Margin == default)
            {
                fe.Margin = new Thickness(0, 0, 8, 0);
            }

            row.Children.Add(child);
        }

        return row;
    }

    private static StackPanel Section(string title, params UIElement[] children)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        panel.Children.Add(Styled(new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 8) }, "BodyStrongTextBlockStyle"));
        foreach (UIElement child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    private static Grid Columns(UIElement left, UIElement right)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 400 },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 410 },
            },
        };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private static TextBox Field(string text, double width = 190) => new() { Text = text, Width = width, Margin = new Thickness(0, 0, 12, 0) };

    private static UIElement Controls(out Button hoverButton)
    {
        hoverButton = new Button { Content = "Hovered" };
        var left = new StackPanel();
        left.Children.Add(Section(
            "Buttons",
            Row(new Button { Content = "Default", IsDefault = true }, new Button { Content = "Button" }, hoverButton, new Button { Content = "Disabled", IsEnabled = false }),
            Row(Styled(new Button { Content = "Accent" }, "AccentButtonStyle"), Styled(new Button { Content = "Subtle" }, "SubtleButtonStyle"), Styled(new Button { Content = "Delete" }, "DangerButtonStyle")),
            Row(new ToggleButton { Content = "Toggle" }, new ToggleButton { Content = "Checked", IsChecked = true }, new RepeatButton { Content = "Repeat" })));
        left.Children.Add(Section(
            "Selection",
            Row(new CheckBox { Content = "Unchecked" }, new CheckBox { Content = "Checked", IsChecked = true }, new CheckBox { Content = "Mixed", IsThreeState = true, IsChecked = null }, new CheckBox { Content = "Off", IsEnabled = false, IsChecked = true }),
            Row(new RadioButton { Content = "Day", GroupName = "preview" }, new RadioButton { Content = "Week", GroupName = "preview", IsChecked = true }, new RadioButton { Content = "Month", GroupName = "preview", IsEnabled = false }),
            Row(Styled(new CheckBox { Content = "Wi-Fi", IsChecked = true }, "SwitchStyle"), Styled(new ToggleButton { Content = "Bluetooth" }, "SwitchStyle"), Styled(new CheckBox { Content = "Locked", IsChecked = true, IsEnabled = false }, "SwitchStyle"))));
        var readOnly = Field("Read only");
        readOnly.IsEnabled = false;
        left.Children.Add(Section(
            "Forms",
            Row(Field("Name"), Field("Filled")),
            Row(new PasswordBox { Width = 190, Password = "secret", Margin = new Thickness(0, 0, 12, 0) }, readOnly),
            Row(new ComboBox { Width = 190, Margin = new Thickness(0, 0, 12, 0), ItemsSource = new[] { "Espresso", "Cappuccino", "Latte" }, SelectedIndex = 1 }, new ComboBox { Width = 190, IsEditable = true, ItemsSource = new[] { "Lisbon", "Porto" }, Text = "Lisbon" }),
            Row(new DatePicker { Width = 190, SelectedDate = new DateTime(2026, 11, 16) })));

        var right = new StackPanel();
        right.Children.Add(Section(
            "Range",
            new Slider { Width = 400, Minimum = 0, Maximum = 100, Value = 40, HorizontalAlignment = HorizontalAlignment.Left },
            new ProgressBar { Width = 400, Height = 8, Value = 60, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left },
            new ProgressBar { Width = 400, Height = 8, IsIndeterminate = false, Value = 25, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }));
        right.Children.Add(Section("Calendar", new Calendar { DisplayDate = new DateTime(2026, 11, 1), SelectedDate = new DateTime(2026, 11, 18), IsTodayHighlighted = false, HorizontalAlignment = HorizontalAlignment.Left }));
        right.Children.Add(Section("Links and text", new TextBlock { Inlines = { new System.Windows.Documents.Run("A text with "), new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("a link")), new System.Windows.Documents.Run(" in it.") } }, new Label { Content = "_Label with an access key" }));
        return Columns(left, right);
    }

    private sealed class Person
    {
        public string Name { get; set; }

        public string Role { get; set; }

        public int Tasks { get; set; }

        public bool Active { get; set; }
    }

    private static UIElement Lists()
    {
        var people = new[]
        {
            new Person { Name = "Maya Chen", Role = "Design", Tasks = 12, Active = true },
            new Person { Name = "Leo Rossi", Role = "Engineering", Tasks = 7, Active = true },
            new Person { Name = "Ana Silva", Role = "Research", Tasks = 3 },
            new Person { Name = "Ken Ito", Role = "Support", Tasks = 9, Active = true },
        };
        var left = new StackPanel();
        left.Children.Add(Section("List box", new ListBox { Height = 130, Width = 400, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = new[] { "Inbox", "Outbox", "Favorites", "Drafts", "Trash", "Archive" }, SelectedIndex = 1 }));
        var tree = new TreeView { Height = 170, Width = 400, HorizontalAlignment = HorizontalAlignment.Left };
        var root = new TreeViewItem { Header = "Documents", IsExpanded = true };
        root.Items.Add(new TreeViewItem { Header = "Invoices", IsSelected = true });
        root.Items.Add(new TreeViewItem { Header = "Photos", IsExpanded = true, Items = { new TreeViewItem { Header = "2026" }, new TreeViewItem { Header = "2025" } } });
        tree.Items.Add(root);
        tree.Items.Add(new TreeViewItem { Header = "Music", Items = { new TreeViewItem { Header = "Jazz" } } });
        left.Children.Add(Section("Tree", tree));

        var right = new StackPanel();
        var grid = new DataGrid { ItemsSource = people, Height = 180, Width = 400, HorizontalAlignment = HorizontalAlignment.Left, AutoGenerateColumns = false, CanUserAddRows = false };
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "", Binding = new Binding("Active"), Width = 36 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Role", Binding = new Binding("Role"), Width = 120, SortDirection = ListSortDirection.Ascending });
        grid.Columns.Add(new DataGridTextColumn { Header = "Tasks", Binding = new Binding("Tasks"), Width = 70 });
        grid.SelectedIndex = 1;
        right.Children.Add(Section("Data grid", grid));
        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Name", DisplayMemberBinding = new Binding("Name"), Width = 170 });
        view.Columns.Add(new GridViewColumn { Header = "Role", DisplayMemberBinding = new Binding("Role"), Width = 140 });
        view.Columns.Add(new GridViewColumn { Header = "Tasks", DisplayMemberBinding = new Binding("Tasks"), Width = 80 });
        right.Children.Add(Section("List view", new ListView { View = view, ItemsSource = people, SelectedIndex = 2, Height = 150, Width = 400, HorizontalAlignment = HorizontalAlignment.Left }));
        return Columns(left, right);
    }

    private static UIElement Menus(out ContextMenu contextMenu, out FrameworkElement contextTarget)
    {
        var left = new StackPanel();
        var menu = new Menu
        {
            Items =
            {
                new MenuItem { Header = "_File", Items = { new MenuItem { Header = "New" }, new MenuItem { Header = "Open..." } } },
                new MenuItem { Header = "_Edit" },
                new MenuItem { Header = "_View" },
                new MenuItem { Header = "_Help" },
            },
        };
        contextMenu = new ContextMenu
        {
            Width = 240,
            Items =
            {
                new MenuItem { Header = "Cut", InputGestureText = "Ctrl+X" },
                new MenuItem { Header = "Copy", InputGestureText = "Ctrl+C" },
                new MenuItem { Header = "Show grid", IsCheckable = true, IsChecked = true },
                new Separator(),
                new MenuItem { Header = "More", Items = { new MenuItem { Header = "Sub" } } },
                new MenuItem { Header = "Disabled", IsEnabled = false },
            },
        };
        var target = new Border { Height = 200, Width = 260, HorizontalAlignment = HorizontalAlignment.Left, ContextMenu = contextMenu, Background = System.Windows.Media.Brushes.Transparent };
        target.Child = Styled(new TextBlock { Text = "Right-click for a context menu.", Margin = new Thickness(0, 6, 0, 0) }, "CaptionTextBlockStyle");
        contextTarget = target;
        left.Children.Add(Section("Menu", menu, target));
        var toolbar = new ToolBar { Items = { new Button { Content = "Bold" }, new ToggleButton { Content = "Italic", IsChecked = true }, new Separator(), new Button { Content = "Share" }, new ComboBox { Width = 90, ItemsSource = new[] { "100 %", "150 %" }, SelectedIndex = 0 } } };
        left.Children.Add(Section("Tool bar", new ToolBarTray { IsLocked = true, ToolBars = { toolbar } }));
        left.Children.Add(Section("Status bar", new StatusBar { Items = { new StatusBarItem { Content = "Ready" }, new Separator(), new StatusBarItem { Content = "Ln 12, Col 4" } } }));

        var right = new StackPanel();
        right.Children.Add(Section("Tabs", new TabControl
        {
            Height = 110,
            Width = 400,
            HorizontalAlignment = HorizontalAlignment.Left,
            Items =
            {
                new TabItem { Header = "Home", Content = new TextBlock { Text = "Home content", Margin = new Thickness(8) } },
                new TabItem { Header = "Profile", IsSelected = true, Content = new TextBlock { Text = "Profile content", Margin = new Thickness(8) } },
                new TabItem { Header = "Disabled", IsEnabled = false },
            },
        }));
        right.Children.Add(Section(
            "Containers",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Expander { Header = "Expander", IsExpanded = true, Content = new TextBlock { Text = "Expanded content." }, Width = 205, VerticalAlignment = VerticalAlignment.Top },
                    new GroupBox { Header = "Group box", Width = 205, Margin = new Thickness(12, 0, 0, 0), Content = new Label { Content = "A label in a group." } },
                },
            }));
        var tipped = new Button { Content = "Has a tooltip", ToolTip = "A tooltip in the theme", HorizontalAlignment = HorizontalAlignment.Left };
        right.Children.Add(Section("Tooltips", tipped));
        return Columns(left, right);
    }

    private static UIElement TypeAndModern()
    {
        var left = new StackPanel();
        left.Children.Add(Section(
            "Type",
            Styled(new TextBlock { Text = "Display" }, "DisplayTextBlockStyle"),
            Styled(new TextBlock { Text = "Title large" }, "TitleLargeTextBlockStyle"),
            Styled(new TextBlock { Text = "Title" }, "TitleTextBlockStyle"),
            Styled(new TextBlock { Text = "Subtitle" }, "SubtitleTextBlockStyle"),
            Styled(new TextBlock { Text = "Body text: the quick brown fox jumps over the lazy dog.", TextWrapping = TextWrapping.Wrap }, "BodyTextBlockStyle"),
            Styled(new TextBlock { Text = "Body strong" }, "BodyStrongTextBlockStyle"),
            Styled(new TextBlock { Text = "Caption" }, "CaptionTextBlockStyle")));

        var right = new StackPanel();
        var segments = new SegmentedButton { HorizontalAlignment = HorizontalAlignment.Left };
        foreach (string text in new[] { "Day", "Week", "Month" })
        {
            segments.Items.Add(new Segment { Text = text });
        }

        segments.SelectedIndex = 1;
        var stepper = new Stepper { Width = 400, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        stepper.Steps.Add(new Step { Text = "Cart", Description = "3 items" });
        stepper.Steps.Add(new Step { Text = "Shipping", Description = "Address" });
        stepper.Steps.Add(new Step { Text = "Payment" });
        stepper.ActiveIndex = 1;
        var kpi = new KpiPanel
        {
            Title = "REVENUE", Value = "$284k", Caption = "Year to date", Trend = 12.8m, Visual = KpiVisual.Sparkline,
            SparklineValues = [12, 15, 13, 18, 17, 22, 21, 26], Width = 200, Height = 130, VerticalAlignment = VerticalAlignment.Top,
        };
        var gauge = new RadialGauge { Value = 72, Label = "Capacity", Tone = MeterTone.Success, Thickness = 9, Width = 104, Height = 104, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(Section(
            "Modern controls",
            Row(new ChipLabel { Text = "Primary", Tone = ChipTone.Primary }, new ChipLabel { Text = "Success", Tone = ChipTone.Success, ShowDot = true }, new ChipLabel { Text = "Danger", Tone = ChipTone.Danger }),
            Row(segments),
            stepper,
            Row(kpi, gauge),
            new MeterBar { Label = "Storage", Value = 42, Maximum = 120, Width = 400, HorizontalAlignment = HorizontalAlignment.Left }));
        left.Children.Add(Section("Chat", Chat()));
        return Columns(left, right);
    }

    private static ChatBox Chat()
    {
        var me = new ChatBoxUser("You");
        var anna = new ChatBoxUser("Anna Weber");
        var time = new DateTime(2026, 11, 18, 9, 12, 0);
        var chat = new ChatBox { User = me, Title = "Warehouse", Subtitle = "Anna and you", ShowDays = false, Width = 380, Height = 380, HorizontalAlignment = HorizontalAlignment.Left };
        chat.Tools.Add(new ChatBoxTool("Attach"));
        chat.Tools.Add(new ChatBoxTool("Copy") { Placement = ChatBoxToolPlacement.Message });
        chat.Suggestions.Add("Thanks!");
        chat.Messages.Add(new ChatBoxMessage(me, "Which beverages are running low?") { Time = time, Status = ChatBoxMessageStatus.Read });
        chat.Messages.Add(new ChatBoxMessage(anna, "Only **Outback Lager**, see the [stock list](stock).\n\n| Product | Stock |\n|---|--:|\n| Chang | 57 |\n| Outback Lager | 25 |") { Time = time.AddMinutes(2) });
        return chat;
    }
}
