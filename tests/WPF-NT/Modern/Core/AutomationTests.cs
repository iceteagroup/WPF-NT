// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>UI Automation peers of the modern controls: control types, names, patterns and the peer tree.</summary>
public sealed class AutomationTests : ModernTest
{
    /// <summary>The peer tree below a peer, one line per peer: type, name and the supported patterns.</summary>
    internal static string Dump(AutomationPeer peer, int depth = 0, int maxDepth = 4)
    {
        var sb = new StringBuilder();
        sb.Append(' ', depth * 2).Append(peer.GetAutomationControlType()).Append(" \"").Append(peer.GetName()).Append('"');
        foreach (PatternInterface pattern in Enum.GetValues<PatternInterface>())
        {
            if (peer.GetPattern(pattern) is not null)
            {
                sb.Append(' ').Append(pattern);
            }
        }

        sb.AppendLine();
        if (depth < maxDepth)
        {
            foreach (AutomationPeer child in peer.GetChildren() ?? new List<AutomationPeer>())
            {
                sb.Append(Dump(child, depth + 1, maxDepth));
            }
        }

        return sb.ToString();
    }

    private static AutomationPeer PeerOf(UIElement element) => UIElementAutomationPeer.CreatePeerForElement(element);

    /// <summary>
    /// Connects the peer tree of an element's window as a platform accessibility bridge does when a client first asks
    /// for the window (on Win32, WM_GETOBJECT gives the root peer its window handle): providers of peers
    /// (<c>ProviderFromPeer</c>, used by Grid.GetItem, Selection.GetSelection and SelectionItem.SelectionContainer)
    /// exist only for peers below such a root.
    /// </summary>
    private static void Connect(UIElement element)
    {
        AutomationPeer root = PeerOf(Window.GetWindow(element));
        typeof(AutomationPeer).GetProperty("Hwnd", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(root, (IntPtr)1);
        _ = Dump(root, 0, 12);
    }

    private static List<AutomationPeer> Children(AutomationPeer peer) => peer.GetChildren() ?? new List<AutomationPeer>();

    private static T Pattern<T>(AutomationPeer peer, PatternInterface pattern) where T : class
        => peer.GetPattern(pattern) as T ?? throw new InvalidOperationException($"{peer.GetAutomationControlType()} \"{peer.GetName()}\" has no {pattern} pattern.");

    [Test]
    public void StepperIsAListOfSelectableSteps()
    {
        var stepper = new Stepper { AllowStepClick = true, Linear = false, Width = 520 };
        stepper.Steps.Add(new Step { Text = "Cart", Description = "Review items" });
        stepper.Steps.Add(new Step { Text = "Shipping" });
        stepper.Steps.Add(new Step { Text = "Payment", Optional = true });
        stepper.ActiveIndex = 0;
        Host(stepper, 560, 160);
        Connect(stepper);
        AutomationPeer peer = PeerOf(stepper);
        Equal(AutomationControlType.List, peer.GetAutomationControlType());
        Equal("Stepper", peer.GetClassName());
        List<AutomationPeer> steps = Children(peer);
        Equal("Cart,Shipping,Payment", string.Join(",", steps.Select(s => s.GetName())));
        True(steps.All(s => s.GetAutomationControlType() == AutomationControlType.ListItem));
        Equal("Review items", steps[0].GetHelpText());
        Equal("pending, optional", steps[2].GetItemStatus());
        True(!steps[0].GetBoundingRectangle().IsEmpty, "part bounds on screen");

        var selection = Pattern<ISelectionProvider>(peer, PatternInterface.Selection);
        Equal(1, selection.GetSelection().Length);
        True(selection.GetSelection()[0] is not null, "selected provider");
        True(Pattern<ISelectionItemProvider>(steps[0], PatternInterface.SelectionItem).IsSelected);

        // Selecting a step through automation navigates to it.
        Pattern<ISelectionItemProvider>(steps[2], PatternInterface.SelectionItem).Select();
        DoEvents();
        Equal(2, stepper.ActiveIndex);
        List<AutomationPeer> again = Children(peer);
        True(ReferenceEquals(steps[2], again[2]), "part peers keep their identity");
        True(Pattern<ISelectionItemProvider>(again[2], PatternInterface.SelectionItem).IsSelected);
        CloseWindows();
    }

    [Test]
    public void SegmentedButtonAndChipsSelectAndToggle()
    {
        var segments = new SegmentedButton();
        foreach (string text in new[] { "Day", "Week", "Month" })
        {
            segments.Items.Add(new Segment { Text = text });
        }

        segments.SelectedIndex = 1;
        var chip = new ChipLabel { Text = "Urgent", Selectable = true, Closable = true };
        int closed = 0;
        chip.CloseClick += (s, e) => closed++;
        var panel = new StackPanel { Children = { segments, chip } };
        Host(panel, 400, 200);
        Connect(panel);

        AutomationPeer peer = PeerOf(segments);
        Equal(AutomationControlType.List, peer.GetAutomationControlType());
        List<AutomationPeer> options = Children(peer);
        Equal("Day,Week,Month", string.Join(",", options.Select(o => o.GetName())));
        True(options.All(o => o.GetAutomationControlType() == AutomationControlType.ListItem));
        var selection = Pattern<ISelectionProvider>(peer, PatternInterface.Selection);
        True(!selection.CanSelectMultiple);
        Equal(1, selection.GetSelection().Length);
        True(selection.GetSelection()[0] is not null, "selected provider");
        Pattern<ISelectionItemProvider>(options[2], PatternInterface.SelectionItem).Select();
        DoEvents();
        Equal(2, segments.SelectedIndex);
        Pattern<IInvokeProvider>(options[0], PatternInterface.Invoke).Invoke();
        DoEvents();
        Equal(0, segments.SelectedIndex);

        AutomationPeer chipPeer = PeerOf(chip);
        Equal(AutomationControlType.Button, chipPeer.GetAutomationControlType());
        Equal("Urgent", chipPeer.GetName());
        var toggle = Pattern<IToggleProvider>(chipPeer, PatternInterface.Toggle);
        Equal(ToggleState.Off, toggle.ToggleState);
        toggle.Toggle();
        True(chip.Selected);
        Equal(ToggleState.On, toggle.ToggleState);
        AutomationPeer close = Children(chipPeer).Single();
        Equal(AutomationControlType.Button, close.GetAutomationControlType());
        Equal("Close Urgent", close.GetName());
        Pattern<IInvokeProvider>(close, PatternInterface.Invoke).Invoke();
        Equal(1, closed);
        CloseWindows();
    }

    [Test]
    public void MetersGaugesAndKpisExposeValues()
    {
        var meter = new MeterBar { Label = "Storage", Value = 42, Maximum = 120 };
        var gauge = new RadialGauge { Label = "Load", Minimum = -10, Maximum = 90, Value = 30, Width = 120, Height = 120 };
        int clicks = 0;
        var kpi = new KpiPanel { Title = "Revenue", Value = "$1.2M", Caption = "This quarter", Clickable = true, Visual = KpiVisual.ProgressBar, ProgressValue = 60, Maximum = 80, Width = 240 };
        kpi.Click += (s, e) => clicks++;
        Host(new StackPanel { Children = { meter, gauge, kpi } }, 320, 420);

        AutomationPeer m = PeerOf(meter);
        Equal(AutomationControlType.ProgressBar, m.GetAutomationControlType());
        Equal("Storage", m.GetName());
        var range = Pattern<IRangeValueProvider>(m, PatternInterface.RangeValue);
        Equal(42.0, range.Value);
        Equal(120.0, range.Maximum);
        True(range.IsReadOnly);
        Equal("42 / 120", m.GetItemStatus());

        var g = Pattern<IRangeValueProvider>(PeerOf(gauge), PatternInterface.RangeValue);
        Equal(-10.0, g.Minimum);
        Equal(30.0, g.Value);

        AutomationPeer k = PeerOf(kpi);
        Equal(AutomationControlType.Button, k.GetAutomationControlType());
        True(k.GetName().StartsWith("Revenue", StringComparison.Ordinal), k.GetName());
        Equal("$1.2M", Pattern<IValueProvider>(k, PatternInterface.Value).Value);
        Equal(60.0, Pattern<IRangeValueProvider>(k, PatternInterface.RangeValue).Value);
        Pattern<IInvokeProvider>(k, PatternInterface.Invoke).Invoke();
        Equal(1, clicks);
        CloseWindows();
    }

    [Test]
    public void OrgChartIsATreeThatExpandsAndCollapses()
    {
        OrgChart chart = Planning.OrgChartTests.CreateChart();
        chart.Width = 700;
        chart.Height = 420;
        Host(chart, 720, 440);
        AutomationPeer peer = PeerOf(chart);
        Equal(AutomationControlType.Tree, peer.GetAutomationControlType());
        AutomationPeer root = Children(peer).Single();
        Equal(AutomationControlType.TreeItem, root.GetAutomationControlType());
        Equal("Maya Chen", root.GetName());
        Equal("CEO", root.GetHelpText());
        Equal("Eli Morgan,Noah Patel", string.Join(",", Children(root).Select(c => c.GetName())));
        AutomationPeer product = Children(root)[0];
        var expand = Pattern<IExpandCollapseProvider>(product, PatternInterface.ExpandCollapse);
        Equal(ExpandCollapseState.Expanded, expand.ExpandCollapseState);
        expand.Collapse();
        DoEvents();
        True(!chart.IsExpanded(chart.Nodes.First(n => n.Id == "product")));
        Equal(ExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        Equal(0, Children(Children(Children(peer).Single())[0]).Count);
        // A leaf has no ExpandCollapse pattern; nodes are invoked (NodeClick).
        True(Children(root)[1].GetPattern(PatternInterface.ExpandCollapse) is null);
        string clicked = null;
        chart.NodeClick += (s, e) => clicked = e.Node.Text;
        Pattern<IInvokeProvider>(Children(root)[1], PatternInterface.Invoke).Invoke();
        Equal("Noah Patel", clicked);
        CloseWindows();
    }

    [Test]
    public void CommandPaletteListsSearchBoxAndResults()
    {
        var editor = new TextBox { Width = 200, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        Host(new Grid { Children = { editor } }, 760, 520);
        using CommandPalette palette = CommandPaletteTests.Create();
        PaletteCommand executed = null;
        palette.CommandExecuted += (s, e) => executed = e.Command;
        palette.Show();
        DoEvents();
        AutomationPeer peer = PeerOf(palette.PopupControl);
        Equal(AutomationControlType.List, peer.GetAutomationControlType());
        List<AutomationPeer> children = Children(peer);
        Equal(AutomationControlType.Edit, children[0].GetAutomationControlType());
        Equal("New project,Open recent,Archive project,Invite member,Toggle dark mode", string.Join(",", children.Skip(1).Take(5).Select(c => c.GetName())));
        Equal("Ctrl+N", children[1].GetAcceleratorKey());
        True(!children[3].IsEnabled(), "disabled command");
        Equal(AutomationControlType.Button, children[^1].GetAutomationControlType());
        Equal(1, Pattern<ISelectionProvider>(peer, PatternInterface.Selection).GetSelection().Length);
        Pattern<IInvokeProvider>(children[4], PatternInterface.Invoke).Invoke();
        DoEvents();
        Equal("Invite member", executed?.Text);
        True(!palette.IsOpen);
        CloseWindows();
    }

    [Test]
    public void GridColumnsUnderTheDataGridGridPattern()
    {
        DataGrid grid = DataGridViewColumnsTests.Gallery(dark: false);
        Host(grid, 1280, 520);
        DoEvents(100);
        Connect(grid);
        AutomationPeer peer = PeerOf(grid);
        var table = Pattern<IGridProvider>(peer, PatternInterface.Grid);
        Equal(4, table.RowCount);
        Equal(6, table.ColumnCount);

        True(table.GetItem(1, 4) is not null);
        List<AutomationPeer> rows = Children(peer).Where(p => p.GetAutomationControlType() == AutomationControlType.DataItem).ToList();
        Equal(4, rows.Count);

        // Row → cell (GridItem: row and column) → the painted cell content.
        AutomationPeer Content(int row, int column)
        {
            AutomationPeer cell = Children(rows[row]).Single(c => c.GetPattern(PatternInterface.GridItem) is IGridItemProvider item && item.Column == column);
            Equal(row, ((IGridItemProvider)cell.GetPattern(PatternInterface.GridItem)).Row);
            return Children(cell).Single(c => c is ModernAutomationPeer);
        }

        AutomationPeer subtitle = Content(0, 0);
        Equal(AutomationControlType.Text, subtitle.GetAutomationControlType());
        Equal("Acme Corporation", subtitle.GetName());
        Equal("Enterprise · New York", subtitle.GetHelpText());
        Equal(AutomationControlType.Image, Content(0, 1).GetAutomationControlType());
        Equal("Maya Chen", Content(0, 1).GetName());

        AutomationPeer meter = Content(1, 4);
        Equal(AutomationControlType.ProgressBar, meter.GetAutomationControlType());
        Equal(48.0, Pattern<IRangeValueProvider>(meter, PatternInterface.RangeValue).Value);

        AutomationPeer actions = Content(0, 5);
        Equal(AutomationControlType.Group, actions.GetAutomationControlType());
        List<AutomationPeer> buttons = Children(actions);
        Equal("open,edit,archive", string.Join(",", buttons.Select(b => b.GetAutomationId())));
        string clicked = null;
        ((DataGridViewActionsColumn)grid.Columns[5]).ActionClick += (s, e) => clicked = e.Action.Name;
        Pattern<IInvokeProvider>(buttons[1], PatternInterface.Invoke).Invoke();
        Equal("edit", clicked);
        CloseWindows();
    }

    [Test]
    public void HeatmapIsAGridOfDays()
    {
        var calendar = new HeatmapCalendar { StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 3, 31), Width = 600, Height = 160 };
        Host(calendar, 640, 200);
        Connect(calendar);
        AutomationPeer peer = PeerOf(calendar);
        Equal(AutomationControlType.Calendar, peer.GetAutomationControlType());
        var grid = Pattern<IGridProvider>(peer, PatternInterface.Grid);
        Equal(7, grid.RowCount);
        True(grid.ColumnCount >= 13);
        Equal(90, Children(peer).Count);
        AutomationPeer first = Children(peer)[0];
        Equal(AutomationControlType.DataItem, first.GetAutomationControlType());
        var item = Pattern<IGridItemProvider>(first, PatternInterface.GridItem);
        // 2026-01-01 is a Thursday: row 4 of the first week (Sunday-first) or 3 (Monday-first).
        True(item.Column == 0 && item.Row is 3 or 4, $"{item.Row},{item.Column}");
        True(grid.GetItem(item.Row, item.Column) is not null);
        DateTime? clicked = null;
        calendar.CellClick += (s, e) => clicked = e.Date;
        Pattern<IInvokeProvider>(Children(peer)[10], PatternInterface.Invoke).Invoke();
        Equal(new DateTime(2026, 1, 11), clicked);
        CloseWindows();
    }

    [Test]
    public void ScrollingWorkflowListsHaveTheScrollPattern()
    {
        var timeline = new ActivityTimeline { Height = 200, Width = 360 };
        for (int i = 0; i < 30; i++)
        {
            timeline.Items.Add(new TimelineItem { Title = "Event " + i, Description = "Details", Time = new DateTime(2026, 1, 1).AddHours(i) });
        }

        Host(timeline, 400, 240);
        AutomationPeer peer = PeerOf(timeline);
        Equal(AutomationControlType.List, peer.GetAutomationControlType());
        var scroll = Pattern<IScrollProvider>(peer, PatternInterface.Scroll);
        True(scroll.VerticallyScrollable);
        Equal(0.0, scroll.VerticalScrollPercent);
        List<AutomationPeer> items = Children(peer);
        Equal("Event 0", items[0].GetName());
        True(!items[0].IsOffscreen() && items[29].IsOffscreen(), "items below the viewport are off screen");
        scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, 100);
        DoEvents();
        Equal(100.0, scroll.VerticalScrollPercent);
        True(!Children(peer)[29].IsOffscreen());
        CloseWindows();
    }

    [Test]
    public void EveryModernControlHasAPeer()
    {
        Type[] elements = typeof(KpiPanel).Assembly.GetExportedTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(FrameworkElement).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .ToArray();

        // Layout panels (AutoLayout) have no peer, as WPF's panels: their children are the parent's in the UIA tree.
        foreach (Type panel in elements.Where(t => typeof(Panel).IsAssignableFrom(t)))
        {
            True(PeerOf((FrameworkElement)Activator.CreateInstance(panel)) is null, panel.Name + " has no peer");
        }

        // Elements only to bind their properties, never shown themselves: state triggers, flyouts (their presenters, a
        // popup's card or a menu, are what is shown) and menu flyout items.
        Type[] nonVisual = { typeof(System.Windows.Controls.Modern.StateTriggerBase), typeof(System.Windows.Controls.Modern.FlyoutBase), typeof(System.Windows.Controls.Modern.MenuFlyoutItemBase) };
        Type[] controls = elements.Where(t => !typeof(Panel).IsAssignableFrom(t) && !nonVisual.Any(n => n.IsAssignableFrom(t))).ToArray();
        True(controls.Length > 25, controls.Length.ToString());
        foreach (Type type in controls)
        {
            var element = (FrameworkElement)Activator.CreateInstance(type);
            AutomationPeer peer = PeerOf(element);
            True(peer is ModernAutomationPeer, type.Name + ": " + peer?.GetType().Name);
            True(peer.GetAutomationControlType() != AutomationControlType.Custom, type.Name);
        }
    }
}
