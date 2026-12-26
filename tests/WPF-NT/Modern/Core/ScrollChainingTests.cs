// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;
using WpfNt.Platform.Mobile;
using WpfNt.Platform.Windowing;
using WpfNt.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Scroll chaining (<see cref="ScrollChaining"/>, docs/WASM.md "Touch and the soft keyboard"): the wheel, a finger's
/// pan on the touch-first backends (<see cref="TouchScrollTarget"/>, shared by Android, iOS and the browser) and WPF's
/// touch manipulation of a scroll viewer pass what the scrollable element under the pointer cannot use to the one
/// around it: nested scroll viewers, a list box (item scrolling) in a page, a horizontal list in a vertical page, a
/// DataGrid in a page, a text box, a modern control with its own scrolling; the AppContext switches restore WPF's
/// behaviour. Touch follows the platform's policy (<see cref="ISystemSettings.TouchScrollChaining"/>): latched (the
/// headless platform's default, as the browsers and iOS) or handed over at the edge (Android, Windows touch screens).
/// </summary>
public sealed class ScrollChainingTests : GridTest
{
    // A page (a vertical scroll viewer, 300 high) with 100 of space, the inner element, then 600 of space.
    private static ScrollViewer Page(FrameworkElement inner)
    {
        var panel = new StackPanel();
        panel.Children.Add(new Border { Height = 100 });
        panel.Children.Add(inner);
        panel.Children.Add(new Border { Height = 600 });
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private static ScrollViewer Tall(double height, double contentHeight)
    {
        var rows = new StackPanel();
        for (int i = 0; i < contentHeight / 20; i++)
        {
            rows.Children.Add(new TextBlock { Text = $"Row {i}", Height = 20 });
        }

        return new ScrollViewer { Height = height, Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static ListBox List(int count, bool horizontal = false)
    {
        var list = new ListBox { Height = horizontal ? 60 : 120 };
        if (horizontal)
        {
            list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)) { });
            list.ItemsPanel.VisualTree.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        }

        for (int i = 0; i < count; i++)
        {
            list.Items.Add(new TextBlock { Text = $"Item {i}", Width = horizontal ? 80 : double.NaN });
        }

        return list;
    }

    private static void WheelAt(HeadlessWindow window, FrameworkElement element, double notches)
    {
        Point p = CenterOf(element);
        window.Wheel(p.X, p.Y, notches);
        DoEvents();
    }

    // The touch-first backends' pan (as Android, iOS and the browser run it): found at the element's center, moved by
    // steps of a finger (logical units; a finger moving up scrolls the content down), lifted.
    private static TouchScrollTarget Pan(FrameworkElement at, double dx, double dy, int steps = 10, bool lift = true)
    {
        var root = (Visual)PresentationSource.FromVisual(at).RootVisual;
        TouchScrollTarget target = TouchScrollTarget.Find(root, CenterOf(at), 1, null);
        True(target is not null, "a scrollable area under the finger");
        target.Begin(-dx / steps, -dy / steps);
        for (int i = 0; i < steps; i++)
        {
            target.ScrollBy(-dx / steps, -dy / steps);
            DoEvents();
        }

        if (lift)
        {
            target.End();
        }

        return target;
    }

    // A fling as the touch-first backends step it (TouchFling, one step per 16 ms frame) after a pan was lifted: the
    // finger's release velocity (logical units per millisecond; negative: up), until it rests or nothing moves.
    private static double Fling(TouchScrollTarget target, double vx, double vy)
    {
        var fling = new TouchFling(vx, vy, target.Deceleration, 0);
        for (double t = 16; ; t += 16)
        {
            bool moving = fling.Step(t, out double dx, out double dy);
            bool moved = (dx == 0 && dy == 0) || target.ScrollBy(-dx, -dy);
            DoEvents();
            if (!moving || !moved)
            {
                return fling.TotalDistance;
            }
        }
    }

    // Runs a test with the platform's touch policy set (as Android's or Windows' settings supply it).
    private static void WithPlatformPolicy(TouchScrollChainingPolicy policy, Action test)
    {
        Platform.HeadlessSettings.SetTouchScrollChaining(policy);
        try
        {
            Equal(policy, ScrollChaining.TouchPolicy);
            test();
        }
        finally
        {
            Platform.HeadlessSettings.SetTouchScrollChaining(TouchScrollChainingPolicy.Latch);
        }
    }

