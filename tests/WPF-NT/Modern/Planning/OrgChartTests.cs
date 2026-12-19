// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;

namespace WpfNt.Modern.Tests.Planning;

/// <summary>OrgChart: model rules, expand/collapse, keyboard, drag reparenting, pan and zoom, snapshots.</summary>
public sealed class OrgChartTests : ModernTest
{
    internal const int VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_ADD = 0x6B, VK_SUBTRACT = 0x6D, VK_TAB = 0x09, VK_CONTROL = 0xA2;

    /// <summary>The gallery hierarchy.</summary>
    internal static OrgChart CreateChart()
    {
        OrgChart chart = new();
        chart.Nodes.Add(new OrgNode { Id = "ceo", Text = "Maya Chen", SubText = "CEO" });
        chart.Nodes.Add(new OrgNode { Id = "product", ParentId = "ceo", Text = "Eli Morgan", SubText = "Product", Tone = MeterTone.Success });
        chart.Nodes.Add(new OrgNode { Id = "sales", ParentId = "ceo", Text = "Noah Patel", SubText = "Sales", Tone = MeterTone.Warning });
        chart.Nodes.Add(new OrgNode { Id = "design", ParentId = "product", Text = "Ava Brooks", SubText = "Design", Tone = MeterTone.Danger });
        return chart;
    }

