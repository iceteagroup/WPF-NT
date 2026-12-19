// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Pre-painted scroll layers (docs/PERFORMANCE.md): the content one viewport above and below a scrolled viewport is
/// painted at idle, scroll steps copy what they uncover from it, and every such frame equals a whole redraw
/// (verification mode), also when the content changes outside the viewport, something is drawn over it, rows are
/// recycled, and the content is flung with a finger.
/// </summary>
public sealed class ScrollLayerTests : ModernTest
{
    private static readonly Type WindowTarget = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.Resources.WindowRenderTargetResource", throwOnError: true)!;
    private static readonly Type Layer = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.ScrollLayer", throwOnError: true)!;

    private static bool Verify
    {
        get => (bool)WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        set => WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
    }

    private static bool Enabled
    {
        get => (bool)Layer.GetProperty("Enabled", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        set => Layer.GetProperty("Enabled", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
    }

    private static int VerifyFailures => (int)WindowTarget.GetProperty("VerifyFailures", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static int LayerFrames => (int)WindowTarget.GetProperty("LayerFrames", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    // Lets the composition thread paint the layer at idle (until no band was painted for a while).
    private static void PaintAhead()
    {
        long bands = -1;
        for (int i = 0; i < 200 && RenderStatistics.ScrollLayerBands != bands; i++)
        {
            bands = RenderStatistics.ScrollLayerBands;
            DoEvents(40);
        }
    }

    private static StackPanel Rows(int count, Func<int, Brush> fill)
    {
        var rows = new StackPanel();
        for (int i = 0; i < count; i++)
        {
            rows.Children.Add(new Border
            {
                Height = 22,
                Background = fill(i),
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = new TextBlock { Text = $"Row {i} text", FontFamily = TestFonts.DejaVuSans, FontSize = 12, Margin = new Thickness(4, 2, 0, 0) },
            });
        }

        return rows;
    }

    /// <summary>
    /// Scroll steps copy the uncovered strip from the layer: plain rows with an overlay above the viewport, rows that
    /// change outside the viewport before they are scrolled in, rows with gradients (redrawn where they land), a
    /// recycling list and a DataGrid; every frame equals a whole redraw.
    /// </summary>
    [Test]
    public void ScrollLayer_StripsCopiedFromTheLayerEqualWholeRedraw()
    {
        bool verify = Verify, enabled = Enabled;
        Verify = true;
        Enabled = true;
        try
        {
            int failures = VerifyFailures, layerFrames = LayerFrames;
            StackPanel rows = Rows(80, i => i % 9 == 4
                ? new LinearGradientBrush(Colors.White, Colors.SteelBlue, 0)
                : new SolidColorBrush(Color.FromRgb((byte)(i * 3), 140, (byte)(255 - (i * 3)))));
            var plain = new ScrollViewer { Height = 200, Width = 240, Content = rows, CanContentScroll = false, Background = Brushes.White };
            var overlay = new Border { Width = 60, Height = 30, Background = new SolidColorBrush(Color.FromArgb(128, 255, 0, 0)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 30, 10), IsHitTestVisible = false };
            var stacked = new Grid { Children = { plain, overlay } };

            var list = new ListBox { Height = 120, Width = 200, FontFamily = TestFonts.DejaVuSans };
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            list.ItemsSource = Enumerable.Range(0, 400).Select(i => $"Entry {i}").ToList();

            var grid = new DataGrid { Height = 200, Width = 300, AutoGenerateColumns = false, RowHeight = 20, FontFamily = TestFonts.DejaVuSans, HeadersVisibility = DataGridHeadersVisibility.All };
            for (int c = 0; c < 4; c++)
            {
                grid.Columns.Add(new DataGridTextColumn { Header = $"C{c}", Width = 70, Binding = new System.Windows.Data.Binding($"[{c}]") });
            }

            grid.ItemsSource = Enumerable.Range(0, 300).Select(r => Enumerable.Range(0, 4).Select(c => $"r{r}c{c}").ToArray()).ToList();
            Host(new StackPanel { Children = { stacked, list, grid } }, 340, 560);
            DoEvents(50);

            // The plain viewer: a first step creates the layer, the next ones copy from it.
            plain.ScrollToVerticalOffset(20);
            DoEvents(30);
            PaintAhead();
            for (int i = 0; i < 4; i++)
            {
                plain.ScrollToVerticalOffset(20 + ((i + 1) * 37));
                DoEvents(30);
            }

            True(LayerFrames > layerFrames, "scroll steps copied from the layer");

            // A row below the viewport changes after it was painted into the layer, then is scrolled in.
            PaintAhead();
            ((Border)rows.Children[19]).Background = Brushes.Orange;
            ((TextBlock)((Border)rows.Children[20]).Child).Text = "Changed while out of view";
            DoEvents(30);
            PaintAhead();
            plain.ScrollToVerticalOffset(320);
            DoEvents(30);
            plain.ScrollToVerticalOffset(260);
            DoEvents(30);

            // Steps back up, faster than the layer is painted.
            for (int i = 0; i < 6; i++)
            {
                plain.ScrollToVerticalOffset(260 - ((i + 1) * 30));
                DoEvents();
            }

            // The recycling list (pixel scrolling) and the DataGrid (rows).
            if (FindChild<ScrollViewer>(list) is { } listViewer)
            {
                listViewer.ScrollToVerticalOffset(10);
                DoEvents(30);
                PaintAhead();
                for (int i = 0; i < 5; i++)
                {
                    listViewer.ScrollToVerticalOffset(10 + ((i + 1) * 23));
                    DoEvents(20);
                }
            }

            if (FindChild<ScrollViewer>(grid) is { } gridViewer)
            {
                gridViewer.ScrollToVerticalOffset(3);
                DoEvents(30);
                PaintAhead();
                for (int i = 0; i < 6; i++)
                {
                    gridViewer.ScrollToVerticalOffset(3 + ((i + 1) * 2));
                    DoEvents(20);
                    PaintAhead();
                }
            }

            Equal(failures, VerifyFailures);
        }
        finally
        {
            Verify = verify;
            Enabled = enabled;
        }
    }

    /// <summary>With the layer turned off (<c>WPFNT_SCROLL_LAYER=0</c>), scrolling draws the strips as before.</summary>
    [Test]
    public void ScrollLayer_Off_DrawsStrips()
    {
        bool verify = Verify, enabled = Enabled;
        Verify = true;
        Enabled = false;
        try
        {
            int failures = VerifyFailures, layerFrames = LayerFrames;
            var plain = new ScrollViewer { Height = 200, Width = 240, Content = Rows(60, i => Brushes.LightBlue), CanContentScroll = false, Background = Brushes.White };
            Host(plain, 260, 220);
            DoEvents(50);
            for (int i = 0; i < 4; i++)
            {
                plain.ScrollToVerticalOffset((i + 1) * 30);
                DoEvents(30);
                PaintAhead();
            }

            Equal(layerFrames, LayerFrames);
            Equal(failures, VerifyFailures);
        }
        finally
        {
            Verify = verify;
            Enabled = enabled;
        }
    }

    /// <summary>
    /// A touch fling of a ScrollViewer with panning: the inertia advances from the frame callback
    /// (<c>CompositionTarget.Rendering</c>), the offset keeps moving after the finger is lifted and comes to rest, the
    /// frames copy from the layer and equal whole redraws.
    /// </summary>
    /// <remarks>
    /// The manipulations run on a clock the test advances (<see cref="TestClock"/>): WPF samples the fingers once
    /// per frame at the clock's time, so on the machine's clock the release velocity was the flick's distance over the
    /// wall-clock time the machine took between the injected moves (frames rendered and verified), and on a slow runner
    /// (macOS CI) every flick came out too slow for inertia.
    /// </remarks>
    [Test]
    public void Fling_InertiaFromFrameCallbacks_ScrollsFromTheLayer()
    {
        bool verify = Verify, enabled = Enabled;
        Verify = true;
        Enabled = true;
        TestClock clock = TestClock.Start();
        try
        {
            int failures = VerifyFailures, layerFrames = LayerFrames;
            var viewer = new ScrollViewer { Height = 240, Width = 240, Content = Rows(200, i => i % 2 == 0 ? Brushes.White : Brushes.AliceBlue), CanContentScroll = false, Background = Brushes.White, PanningMode = PanningMode.VerticalOnly };
            bool completed = false;
            viewer.AddHandler(UIElement.ManipulationCompletedEvent, new EventHandler<ManipulationCompletedEventArgs>((_, e) => completed |= e.IsInertial), handledEventsToo: true);
            HeadlessWindow window = Host(viewer, 260, 260);
            DoEvents(50);

            // A slow first drag (4 units per 16 ms) creates the layer; then it is painted.
            window.Touch(TouchEventKind.Down, 1, 100, 200);
            DoEvents();
            for (int i = 1; i <= 6; i++)
            {
                clock.Move(16);
                window.Touch(TouchEventKind.Move, 1, 100, 200 - (i * 4));
                DoEvents(16);
            }

            PaintAhead();

            // A quick flick upwards (20 units per 16 ms of the clock: 1.25 units per millisecond), lifted while moving: the
            // lift samples the last move at once. A move no frame sampled is taken with the next one, at the same speed.
            for (int i = 1; i <= 6; i++)
            {
                clock.Move(16);
                window.Touch(TouchEventKind.Move, 1, 100, 176 - (i * 20));
                if (i < 6)
                {
                    DoEvents();
                }
            }

            window.Touch(TouchEventKind.Up, 1, 100, 56);
            double lifted = viewer.VerticalOffset;
            long frames = RenderStatistics.Frames;

            // 16 ms of the clock per step: the inertia moves as far whichever frames show it
            // (1.25² / (2 · PanningDeceleration) = 781 units, in 1250 ms).
            for (int i = 0; i < 300 && !completed; i++)
            {
                clock.Move(16);
                DoEvents(16);
            }

            True(completed, $"the inertia came to rest ({lifted} -> {viewer.VerticalOffset})");
            True(viewer.VerticalOffset > lifted + 20, $"the content kept moving after the lift ({lifted} -> {viewer.VerticalOffset})");
            True(RenderStatistics.Frames - frames > 5, "the inertia was shown in frames");
            True(LayerFrames > layerFrames, "fling frames copied from the layer");
            Equal(failures, VerifyFailures);
        }
        finally
        {
            clock.Dispose();
            Verify = verify;
            Enabled = enabled;
        }
    }

    /// <summary>
    /// The mobile backends' fling (Android, iOS: <see cref="TouchFling"/> stepped from the frame callback, scrolling the
    /// viewer by whole device pixels): it moves the whole distance of WPF's inertia (speed² / (2 · PanningDeceleration)),
    /// its frames copy from the layer and equal whole redraws.
    /// </summary>
    [Test]
    public void Fling_MobileFrameSteps_ScrollTheWholeDistanceFromTheLayer()
    {
        bool verify = Verify, enabled = Enabled;
        Verify = true;
        Enabled = true;
        try
        {
            int failures = VerifyFailures;
            var viewer = new ScrollViewer { Height = 240, Width = 240, Content = Rows(200, i => i % 2 == 0 ? Brushes.White : Brushes.AliceBlue), CanContentScroll = false, Background = Brushes.White, PanningMode = PanningMode.VerticalOnly };
            Host(viewer, 260, 260);
            DoEvents(50);
            viewer.ScrollToVerticalOffset(40);
            DoEvents(50);
            PaintAhead();

            // A 1 unit per millisecond release: 500 units in one second. The backends step the fling at the frame's
            // time; here that is a clock the test advances by 16 ms per frame, so the fling has as many frames on any
            // machine (on the machine's clock a slow machine shows it in few).
            using TestClock clock = TestClock.Start();
            int layerFrames = LayerFrames;
            double start = viewer.VerticalOffset, offset = start;
            long released = Environment.TickCount64;
            var fling = new TouchFling(0, 1.0, viewer.PanningDeceleration, released);
            EventHandler step = (_, _) =>
            {
                fling.Step(released + (long)clock.Elapsed.TotalMilliseconds, out _, out double dy);
                offset += dy;

                // As the backends' scroll target: by whole device pixels (a fraction of a pixel redraws the viewport).
                viewer.ScrollToVerticalOffset(Math.Round(offset));
            };
            CompositionTarget.Rendering += step;
            try
            {
                long frames = RenderStatistics.Frames;
                for (int i = 0; i < 100 && !fling.IsFinished; i++)
                {
                    clock.Advance(16);
                }

                DoEvents(50);
                True(fling.IsFinished, "the fling came to rest");
                Near(start + 500, viewer.VerticalOffset, 0.5);
                True(RenderStatistics.Frames - frames > 30, $"the fling was shown in frames ({RenderStatistics.Frames - frames})");
            }
            finally
            {
                CompositionTarget.Rendering -= step;
            }

            True(LayerFrames > layerFrames, "fling frames copied from the layer");
            Equal(failures, VerifyFailures);
        }
        finally
        {
            Verify = verify;
            Enabled = enabled;
        }
    }

    /// <summary>
    /// A wheel step under a still pointer shows the scrolled list and the hover state of the item now under the pointer
    /// in one frame (the hit test after layout runs in the render pass), not in a second frame.
    /// </summary>
    [Test]
    public void WheelScroll_HoverChangeInTheSameFrame()
    {
        var list = new ListBox { Height = 200, Width = 200, FontFamily = TestFonts.DejaVuSans };
        list.ItemsSource = Enumerable.Range(0, 300).Select(i => $"Entry {i}").ToList();
        HeadlessWindow window = Host(list, 220, 220);
        DoEvents(50);
        window.Move(100, 100);
        DoEvents(50);
        int frames = window.FrameCount;
        int steps = 0;
        for (int i = 0; i < 4; i++)
        {
            window.Wheel(100, 100, -1);
            DoEvents(30);
            steps++;
            ListBoxItem hovered = FindAll<ListBoxItem>(list).FirstOrDefault(item => item.IsMouseOver);
            True(hovered is not null, "an item is under the pointer");
        }

        int perStep = window.FrameCount - frames;
        True(perStep <= steps, $"one frame per wheel step ({perStep} frames for {steps} steps)");
    }

    /// <summary>
    /// A DataGrid in a view that enters with Motion's fade-in-up (as the Northwind Dashboard's views do): once the
    /// animation ended the view has no bitmap cache, and wheel steps shift the rows and copy what they uncover from the
    /// scroll layer. The rows' viewport starts where the grid's 1-pixel border ends, on whole pixels: the border is
    /// invariant over it (it used to count as drawing into the viewport, so every step redrew the viewport whole and the
    /// layer was never used). Every frame equals a whole redraw.
    /// </summary>
    [Test]
    public void ScrollLayer_UsedInAViewThatEnteredWithMotion()
    {
        bool verify = Verify, enabled = Enabled;
        Verify = true;
        Enabled = true;
        try
        {
            int failures = VerifyFailures;
            var host = new Grid { Background = Brushes.White };
            HeadlessWindow window = Host(host, 340, 260);
            DoEvents(50);

            var grid = new DataGrid { AutoGenerateColumns = false, RowHeight = 22, FontFamily = TestFonts.DejaVuSans, HeadersVisibility = DataGridHeadersVisibility.Column };
            for (int c = 0; c < 3; c++)
            {
                grid.Columns.Add(new DataGridTextColumn { Header = $"C{c}", Width = 90, Binding = new System.Windows.Data.Binding($"[{c}]") });
            }

            grid.ItemsSource = Enumerable.Range(0, 300).Select(r => Enumerable.Range(0, 3).Select(c => $"r{r}c{c}").ToArray()).ToList();
            var view = new Border { Padding = new Thickness(8), Child = grid };
            MotionAnimation enter = MotionAnimation.Parse("fade-in-up 400ms ease-out");
            Motion.SetEnter(view, enter);
            bool wheeled = false;
            view.Loaded += (s, e) =>
            {
                // A wheel step while the view may still enter (drawn exactly; a layer inside its cache is released).
                var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
                timer.Tick += (s2, e2) =>
                {
                    timer.Stop();
                    window.Wheel(150, 150, -1);
                    wheeled = true;
                };
                timer.Start();
            };
            host.Children.Add(view);
            DoEvents(50);
            for (var watch = System.Diagnostics.Stopwatch.StartNew(); (!wheeled || view.Motion().IsRunning) && watch.ElapsedMilliseconds < 5000;)
            {
                DoEvents(20);
            }

            DoEvents(50);
            True(view.Motion().Current is not null, "the view entered with Motion");
            True(view.CacheMode is null, "no bitmap cache once the animation ended");

            // After the animation: the layer is painted at idle and the steps copy from it.
            int layerFrames = LayerFrames;
            long scrolled = RenderStatistics.ScrolledFrames;
            window.Wheel(150, 150, -1);
            DoEvents(30);
            PaintAhead();
            for (int i = 0; i < 4; i++)
            {
                window.Wheel(150, 150, -1);
                DoEvents(30);
                PaintAhead();
            }

            True(RenderStatistics.ScrolledFrames - scrolled >= 4, $"{RenderStatistics.ScrolledFrames - scrolled} frames shifted the rows");
            True(LayerFrames > layerFrames, "wheel steps copied from the layer");
            Equal(failures, VerifyFailures);
        }
        finally
        {
            Verify = verify;
            Enabled = enabled;
        }
    }

    /// <summary>
    /// Item scrolling (<c>CanContentScroll</c>, <c>ScrollUnit.Item</c>): the panel moves every row container by itself
    /// (by whole rows), not its content as one. A DataGrid and a ListBox (recycling and standard virtualization) and
    /// an ItemsControl with a plain StackPanel, whose backgrounds end a fraction of a pixel off the pixel grid and snap
    /// onto the viewport's edge (as with fonts whose metrics are not whole pixels):
    /// every wheel step and scroll bar drag step that moved the rows by whole pixels shifts them, and the steps copy
    /// what they uncover from the scroll layer. Every frame equals a whole redraw.
    /// </summary>
    [Test]
    public void ItemScrolling_ShiftsRowsAndCopiesFromTheLayer()
    {
        bool verify = Verify, enabled = Enabled;
        Verify = true;
        Enabled = true;
        try
        {
            int failures = VerifyFailures;
            foreach (string kind in new[] { "DataGrid Recycling", "DataGrid Standard", "ListBox Recycling", "ListBox Standard", "ItemsControl StackPanel" })
            {
                Control control;
                if (kind.StartsWith("DataGrid", StringComparison.Ordinal))
                {
                    var grid = new DataGrid { AutoGenerateColumns = false, RowHeight = 24, ColumnHeaderHeight = 30, FontFamily = TestFonts.DejaVuSans, HeadersVisibility = DataGridHeadersVisibility.Column };
                    for (int c = 0; c < 3; c++)
                    {
                        grid.Columns.Add(new DataGridTextColumn { Header = $"C{c}", Width = c == 1 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(70), Binding = new System.Windows.Data.Binding($"[{c}]") });
                    }

                    grid.ItemsSource = Enumerable.Range(0, 400).Select(r => Enumerable.Range(0, 3).Select(c => $"r{r}c{c}").ToArray()).ToList();
                    control = grid;
                }
                else if (kind.StartsWith("ListBox", StringComparison.Ordinal))
                {
                    var list = new ListBox { FontFamily = TestFonts.DejaVuSans };
                    list.ItemsSource = Enumerable.Range(0, 400).Select(i => $"Entry {i}").ToList();
                    list.ItemContainerStyle = new Style(typeof(ListBoxItem)) { Setters = { new Setter(FrameworkElement.HeightProperty, 22.0) } };
                    control = list;
                }
                else
                {
                    // Not virtualized: every item is realized, the StackPanel scrolls by items (IScrollInfo).
                    var items = new ItemsControl
                    {
                        FontFamily = TestFonts.DejaVuSans,
                        Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                            "<ControlTemplate TargetType=\"ItemsControl\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
                            "<Border Background=\"{TemplateBinding Background}\" SnapsToDevicePixels=\"True\"><ScrollViewer CanContentScroll=\"True\"><ItemsPresenter /></ScrollViewer></Border></ControlTemplate>"),
                    };
                    items.ItemsSource = Enumerable.Range(0, 150).Select(i => new Border { Height = 22, Background = i % 2 == 0 ? Brushes.White : Brushes.AliceBlue, Child = new TextBlock { Text = $"Item {i}" } }).ToList();
                    control = items;
                }

                if (kind.EndsWith("Recycling", StringComparison.Ordinal) || kind.EndsWith("Standard", StringComparison.Ordinal))
                {
                    VirtualizingPanel.SetIsVirtualizing(control, true);
                    VirtualizingPanel.SetVirtualizationMode(control, kind.EndsWith("Recycling", StringComparison.Ordinal) ? VirtualizationMode.Recycling : VirtualizationMode.Standard);
                    VirtualizingPanel.SetScrollUnit(control, ScrollUnit.Item);
                }

                // The control's background ends a fraction of a pixel below a pixel boundary, where the rows' viewport
                // ends too (no border): snapped, it ends on that boundary, exactly where the viewport's whole pixels
                // end (the Northwind orders grid with the Windows runner's fonts: 454.37 pixels high). Its snapping
                // offset is rounded to 1/256 pixel as drawing rounds it, so it is found to fill the viewport.
                control.Height = 230.37;
                control.BorderThickness = new Thickness(0);
                control.Padding = new Thickness(0);
                control.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA));
                var host = new DockPanel { Background = Brushes.White, LastChildFill = false };
                var spacer = new Border { Height = 17, Background = Brushes.Lavender };
                DockPanel.SetDock(spacer, Dock.Top);
                DockPanel.SetDock(control, Dock.Top);
                host.Children.Add(spacer);
                host.Children.Add(control);
                HeadlessWindow window = Host(host, 320, 280);
                DoEvents(50);

                long candidates = RenderStatistics.ScrollCandidateFrames, scrolled = RenderStatistics.ScrolledFrames;
                int layerFrames = LayerFrames;
                Point center = CenterOf(control);

                // Wheel steps (the pointer over the rows: hover changes too), the layer painted in between.
                window.Wheel(center.X, center.Y, -1);
                DoEvents(30);
                PaintAhead();
                for (int i = 0; i < 6; i++)
                {
                    window.Wheel(center.X, center.Y, i < 4 ? -1 : 1);
                    DoEvents(30);
                    PaintAhead();
                }

                // The scroll bar's thumb dragged down in small steps.
                ScrollViewer viewer = FindChild<ScrollViewer>(control);
                System.Windows.Controls.Primitives.ScrollBar bar = FindAll<System.Windows.Controls.Primitives.ScrollBar>(viewer).First(b => b.Orientation == Orientation.Vertical);
                var thumb = FindChild<System.Windows.Controls.Primitives.Thumb>(bar);
                Point grip = CenterOf(thumb);
                window.MouseMove(grip.X, grip.Y);
                window.MouseDown(grip.X, grip.Y);
                DoEvents(20);
                for (int i = 1; i <= 6; i++)
                {
                    window.MouseMove(grip.X, grip.Y + (i * 2));
                    DoEvents(20);
                    PaintAhead();
                }

                window.MouseUp(grip.X, grip.Y + 12);
                DoEvents(30);

                long candidateFrames = RenderStatistics.ScrollCandidateFrames - candidates, scrolledFrames = RenderStatistics.ScrolledFrames - scrolled;
                True(viewer.VerticalOffset > 0, $"{kind}: scrolled ({viewer.VerticalOffset})");
                True(candidateFrames >= 5, $"{kind}: {candidateFrames} frames moved the rows by whole pixels");
                True(candidateFrames == scrolledFrames, $"{kind}: {scrolledFrames} of {candidateFrames} frames shifted the rows");
                True(LayerFrames > layerFrames, $"{kind}: steps copied from the layer");
                Window.GetWindow(host).Close();
                DoEvents(20);
            }

            Equal(failures, VerifyFailures);
        }
        finally
        {
            Verify = verify;
            Enabled = enabled;
        }
    }

    /// <summary>
    /// A layout pass outside a render (a VirtualizingStackPanel's InitializeViewport, a DataGrid's rows arranged again)
    /// closes the new content of an element: UIElement.RenderClose releases the old content and, with it, a brush only
    /// that content used, and the new content is sent with the next render. A commit in between (MediaContext commits
    /// when the last frame is presented) deleted the brush's handle while the visual still drew the old content: the
    /// frame drawn then lost the brush (the DataGrid rows of <see cref="ItemScrolling_ShiftsRowsAndCopiesFromTheLayer"/>
    /// drawn without their background, on Linux CI run 44928416044). The visual holds its content and the content the
    /// resources it named, as milcore's do: the old content is drawn as it was until the new one arrives.
    /// </summary>
    [Test]
    public void ContentReleasedByALayoutPass_IsDrawnUntilTheNewContentArrives()
    {
        Color color = Color.FromRgb(0x20, 0x80, 0xC0);
        var border = new Border { Width = 100, Height = 60, Background = new SolidColorBrush(color) };
        HeadlessWindow window = Host(new Grid { Background = Brushes.White, Children = { border } }, 200, 120);
        DoEvents(50);
        Point center = CenterOf(border);
        Equal(color, PixelAt(window, (int)center.X, (int)center.Y));

        // The layout pass: the border's new content is closed (OnRender), its old content and its brush released.
        border.InvalidateVisual();
        border.UpdateLayout();

        // What it sent is committed and drawn before the render that sends the new content.
        Type mediaContextType = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext", throwOnError: true)!;
        object mediaContext = mediaContextType.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { System.Windows.Threading.Dispatcher.CurrentDispatcher })!;
        object channel = mediaContextType.GetProperty("Channel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mediaContext)!;
        channel.GetType().GetMethod("CloseBatch", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(channel, null);
        channel.GetType().GetMethod("Commit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(channel, null);
        var pointer = (IntPtr)channel.GetType().GetField("_hChannel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(channel)!;
        Type nativeObject = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Interop.NativeObject", throwOnError: true)!;
        MethodInfo fromPointer = nativeObject.GetMethods(BindingFlags.Static | BindingFlags.NonPublic).First(m => m.Name == "FromPointer" && !m.IsGenericMethodDefinition);
        object partitionChannel = fromPointer.Invoke(null, new object[] { pointer })!;
        object partition = partitionChannel.GetType().GetProperty("Partition", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(partitionChannel)!;
        partition.GetType().GetMethod("RequestRender", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(partition, new object[] { null });
        partition.GetType().GetMethod("Flush", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(partition, null);
        Equal(color, PixelAt(window, (int)center.X, (int)center.Y));

        // The render sends the new content.
        DoEvents(50);
        Equal(color, PixelAt(window, (int)center.X, (int)center.Y));
    }

    private static List<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
    {
        var found = new List<T>();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(FindAll<T>(child));
        }

        return found;
    }

    private static T FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found || (found = FindChild<T>(child)) is not null)
            {
                return found;
            }
        }

        return null;
    }
}