    [Test]
    public void Wheel_NestedScrollViewers_InnerFirst_ThenTheOuterAtTheInnerEnd_AndTheWheelTransaction()
    {
        ScrollChaining.ResetWheelTransaction();
        ScrollViewer inner = Tall(100, 200);
        ScrollViewer page = Page(inner);
        HeadlessWindow window = Host(page, 300, 300);

        WheelAt(window, inner, -1);
        True(inner.VerticalOffset > 0 && page.VerticalOffset == 0, $"the inner viewer scrolls first ({inner.VerticalOffset}, page {page.VerticalOffset})");
        for (int i = 0; i < 6 && inner.VerticalOffset < inner.ScrollableHeight; i++)
        {
            WheelAt(window, inner, -1);
        }

        Near(inner.ScrollableHeight, inner.VerticalOffset, 0.01);
        True(page.VerticalOffset == 0, "the notch that reached the inner end did not scroll the page");
        WheelAt(window, inner, -1);
        True(page.VerticalOffset > 0, $"at the inner end, a notch scrolls the page ({page.VerticalOffset})");

        // The page keeps the wheel while it turns (the list it scrolls under the pointer does not take it over), in
        // both directions while the page can scroll that way.
        double pageAt = page.VerticalOffset;
        WheelAt(window, inner, 1);
        True(page.VerticalOffset < pageAt && Math.Abs(inner.VerticalOffset - inner.ScrollableHeight) < 0.01,
            $"the wheel transaction: the page scrolls back ({pageAt} -> {page.VerticalOffset}), the inner viewer stays ({inner.VerticalOffset})");

        // After the transaction, the viewer under the pointer scrolls again.
        ScrollChaining.ResetWheelTransaction();
        pageAt = page.VerticalOffset;
        WheelAt(window, inner, 1);
        True(inner.VerticalOffset < inner.ScrollableHeight && page.VerticalOffset == pageAt, $"after the transaction the inner viewer scrolls ({inner.VerticalOffset})");
    }

    [Test]
    public void Wheel_ListBoxInAPage_ItemScrollingToItsEnd_ThenThePage()
    {
        ScrollChaining.ResetWheelTransaction();
        ListBox list = List(20);
        ScrollViewer page = Page(list);
        HeadlessWindow window = Host(page, 300, 300);
        ScrollViewer listViewer = Find<ScrollViewer>(list);
        True(listViewer.CanContentScroll && listViewer.ScrollableHeight > 0, "item scrolling");
        for (int i = 0; i < 20 && listViewer.VerticalOffset < listViewer.ScrollableHeight; i++)
        {
            WheelAt(window, list, -1);
            True(page.VerticalOffset == 0, $"the page stays while the list scrolls ({i}: list {listViewer.VerticalOffset} of {listViewer.ScrollableHeight})");
        }

        Near(listViewer.ScrollableHeight, listViewer.VerticalOffset, 0.01);
        WheelAt(window, list, -1);
        True(page.VerticalOffset > 0, $"at the list's end the page scrolls ({page.VerticalOffset})");
    }

    [Test]
    public void Wheel_HorizontalListInAVerticalPage_ScrollsThePage()
    {
        ScrollChaining.ResetWheelTransaction();
        ListBox list = List(30, horizontal: true);
        ScrollViewer page = Page(list);
        HeadlessWindow window = Host(page, 300, 300);
        ScrollViewer listViewer = Find<ScrollViewer>(list);
        True(listViewer.ScrollableWidth > 0 && listViewer.ScrollableHeight == 0, "a horizontal list");
        WheelAt(window, list, -1);
        True(page.VerticalOffset > 0 && listViewer.HorizontalOffset == 0, $"the wheel over a horizontal list scrolls the page ({page.VerticalOffset})");
    }