    private static Point Center(OrgChart chart, Rect r) => PointIn(chart, new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2)));

    [Test]
    public void Defaults_AndValidation()
    {
        var chart = new OrgChart();
        Equal(OrgChartLayout.TopDown, chart.ChartLayout);
        Equal(-1, chart.CollapseBelow);
        Equal(false, chart.AllowDragReparent);
        Equal<Type>(null, chart.NodeTemplate);
        Throws<ArgumentException>(() => chart.CollapseBelow = -2);
        Throws<ArgumentException>(() => chart.ChartLayout = (OrgChartLayout)7);
        Throws<ArgumentException>(() => chart.NodeTemplate = typeof(Button));
        chart.Nodes.Add(new OrgNode { Id = "a" });
        Throws<ArgumentException>(() => chart.Nodes.Add(new OrgNode { Id = "a" }));
        chart.Nodes.Add(new OrgNode { Id = "b", ParentId = "a" });
        Throws<ArgumentException>(() => chart.Nodes[0].ParentId = "b");
        Throws<InvalidOperationException>(() => chart.Nodes[0].Id = "c");

        // Children may precede their parents; unknown parents display as roots.
        chart.Nodes.Add(new OrgNode { Id = "d", ParentId = "later" });
        True(chart.IsExpanded(chart.Nodes[2]));
    }

    [Test]
    public void ExpandCollapse_ClickAndKeyboard()
    {
        OrgChart chart = CreateChart();
        HeadlessWindow window = Host(chart, 800, 500);
        OrgNode product = chart.Nodes[1], design = chart.Nodes[3];
        List<string> log = new();
        chart.NodeClick += (s, e) => log.Add("click " + e.Node.Text);
        chart.ExpandChanged += (s, e) => log.Add($"expand {e.Node.Text} {e.Expanded}");
        True(!chart.GetNodeBounds(design).IsEmpty);
        Point expand = Center(chart, chart.GetExpandBounds(product));
        window.Click(expand.X, expand.Y);
        DoEvents();
        True(chart.GetNodeBounds(design).IsEmpty);
        True(!chart.IsExpanded(product));

        Point node = Center(chart, chart.GetNodeBounds(product));
        window.Click(node.X, node.Y);
        DoEvents();
        True(chart.IsKeyboardFocused);
        window.Key(VK_ADD);
        True(chart.IsExpanded(product));
        window.Key(VK_DOWN);
        window.Key(VK_RETURN);
        DoEvents();
        Equal("expand Eli Morgan False|click Eli Morgan|expand Eli Morgan True|click Ava Brooks", string.Join("|", log));

        chart.CollapseBelow = 1;
        True(!chart.IsExpanded(product));
        True(chart.IsExpanded(chart.Nodes[0]));
        DoEvents(); // WPF NT: closing a window with a pending measure fails fast in Window.GetWindowMinMax.
    }

    [Test]
    public void DragReparent_MovesNode_AndCancelRejects()
    {
        OrgChart chart = CreateChart();
        chart.AllowDragReparent = true;
        HeadlessWindow window = Host(chart, 800, 500);
        OrgNode design = chart.Nodes[3], sales = chart.Nodes[2];
        int moved = 0;
        chart.NodeMoved += (s, e) => moved++;
        Point from = Center(chart, chart.GetNodeBounds(design)), to = Center(chart, chart.GetNodeBounds(sales));
        window.MouseMove(from.X, from.Y);
        window.MouseDown(from.X, from.Y);
        window.MouseMove(from.X + 20, from.Y - 10);
        window.MouseMove(to.X, to.Y);
        DoEvents();
        SchedulerViewTests.SnapshotFresh(window, chart, "OrgChart.dragging");
        window.MouseUp(to.X, to.Y);
        DoEvents();
        Equal("sales", design.ParentId);
        Equal(1, moved);

        // A node cannot move under its own descendant; Cancel rejects.
        True(!chart.MoveNode(chart.Nodes[0], chart.Nodes[1]));
        chart.NodeMoving += (s, e) => e.Cancel = true;
        True(!chart.MoveNode(design, chart.Nodes[1]));
        Equal("sales", design.ParentId);

        // Without AllowDragReparent a drag is a click.
        chart.AllowDragReparent = false;
        from = Center(chart, chart.GetNodeBounds(design));
        to = Center(chart, chart.GetNodeBounds(chart.Nodes[1]));
        window.Drag(from.X, from.Y, to.X, to.Y);
        DoEvents();
        Equal("sales", design.ParentId);
    }

    [Test]
    public void PanAndZoom()
    {
        OrgChart chart = new();
        for (int i = 0; i < 21; i++)
        {
            chart.Nodes.Add(new OrgNode { Id = "n" + i, ParentId = i == 0 ? "" : "n" + ((i - 1) / 4), Text = "Person " + i, SubText = "Team " + (i % 7) });
        }

        HeadlessWindow window = Host(chart, 700, 400);
        Rect root = chart.GetNodeBounds(chart.Nodes[0]);

        // Drag the background to pan.
        window.Drag(600, 370, 300, 300);
        DoEvents();
        Rect panned = chart.GetNodeBounds(chart.Nodes[0]);
        True(panned.X < root.X, $"panned {panned} from {root}");

        InputState.SetKey(VK_CONTROL, true);
        try
        {
            for (int i = 0; i < 4; i++)
            {
                window.Wheel(350, 200, -1);
            }
        }
        finally
        {
            InputState.SetKey(VK_CONTROL, false);
        }

        DoEvents();
        True(chart.ZoomFactor < 1, "zoomed out");
        True(chart.GetNodeBounds(chart.Nodes[0]).Width < root.Width);
        SchedulerViewTests.SnapshotFresh(window, chart, "OrgChart.zoomed");
    }

    [Test]
    public void LargeHierarchy_RendersFast()
    {
        OrgChart chart = new();
        for (int i = 0; i < 1500; i++)
        {
            chart.Nodes.Add(new OrgNode { Id = "n" + i, ParentId = i == 0 ? "" : "n" + ((i - 1) / 5), Text = "Person " + i, SubText = "Team " + (i % 9), Tone = (MeterTone)(i % 5) });
        }

        var watch = Stopwatch.StartNew();
        HeadlessWindow window = Host(chart, 900, 600);
        long first = watch.ElapsedMilliseconds;
        watch.Restart();
        for (int i = 0; i < 10; i++)
        {
            window.Wheel(400, 300, -3);
            DoEvents();
        }

        long scroll = watch.ElapsedMilliseconds;
        True(first < Budget(8000), $"first render {first}ms");
        True(scroll < Budget(8000), $"10 scrolls {scroll}ms");
    }

    [Test]
    public void Snapshots()
    {
        SnapshotThemes("Planning", "OrgChart", 720, 420, () => CreateChart(), interact: SchedulerViewTests.Settle);
        SnapshotThemes("Planning", "OrgChart.LeftRight", 720, 420, () =>
        {
            OrgChart chart = CreateChart();
            chart.ChartLayout = OrgChartLayout.LeftRight;
            return chart;
        }, interact: SchedulerViewTests.Settle);
    }
}