    [Test]
    public void Wheel_DataGridInAPage_ThenThePage()
    {
        ScrollChaining.ResetWheelTransaction();
        var grid = new DataGrid { Height = 150, AutoGenerateColumns = true, ItemsSource = Enumerable.Range(0, 30).Select(i => new { Name = "Row " + i, Value = i }).ToList() };
        ScrollViewer page = Page(grid);
        HeadlessWindow window = HostGrid(page, 300, 300);
        ScrollViewer gridViewer = Find<ScrollViewer>(grid);
        True(gridViewer.ScrollableHeight > 0, "the grid scrolls");
        WheelAt(window, grid, -1);
        True(gridViewer.VerticalOffset > 0 && page.VerticalOffset == 0, "the grid scrolls first");
        for (int i = 0; i < 30 && gridViewer.VerticalOffset < gridViewer.ScrollableHeight; i++)
        {
            WheelAt(window, grid, -1);
        }

        True(page.VerticalOffset == 0, "the page stays until the grid's end");
        WheelAt(window, grid, -1);
        True(page.VerticalOffset > 0, $"at the grid's end the page scrolls ({page.VerticalOffset})");
    }

    [Test]
    public void Wheel_ModernControlAtItsEnd_ScrollsThePage()
    {
        ScrollChaining.ResetWheelTransaction();
        var timeline = new ActivityTimeline { HasMoreItems = false, Height = 150 };
        for (int i = 0; i < 30; i++)
        {
            timeline.Items.Add(new TimelineItem(new DateTime(2026, 1, 1).AddMinutes(i * 7), "Event " + i));
        }

        ScrollViewer page = Page(timeline);
        HeadlessWindow window = Host(page, 300, 300);
        True(timeline.ScrollBarVisible, "the timeline scrolls");
        WheelAt(window, timeline, -1);
        True(timeline.ScrollValue > 0 && page.VerticalOffset == 0, "the timeline scrolls first");
        for (int i = 0; i < 60 && timeline.ScrollValue < timeline.MaxScroll - 0.01; i++)
        {
            WheelAt(window, timeline, -1);
        }

        True(page.VerticalOffset == 0, "the page stays until the timeline's end");
        WheelAt(window, timeline, -1);
        True(page.VerticalOffset > 0, $"at the timeline's end the page scrolls ({page.VerticalOffset})");

        // A finger pans it too (a chained element of the touch-first backends).
        ScrollChaining.ResetWheelTransaction();
        page.ScrollToVerticalOffset(0);
        DoEvents();
        double before = timeline.ScrollValue;
        Pan(timeline, 0, 60);
        True(timeline.ScrollValue < before - 30 && page.VerticalOffset == 0, $"a finger pans the timeline ({before} -> {timeline.ScrollValue})");
    }

    [Test]
    public void Wheel_SwitchOff_RestoresWpf_TheInnerViewerKeepsTheWheel()
    {
        ScrollChaining.ResetWheelTransaction();
        ScrollViewer inner = Tall(100, 200);
        ScrollViewer page = Page(inner);
        HeadlessWindow window = Host(page, 300, 300);
        inner.ScrollToBottom();
        DoEvents();
        AppContext.SetSwitch(ScrollChaining.WheelSwitchName, false);
        try
        {
            True(!ScrollChaining.IsWheelChainingEnabled);
            WheelAt(window, inner, -1);
            True(page.VerticalOffset == 0, "WPF: the inner viewer at its end marks the wheel handled, the page does not scroll");
        }
        finally
        {
            AppContext.SetSwitch(ScrollChaining.WheelSwitchName, true);
        }

        WheelAt(window, inner, -1);
        True(page.VerticalOffset > 0, "with chaining the page scrolls");
    }

    [Test]
    public void Touch_NestedViewers_LatchedToTheInner_ThenTheNextPanScrollsThePage()
    {
        ScrollViewer inner = Tall(100, 200);
        ScrollViewer page = Page(inner);
        Host(page, 300, 300);

        // PanningMode None (WPF's default) still pans on a touch-first device.
        Equal(PanningMode.None, inner.PanningMode);
        Pan(inner, 0, -60);
        Near(60, inner.VerticalOffset, 1);
        True(page.VerticalOffset == 0, "the inner viewer pans, not the page");

        // One pan past the inner end: the inner viewer goes to its end, the page does not move (latched).
        Pan(inner, 0, -150);
        Near(inner.ScrollableHeight, inner.VerticalOffset, 0.01);
        True(page.VerticalOffset == 0, $"latched: the same pan does not move the page ({page.VerticalOffset})");

        // The next pan in that direction scrolls the page; one back scrolls the inner viewer again.
        Pan(inner, 0, -50);
        Near(50, page.VerticalOffset, 1);
        Near(inner.ScrollableHeight, inner.VerticalOffset, 0.01);
        Pan(inner, 0, 30);
        Near(inner.ScrollableHeight - 30, inner.VerticalOffset, 1);
        Near(50, page.VerticalOffset, 1);

        // A fling (moves after the lift) continues in what the pan was latched to, and stops at its end.
        TouchScrollTarget target = Pan(inner, 0, 10, steps: 1);
        for (int i = 0; i < 20; i++)
        {
            target.ScrollBy(0, -20);
        }

        DoEvents();
        Near(0, inner.VerticalOffset, 0.01);
        Near(50, page.VerticalOffset, 1);
        True(!target.ScrollBy(0, -20), "a fling at the end reports that nothing moved (it stops)");
    }

    [Test]
    public void Touch_HorizontalListInAVerticalPage_VerticalPansGoToThePage()
    {
        ListBox list = List(30, horizontal: true);
        ScrollViewer page = Page(list);
        Host(page, 300, 300);
        ScrollViewer listViewer = Find<ScrollViewer>(list);
        Pan(list, 3, -80);
        Near(80, page.VerticalOffset, 1);
        True(listViewer.HorizontalOffset == 0, $"a vertical pan on a horizontal list moves the page only (rails; list {listViewer.HorizontalOffset})");
        Pan(list, -100, 4);
        True(listViewer.HorizontalOffset > 0, $"a horizontal pan moves the list ({listViewer.HorizontalOffset} items)");
        Near(80, page.VerticalOffset, 1);
    }

    [Test]
    public void Touch_ListBoxAndDataGrid_ItemScrolling_ThenThePage()
    {
        ListBox list = List(40);
        var grid = new DataGrid { Height = 150, AutoGenerateColumns = true, ItemsSource = Enumerable.Range(0, 40).Select(i => new { Name = "Row " + i, Value = i }).ToList() };
        var both = new StackPanel { Children = { list, new Border { Height = 20 }, grid } };
        ScrollViewer page = Page(both);
        HostGrid(page, 300, 400);
        ScrollViewer listViewer = Find<ScrollViewer>(list);
        ScrollViewer gridViewer = Find<ScrollViewer>(grid);
        Pan(list, 0, -60);
        True(listViewer.VerticalOffset > 0 && page.VerticalOffset == 0, $"the list pans by items ({listViewer.VerticalOffset}), not the page");
        Pan(list, 0, -5000, steps: 50);
        Near(listViewer.ScrollableHeight, listViewer.VerticalOffset, 0.5);
        True(page.VerticalOffset == 0, "latched to the list");
        Pan(list, 0, -40);
        True(page.VerticalOffset > 30, $"the next pan at the list's end scrolls the page ({page.VerticalOffset})");

        page.ScrollToVerticalOffset(0);
        DoEvents();
        Pan(grid, 0, -100);
        True(gridViewer.VerticalOffset > 0 && page.VerticalOffset == 0, $"the grid pans ({gridViewer.VerticalOffset}), not the page");
    }

    [Test]
    public void Touch_TextBoxes_Pan_ASingleLineBoxPassesVerticalPansOn()
    {
        var notes = new TextBox { Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        notes.Text = string.Join("\n", Enumerable.Range(0, 40).Select(i => "Line " + i));
        var name = new TextBox { Width = 200, Text = "A single line" };
        ScrollViewer page = Page(new StackPanel { Children = { notes, name } });
        Host(page, 300, 300);
        ScrollViewer notesViewer = Find<ScrollViewer>(notes);
        Pan(notes, 0, -50);
        True(notesViewer.VerticalOffset > 40 && page.VerticalOffset == 0, $"a pan in a multi-line text box scrolls its text ({notesViewer.VerticalOffset})");
        Pan(name, 0, -50);
        Near(50, page.VerticalOffset, 1);
    }

    [Test]
    public void Wheel_TextBoxes_ScrollATouchpadsShareOfANotch()
    {
        string text = string.Join("\n", Enumerable.Range(0, 80).Select(i => "Line " + i));
        var plain = new TextBox { Height = 100, AcceptsReturn = true, Text = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var rich = new RichTextBox { Height = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        rich.AppendText(text);
        HeadlessWindow window = Host(new StackPanel { Children = { plain, rich } }, 300, 300);
        foreach (System.Windows.Controls.Primitives.TextBoxBase box in new System.Windows.Controls.Primitives.TextBoxBase[] { plain, rich })
        {
            WheelAt(window, box, -1);
            Near(48, box.VerticalOffset, 0.01);

            // Ten steps of a tenth of a notch are a notch, down and back up.
            for (int i = 0; i < 10; i++)
            {
                WheelAt(window, box, -0.1);
            }

            Near(96, box.VerticalOffset, 1);
            for (int i = 0; i < 10; i++)
            {
                WheelAt(window, box, 0.1);
            }

            Near(48, box.VerticalOffset, 1);
            WheelAt(window, box, 1);
            Near(0, box.VerticalOffset, 1);
        }
    }

    [Test]
    public void Touch_PanningModeSetByTheApplication_IsHonoured()
    {
        ScrollViewer inner = Tall(100, 200);
        inner.PanningMode = PanningMode.None;
        ScrollViewer page = Page(inner);
        Host(page, 300, 300);
        Pan(inner, 0, -40);
        True(inner.VerticalOffset == 0, "the application's PanningMode None: the viewer does not pan");
        Near(40, page.VerticalOffset, 1);

        ScrollChaining.GetTouchAxes(page, out bool horizontal, out bool vertical);
        True(horizontal && vertical, "WPF's default None pans both ways on a touch-first device");
        inner.PanningMode = PanningMode.HorizontalOnly;
        ScrollChaining.GetTouchAxes(inner, out horizontal, out vertical);
        True(horizontal && !vertical, "HorizontalOnly set by the application");
    }

    [Test]
    public void Manipulation_ListAtItsTop_ChainsThePanToThePage_SwitchOffKeepsWpf()
    {
        foreach (bool chaining in new[] { true, false })
        {
            AppContext.SetSwitch(ScrollChaining.TouchSwitchName, chaining);
            try
            {
                ScrollViewer inner = Tall(100, 200);
                inner.PanningMode = PanningMode.Both;
                ScrollViewer page = Page(inner);
                HeadlessWindow window = Host(page, 300, 300);
                page.ScrollToVerticalOffset(60);
                DoEvents();

                // A finger moving down on the inner viewer, which is at its top: WPF's manipulation of the inner viewer.
                Point p = CenterOf(inner);
                window.Touch(TouchEventKind.Down, 7, p.X, p.Y);
                DoEvents();
                for (int i = 1; i <= 8; i++)
                {
                    window.Touch(TouchEventKind.Move, 7, p.X, p.Y + (i * 5));
                    DoEvents();
                }

                double held = page.VerticalOffset;
                window.Touch(TouchEventKind.Up, 7, p.X, p.Y + 40);
                DoEvents(300);
                if (chaining)
                {
                    // The page follows the finger (40 down, less WPF's pan threshold), then the release's inertia
                    // continues in the page (towards its top).
                    True(held > 15 && held < 40 && inner.VerticalOffset == 0, $"chained: the page pans with the finger (60 -> {held})");
                    True(page.VerticalOffset <= held, $"the inertia continues in the page ({held} -> {page.VerticalOffset})");
                    Console.WriteLine($"  chained manipulation: page 60 -> {held:0.#} with the finger, {page.VerticalOffset:0.#} after the inertia");
                }
                else
                {
                    Near(60, held, 0.01);
                    Near(60, page.VerticalOffset, 0.01);
                }
            }
            finally
            {
                AppContext.SetSwitch(ScrollChaining.TouchSwitchName, true);
            }
        }
    }

    [Test]
    public void Touch_HandOver_Android_TheRestOfAPanGoesToThePage_InnermostFirst()
    {
        WithPlatformPolicy(TouchScrollChainingPolicy.HandOver, () =>
        {
            ScrollViewer inner = Tall(100, 200);
            ScrollViewer page = Page(inner);
            Host(page, 300, 300);
            double max = inner.ScrollableHeight;

            // One pan past the inner end: the inner viewer goes to its end and the rest of the same pan scrolls the
            // page (AndroidX dispatchNestedScroll with the unconsumed distance).
            TouchScrollTarget target = Pan(inner, 0, -(max + 50), lift: false);
            Near(max, inner.VerticalOffset, 0.01);
            Near(50, page.VerticalOffset, 1);

            // Back in the same pan: the inner viewer takes it first (the child scrolls before it dispatches the rest).
            for (int i = 0; i < 3; i++)
            {
                target.ScrollBy(0, -10);
                DoEvents();
            }

            Near(max - 30, inner.VerticalOffset, 1);
            Near(50, page.VerticalOffset, 1);
            target.End();

            // A list at its top: a downward pan scrolls the page from its first move, as with latching.
            inner.ScrollToVerticalOffset(0);
            DoEvents();
            Pan(inner, 0, 20);
            Near(30, page.VerticalOffset, 1);
            Near(0, inner.VerticalOffset, 0.01);
        });
    }

    [Test]
    public void Touch_HandOver_Android_AFlingAtTheInnerEndGoesOnInThePage_WithTheRestOfItsVelocity()
    {
        WithPlatformPolicy(TouchScrollChainingPolicy.HandOver, () =>
        {
            ScrollViewer inner = Tall(100, 200);
            ScrollViewer page = Page(inner);
            Host(page, 300, 300);
            double max = inner.ScrollableHeight;

            // 20 before the inner end, then a fling upwards: the inner viewer flings to its end, the page goes on with
            // the rest (the same deceleration curve, so the distance it covers is the fling's total less the 20).
            TouchScrollTarget target = Pan(inner, 0, -(max - 20));
            Near(max - 20, inner.VerticalOffset, 1);
            Near(0, page.VerticalOffset, 0.01);
            double total = Fling(target, 0, -0.6);
            True(total > 100 && total < 400, $"the fling's distance ({total})");
            Near(max, inner.VerticalOffset, 0.01);
            Near(total - 20, page.VerticalOffset, 2);
            Console.WriteLine($"  hand-over fling: {total:0} in all, inner 20, page {page.VerticalOffset:0.#}");

            // A fling that starts with the inner viewer at its end goes to the page at once (dispatchNestedFling). The
            // page back at its top first, so that the inner viewer is under the finger again.
            page.ScrollToVerticalOffset(0);
            DoEvents();
            double pageAt = page.VerticalOffset;
            target = Pan(inner, 0, -10);
            Near(pageAt + 10, page.VerticalOffset, 1);
            total = Fling(target, 0, -0.3);
            Near(pageAt + 10 + total, page.VerticalOffset, 2);

            // The page's end stops the fling (nothing moves: it reports so).
            page.ScrollToVerticalOffset(page.ScrollableHeight - 5);
            DoEvents();
            target = Pan(page, 0, -1, steps: 1);
            Fling(target, 0, -1);
            Near(page.ScrollableHeight, page.VerticalOffset, 0.01);
            True(!target.ScrollBy(0, 20), "a fling at the end of the chain reports that nothing moved (it stops)");
        });
    }

    [Test]
    public void Touch_HandOver_PerAxis_TheVerticalRestGoesToThePage_TheHorizontalStaysInTheInnerViewer()
    {
        WithPlatformPolicy(TouchScrollChainingPolicy.HandOver, () =>
        {
            var content = new Border { Width = 400, Height = 200 };
            var inner = new ScrollViewer { Width = 150, Height = 100, Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            ScrollViewer page = Page(inner);
            Host(page, 300, 300);
            double maxY = inner.ScrollableHeight;
            True(inner.ScrollableWidth > 100 && maxY > 50, $"both axes scroll ({inner.ScrollableWidth} x {maxY})");

            // A diagonal pan (off the rails): vertically past the inner end, horizontally within it.
            TouchScrollTarget target = Pan(inner, -80, -(maxY + 40), lift: false);
            Near(80, inner.HorizontalOffset, 1);
            Near(maxY, inner.VerticalOffset, 0.01);
            Near(40, page.VerticalOffset, 1);

            // The fling: the vertical rest goes on in the page, the horizontal axis to the inner end and no further
            // (the page does not scroll horizontally).
            target.End();
            Fling(target, -1.5, -0.5);
            Near(inner.ScrollableWidth, inner.HorizontalOffset, 0.01);
            True(page.VerticalOffset > 41 && page.HorizontalOffset == 0, $"the vertical rest of the fling went to the page ({page.VerticalOffset})");
        });
    }

    [Test]
    public void Touch_Policy_TheApplicationsOverrideAndTheConfigurationOption_WinOverThePlatform()
    {
        WithPlatformPolicy(TouchScrollChainingPolicy.HandOver, () =>
        {
            foreach (int way in new[] { 0, 1 })
            {
                if (way == 0)
                {
                    ScrollChaining.TouchPolicyOverride = TouchScrollChainingPolicy.Latch;
                }
                else
                {
                    AppContext.SetData(ScrollChaining.TouchPolicyDataName, "latch");
                }

                try
                {
                    Equal(TouchScrollChainingPolicy.Latch, ScrollChaining.TouchPolicy);
                    ScrollViewer inner = Tall(100, 200);
                    ScrollViewer page = Page(inner);
                    Host(page, 300, 300);
                    TouchScrollTarget target = Pan(inner, 0, -(inner.ScrollableHeight + 50));
                    Near(inner.ScrollableHeight, inner.VerticalOffset, 0.01);
                    True(page.VerticalOffset == 0, $"latched by the application: the page stays ({page.VerticalOffset})");
                    Fling(target, 0, -1);
                    True(page.VerticalOffset == 0, "latched: the fling stops at the inner end");
                }
                finally
                {
                    ScrollChaining.TouchPolicyOverride = null;
                    AppContext.SetData(ScrollChaining.TouchPolicyDataName, null);
                }
            }

            Equal(TouchScrollChainingPolicy.HandOver, ScrollChaining.TouchPolicy);
            Equal(new TouchScrollChainingPolicy(true, false), TouchScrollChainingPolicy.Parse("HandOverPan"));
            True(TouchScrollChainingPolicy.Parse("sideways") is null);
        });
    }

    [Test]
    public void Touch_Latched_AFlingAfterAPanStopsAtTheInnerEnd_ThePolicyOfBrowsersAndIos()
    {
        Equal(TouchScrollChainingPolicy.Latch, ScrollChaining.TouchPolicy);
        ScrollViewer inner = Tall(100, 200);
        ScrollViewer page = Page(inner);
        Host(page, 300, 300);
        double max = inner.ScrollableHeight;
        TouchScrollTarget target = Pan(inner, 0, -(max - 20));
        Fling(target, 0, -0.6);
        Near(max, inner.VerticalOffset, 0.01);
        True(page.VerticalOffset == 0, $"latched: the fling stops at the inner end ({page.VerticalOffset})");
    }

    [Test]
    public void ChainingDisabledOnAnElement_KeepsPansFlingsAndTheWheelInIt()
    {
        foreach (TouchScrollChainingPolicy policy in new[] { TouchScrollChainingPolicy.Latch, TouchScrollChainingPolicy.HandOver })
        {
            WithPlatformPolicy(policy, () =>
            {
                ScrollChaining.ResetWheelTransaction();
                ListBox list = List(40);
                ScrollChaining.SetIsVerticalScrollChainingEnabled(list, false);
                ScrollViewer page = Page(list);
                HeadlessWindow window = Host(page, 300, 300);
                ScrollViewer listViewer = Find<ScrollViewer>(list);

                // At the list's top a downward pan would scroll the page: the list keeps it (overscroll-behavior: contain).
                page.ScrollToVerticalOffset(50);
                DoEvents();
                Pan(list, 0, 40);
                Near(50, page.VerticalOffset, 0.01);

                TouchScrollTarget target = Pan(list, 0, -5000, steps: 50);
                Near(listViewer.ScrollableHeight, listViewer.VerticalOffset, 0.5);
                Fling(target, 0, -1);
                Near(50, page.VerticalOffset, 0.01);
                WheelAt(window, list, -1);
                Near(50, page.VerticalOffset, 0.01);

                // A horizontal opt-out does not keep vertical pans.
                ScrollChaining.SetIsVerticalScrollChainingEnabled(list, true);
                ScrollChaining.SetIsHorizontalScrollChainingEnabled(list, false);
                Pan(list, 0, -30);
                Near(80, page.VerticalOffset, 1);
            });
        }
    }

    [Test]
    public void Manipulation_HandOver_Windows_ThePanGoesOnInThePageAtTheInnerEnd()
    {
        foreach (TouchScrollChainingPolicy policy in new[] { TouchScrollChainingPolicy.HandOver, TouchScrollChainingPolicy.Latch })
        {
            WithPlatformPolicy(policy, () =>
            {
                ScrollViewer inner = Tall(100, 200);
                inner.PanningMode = PanningMode.Both;
                ScrollViewer page = Page(inner);
                HeadlessWindow window = Host(page, 300, 300);
                inner.ScrollToVerticalOffset(inner.ScrollableHeight - 10);
                DoEvents();

                // A finger moving up 60 on the inner viewer, 10 from its end: WPF's manipulation of the inner viewer.
                Point p = CenterOf(inner);
                window.Touch(TouchEventKind.Down, 8, p.X, p.Y);
                DoEvents();
                for (int i = 1; i <= 12; i++)
                {
                    window.Touch(TouchEventKind.Move, 8, p.X, p.Y - (i * 5));
                    DoEvents();
                }

                double held = page.VerticalOffset;
                Near(inner.ScrollableHeight, inner.VerticalOffset, 0.01);
                window.Touch(TouchEventKind.Up, 8, p.X, p.Y - 60);
                DoEvents(300);
                if (policy.HandOverDuringPan)
                {
                    // Windows chains at the edge during the manipulation (DirectManipulation): the rest of the pan
                    // (60, less WPF's pan threshold and the inner viewer's 10) scrolls the page, the inertia too.
                    True(held > 25 && held < 55, $"handed over: the page pans with the finger (0 -> {held})");
                    True(page.VerticalOffset >= held, $"the inertia continues in the page ({held} -> {page.VerticalOffset})");
                    Console.WriteLine($"  handed-over manipulation: page 0 -> {held:0.#} with the finger, {page.VerticalOffset:0.#} after the inertia");
                }
                else
                {
                    True(held == 0 && page.VerticalOffset == 0, $"latched: the page stays ({held}, {page.VerticalOffset})");
                }
            });
        }
    }

    /// <summary>
    /// A finger moves the content 1:1 (WinForms-NT 5640d14: its timeline and workflow lists took a finger's pixels as
    /// wheel units and moved 40% of it): a scroll viewer, and the modern controls that scroll themselves (the timeline;
    /// the command palette's list is a WorkflowControl too), whose IScrollChainElement.ScrollBy takes logical pixels.
    /// </summary>
    [Test]
    public void Touch_AFingerMovesTheContentOneToOne()
    {
        ScrollChaining.ResetWheelTransaction();
        var timeline = new ActivityTimeline { HasMoreItems = false, Height = 150 };
        for (int i = 0; i < 30; i++)
        {
            timeline.Items.Add(new TimelineItem(new DateTime(2026, 1, 1).AddMinutes(i * 7), "Event " + i));
        }

        ScrollViewer page = Page(timeline);
        Host(page, 300, 300);
        double before = timeline.ScrollValue;
        Pan(timeline, 0, -40);
        Near(before + 40, timeline.ScrollValue, 0.01);
        Equal(0.0, page.VerticalOffset);

        ScrollViewer viewer = Tall(200, 1000);
        Host(viewer, 300, 300);
        Pan(viewer, 0, -40);
        Near(40, viewer.VerticalOffset, 0.01);
    }
}
