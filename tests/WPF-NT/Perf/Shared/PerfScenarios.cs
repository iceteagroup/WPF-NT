// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WpfNt.Perf;

/// <summary>
/// The benchmark scenes (docs/PERFORMANCE.md). They use only WPF's public API, so the same code runs on WPF NT
/// (WpfNt.Perf) and on Microsoft's WPF (WpfNt.Perf.Reference, on Windows): each builds a view, shows it in a window
/// and changes it once per frame (from <see cref="CompositionTarget.Rendering"/>), the way a user scrolls, hovers or
/// types, or lets WPF's animations run.
/// </summary>
public abstract class PerfScenario
{
    /// <summary>Gets all scenarios, in the order they run.</summary>
    public static IReadOnlyList<PerfScenario> All { get; } = new PerfScenario[]
    {
        new TextScenario(),
        new DataGridScenario(),
        new ItemsScrollScenario(),
        new AnimationScenario(),
        new HoverScenario(),
        new TypingScenario(),
    };

    /// <summary>Gets the scenario's name (results key).</summary>
    public abstract string Name { get; }

    /// <summary>Gets a one-line description for the report.</summary>
    public abstract string Description { get; }

    /// <summary>Gets whether frames come from WPF's animations rather than from <see cref="Step"/>.</summary>
    public virtual bool Animated => false;

    /// <summary>Builds the view.</summary>
    public abstract FrameworkElement Build();

    /// <summary>Changes the view for the next frame.</summary>
    public virtual void Step(int frame)
    {
    }

    /// <summary>Lorem ipsum text of about <paramref name="words"/> words, deterministic.</summary>
    public static string Words(int seed, int words)
    {
        string[] vocabulary = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore et dolore magna aliqua enim ad minim veniam quis nostrud exercitation ullamco laboris nisi aliquip ex ea commodo consequat duis aute irure in reprehenderit voluptate velit esse cillum fugiat nulla pariatur excepteur sint occaecat cupidatat non proident sunt culpa qui officia deserunt mollit anim id est laborum".Split(' ');
        var random = new Random(seed);
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < words; i++)
        {
            string word = vocabulary[random.Next(vocabulary.Length)];
            text.Append(i == 0 ? char.ToUpperInvariant(word[0]) + word[1..] : word);
            text.Append(i == words - 1 ? "." : random.Next(12) == 0 ? ", " : " ");
        }

        return text.ToString();
    }

    internal static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer)
        {
            return viewer;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}

/// <summary>A text-heavy view (headings and wrapped paragraphs) scrolled smoothly, a few pixels per frame.</summary>
public sealed class TextScenario : PerfScenario
{
    private ScrollViewer? _viewer;

    public override string Name => "text-scroll";

    public override string Description => "300 wrapped paragraphs and headings in a ScrollViewer, scrolled 3 px per frame";

    public override FrameworkElement Build()
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        for (int i = 0; i < 300; i++)
        {
            if (i % 10 == 0)
            {
                panel.Children.Add(new TextBlock { Text = $"Section {(i / 10) + 1}: " + Words(i + 1000, 5), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) });
            }

            panel.Children.Add(new TextBlock { Text = Words(i, 60), TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 0, 0, 8) });
        }

        _viewer = new ScrollViewer { Content = panel, CanContentScroll = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return _viewer;
    }

    public override void Step(int frame) => _viewer!.ScrollToVerticalOffset(3.0 * frame);
}

/// <summary>A DataGrid of 10,000 rows (virtualized, as by default) scrolled a row per frame.</summary>
public sealed class DataGridScenario : PerfScenario
{
    private ScrollViewer? _viewer;
    private DataGrid? _grid;

    public override string Name => "datagrid-scroll";

    public override string Description => "DataGrid, 10,000 rows x 6 columns (row virtualization), scrolled one row per frame";

    public override FrameworkElement Build()
    {
        var rows = new List<GridRow>(10000);
        for (int i = 0; i < 10000; i++)
        {
            rows.Add(new GridRow(i));
        }

        _grid = new DataGrid { ItemsSource = rows, AutoGenerateColumns = false, IsReadOnly = true, HeadersVisibility = DataGridHeadersVisibility.Column };
        _grid.Columns.Add(new DataGridTextColumn { Header = "Id", Binding = new Binding(nameof(GridRow.Id)), Width = new DataGridLength(70) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Customer", Binding = new Binding(nameof(GridRow.Customer)), Width = new DataGridLength(220) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "City", Binding = new Binding(nameof(GridRow.City)), Width = new DataGridLength(160) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Date", Binding = new Binding(nameof(GridRow.Date)) { StringFormat = "yyyy-MM-dd" }, Width = new DataGridLength(110) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "Amount", Binding = new Binding(nameof(GridRow.Amount)) { StringFormat = "N2" }, Width = new DataGridLength(110) });
        _grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Paid", Binding = new Binding(nameof(GridRow.Paid)) { Mode = BindingMode.OneWay }, Width = new DataGridLength(60) });
        return _grid;
    }

    public override void Step(int frame)
    {
        _viewer ??= FindScrollViewer(_grid!);
        _viewer?.ScrollToVerticalOffset(frame);
    }

    /// <summary>A row of the grid.</summary>
    public sealed class GridRow
    {
        private static readonly string[] Cities = { "Berlin", "London", "Madrid", "Paris", "Rome", "Seattle", "Tokyo", "Vienna", "Lisbon", "Oslo" };

        public GridRow(int i)
        {
            Id = i + 1;
            Customer = Words(i, 3).TrimEnd('.');
            City = Cities[i % Cities.Length];
            Date = new DateTime(2024, 1, 1).AddDays(i % 700);
            Amount = ((i * 7919) % 100000) / 7.0;
            Paid = i % 3 == 0;
        }

        public int Id { get; }

        public string Customer { get; }

        public string City { get; }

        public DateTime Date { get; }

        public double Amount { get; }

        public bool Paid { get; }
    }
}

/// <summary>A ScrollViewer with many items (not virtualized): bordered cards with text, scrolled 4 px per frame.</summary>
public sealed class ItemsScrollScenario : PerfScenario
{
    private ScrollViewer? _viewer;

    public override string Name => "items-scroll";

    public override string Description => "ScrollViewer over 2,000 bordered items (StackPanel, not virtualized), scrolled 4 px per frame";

    public override FrameworkElement Build()
    {
        var panel = new StackPanel();
        var brushes = new[] { Brushes.AliceBlue, Brushes.Honeydew, Brushes.Lavender, Brushes.MistyRose };
        for (int i = 0; i < 2000; i++)
        {
            var row = new DockPanel();
            var swatch = new Ellipse { Width = 24, Height = 24, Fill = brushes[i % 4], Stroke = Brushes.SlateGray, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(swatch, Dock.Left);
            row.Children.Add(swatch);
            row.Children.Add(new TextBlock { Text = $"Item {i + 1:N0} - " + Words(i, 8), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new Border
            {
                Child = row,
                Margin = new Thickness(8, 4, 8, 4),
                Padding = new Thickness(8),
                CornerRadius = new CornerRadius(4),
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(1),
                Background = Brushes.White,
            });
        }

        _viewer = new ScrollViewer { Content = panel, CanContentScroll = false };
        return _viewer;
    }

    public override void Step(int frame) => _viewer!.ScrollToVerticalOffset(4.0 * frame);
}

/// <summary>WPF animations: shapes rotating and fading (storyboards), a progress bar and gradient brushes.</summary>
public sealed class AnimationScenario : PerfScenario
{
    public override string Name => "animation";

    public override string Description => "48 rotating shapes with gradient fills and an opacity animation (WPF storyboards)";

    public override bool Animated => true;

    public override FrameworkElement Build()
    {
        var canvas = new Canvas { Background = Brushes.White };
        for (int i = 0; i < 48; i++)
        {
            var rotate = new RotateTransform();
            Shape shape = i % 2 == 0
                ? new Rectangle { Width = 80, Height = 50, RadiusX = 6, RadiusY = 6 }
                : new Ellipse { Width = 70, Height = 70 };
            shape.Fill = new LinearGradientBrush(Color.FromRgb((byte)(40 * (i % 6)), 120, 200), Color.FromRgb(250, (byte)(20 * (i % 12)), 90), 45);
            shape.Stroke = Brushes.Black;
            shape.StrokeThickness = 1.5;
            shape.RenderTransformOrigin = new Point(0.5, 0.5);
            shape.RenderTransform = rotate;
            Canvas.SetLeft(shape, 40 + ((i % 8) * 140));
            Canvas.SetTop(shape, 40 + ((i / 8) * 110));
            canvas.Children.Add(shape);
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2 + (i % 5))) { RepeatBehavior = RepeatBehavior.Forever });
            if (i % 4 == 0)
            {
                shape.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.3, TimeSpan.FromSeconds(1.5)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            }
        }

        return canvas;
    }
}

/// <summary>Typical interaction: a form of controls in which one button changes its background every frame (hover).</summary>
public sealed class HoverScenario : PerfScenario
{
    private readonly List<Button> _buttons = new();

    public override string Name => "hover";

    public override string Description => "A form of 120 controls; one button's background changes per frame (hover-like, a small dirty area)";

    public override FrameworkElement Build()
    {
        var grid = new UniformGrid { Columns = 6, Margin = new Thickness(16) };
        for (int i = 0; i < 120; i++)
        {
            FrameworkElement control = (i % 4) switch
            {
                0 => new Button { Content = $"Button {i}" },
                1 => new TextBox { Text = Words(i, 3) },
                2 => new CheckBox { Content = $"Option {i}", IsChecked = i % 3 == 0 },
                _ => new ComboBox { ItemsSource = new[] { "One", "Two", "Three" }, SelectedIndex = i % 3 },
            };
            control.Margin = new Thickness(6);
            control.VerticalAlignment = VerticalAlignment.Center;
            if (control is Button button)
            {
                _buttons.Add(button);
            }

            grid.Children.Add(control);
        }

        return grid;
    }

    public override void Step(int frame)
    {
        Button button = _buttons[(frame / 2) % _buttons.Count];
        if (frame % 2 == 0)
        {
            button.Background = Brushes.LightSkyBlue;
        }
        else
        {
            button.ClearValue(Control.BackgroundProperty);
        }
    }
}

/// <summary>Typing: a character appended to a multi-line text box each frame.</summary>
public sealed class TypingScenario : PerfScenario
{
    private TextBox? _box;

    public override string Name => "typing";

    public override string Description => "A character appended per frame to a wrapping TextBox that holds 2,000 words, among other controls";

    public override FrameworkElement Build()
    {
        _box = new TextBox { Text = Words(7, 2000), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16) };
        var dock = new DockPanel();
        var header = new TextBlock { Text = "Editor", FontSize = 18, Margin = new Thickness(16, 16, 16, 0) };
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(_box);
        return dock;
    }

    public override void Step(int frame)
    {
        _box!.CaretIndex = _box.Text.Length;
        _box.SelectedText = frame % 9 == 8 ? " " : ((char)('a' + (frame % 26))).ToString();
    }
}

/// <summary>A layout benchmark: measure and arrange of a large tree, first and after a width change.</summary>
public static class LayoutBenchmark
{
    /// <summary>Builds a grid of 3,000 elements (text, borders, nested panels).</summary>
    public static FrameworkElement Build()
    {
        var root = new StackPanel();
        for (int i = 0; i < 300; i++)
        {
            var grid = new Grid();
            for (int c = 0; c < 5; c++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 1 ? new GridLength(2, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
            }

            for (int c = 0; c < 5; c++)
            {
                var cell = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(4), Child = new TextBlock { Text = PerfScenario.Words((i * 5) + c, c == 1 ? 12 : 2), TextWrapping = TextWrapping.Wrap } };
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }

            root.Children.Add(grid);
        }

        return root;
    }
}

/// <summary>Results of a run: per scenario, named metrics.</summary>
public sealed class PerfResults
{
    public string Implementation { get; set; } = "";

    public string Platform { get; set; } = "";

    public string Runtime { get; set; } = "";

    public string Machine { get; set; } = "";

    public string Date { get; set; } = "";

    public int Width { get; set; }

    public int Height { get; set; }

    public List<PerfScenarioResult> Scenarios { get; set; } = new();

    public PerfScenarioResult Scenario(string name)
    {
        PerfScenarioResult? result = Scenarios.FirstOrDefault(s => s.Name == name);
        if (result is null)
        {
            result = new PerfScenarioResult { Name = name };
            Scenarios.Add(result);
        }

        return result;
    }
}

public sealed class PerfScenarioResult
{
    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    public string? Error { get; set; }

    public SortedDictionary<string, double> Metrics { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Counters of the renderer the harness can read (WPF NT's RenderStatistics); null on Microsoft's WPF.</summary>
public interface IRendererCounters
{
    /// <summary>Frames rendered, render ticks, present ticks, pixels redrawn, pixels presented.</summary>
    (long Frames, long RenderTicks, long PresentTicks, long PixelsRendered, long PixelsPresented) Read();

    /// <summary>Glyph cache hits and misses.</summary>
    (long Hits, long Misses, long Bytes) Glyphs();
}

/// <summary>Runs the scenarios in a window and measures them.</summary>
public sealed class PerfHarness
{
    private readonly PerfResults _results;
    private readonly IRendererCounters? _counters;
    private Window? _window;

    public PerfHarness(PerfResults results, IRendererCounters? counters)
    {
        _results = results;
        _counters = counters;
    }

    /// <summary>Gets or sets the frames measured per repetition.</summary>
    public int Frames { get; set; } = 60;

    /// <summary>Gets or sets the repetitions (the median is reported).</summary>
    public int Repetitions { get; set; } = 3;

    /// <summary>Gets or sets the frames run before measuring.</summary>
    public int WarmupFrames { get; set; } = 20;

    /// <summary>Gets or sets the full renders (RenderTargetBitmap) measured per scenario.</summary>
    public int BitmapRenders { get; set; } = 5;

    /// <summary>Runs every scenario whose name contains one of the filters (all without filters).</summary>
    public void Run(IReadOnlyCollection<string> filters, Action<string> log)
    {
        foreach (PerfScenario scenario in PerfScenario.All)
        {
            if (filters.Count > 0 && !filters.Any(f => scenario.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            PerfScenarioResult result = _results.Scenario(scenario.Name);
            result.Description = scenario.Description;
            try
            {
                RunScenario(scenario, result);
                log($"{scenario.Name}: " + string.Join(", ", result.Metrics.Select(m => $"{m.Key}={m.Value.ToString("0.###", CultureInfo.InvariantCulture)}")));
            }
            catch (Exception e)
            {
                result.Error = e.GetType().Name + ": " + e.Message;
                log($"{scenario.Name}: FAILED {e}");
            }
        }

        if (filters.Count == 0 || filters.Any(f => "layout".Contains(f, StringComparison.OrdinalIgnoreCase)))
        {
            PerfScenarioResult layout = _results.Scenario("layout");
            layout.Description = "Measure and arrange of 300 grids of 5 cells (3,000 elements with wrapped text): first layout, then at another width";
            RunLayout(layout);
            log("layout: " + string.Join(", ", layout.Metrics.Select(m => $"{m.Key}={m.Value.ToString("0.###", CultureInfo.InvariantCulture)}")));
        }
    }

    private void RunScenario(PerfScenario scenario, PerfScenarioResult result)
    {
        FrameworkElement content = scenario.Build();
        var window = new Window
        {
            Content = content,
            Width = _results.Width,
            Height = _results.Height,
            Left = 0,
            Top = 0,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Background = Brushes.White,
            Title = "WPF NT perf: " + scenario.Name,
        };

        _window = window;
        try
        {
            Measure(scenario, result, window, content);
        }
        finally
        {
            window.Close();
            _window = null;
            Drain();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        result.Metrics["working_set_mb"] = Environment.WorkingSet / (1024.0 * 1024.0);
    }

    private void Measure(PerfScenario scenario, PerfScenarioResult result, Window window, FrameworkElement content)
    {
        long start = Stopwatch.GetTimestamp();
        window.Show();
        WaitForFrames(window, 2, TimeSpan.FromSeconds(30));
        result.Metrics["first_frame_ms"] = Ms(Stopwatch.GetTimestamp() - start);

        // Frames: the scenario changes the view before each frame (from CompositionTarget.Rendering) and the harness
        // lays it out there, so the layout time is the scenario's own.
        var repetitions = new List<Dictionary<string, double>>();
        int frame = 0;
        RunFrames(scenario, ref frame, WarmupFrames, null);
        for (int r = 0; r < Repetitions; r++)
        {
            var metrics = new Dictionary<string, double>();
            RunFrames(scenario, ref frame, Frames, metrics);
            repetitions.Add(metrics);
        }

        foreach (string key in repetitions[0].Keys)
        {
            result.Metrics[key] = Median(repetitions.Select(m => m[key]));
        }

        // A full render of the view (RenderTargetBitmap): the renderer's cost without dirty regions or presentation.
        var bitmap = new RenderTargetBitmap(_results.Width, _results.Height, 96, 96, PixelFormats.Pbgra32);
        var times = new List<double>();
        for (int i = 0; i < BitmapRenders + 1; i++)
        {
            bitmap.Clear();
            long t = Stopwatch.GetTimestamp();
            bitmap.Render(content);
            if (i > 0)
            {
                times.Add(Ms(Stopwatch.GetTimestamp() - t));
            }
        }

        result.Metrics["full_render_ms"] = Median(times);
    }

    private void RunFrames(PerfScenario scenario, ref int frame, int count, Dictionary<string, double>? metrics)
    {
        var dispatcherFrame = new DispatcherFrame();
        var intervals = new List<double>(count);
        double uiTicks = 0;
        int done = 0;
        long last = 0;
        int startFrame = frame;
        var counters = _counters?.Read();
        var glyphs = _counters?.Glyphs();
        TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
        long allocated = GC.GetTotalAllocatedBytes(precise: false);
        int gen0 = GC.CollectionCount(0), gen2 = GC.CollectionCount(2);
        long wall = Stopwatch.GetTimestamp();

        void OnRendering(object? sender, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            if (last != 0)
            {
                intervals.Add(Ms(now - last));
            }

            last = now;
            if (done == count)
            {
                dispatcherFrame.Continue = false;
                return;
            }

            if (!scenario.Animated)
            {
                long t = Stopwatch.GetTimestamp();
                scenario.Step(startFrame + done);
                _window?.UpdateLayout();
                uiTicks += Stopwatch.GetTimestamp() - t;
            }

            done++;
        }

        CompositionTarget.Rendering += OnRendering;
        var timeout = new DispatcherTimer(TimeSpan.FromSeconds(60), DispatcherPriority.Send, (s, e) => dispatcherFrame.Continue = false, Dispatcher.CurrentDispatcher);
        timeout.Start();
        Dispatcher.PushFrame(dispatcherFrame);
        timeout.Stop();
        CompositionTarget.Rendering -= OnRendering;
        WaitForRenderer();
        frame += done;

        if (metrics is null)
        {
            return;
        }

        double wallMs = Ms(Stopwatch.GetTimestamp() - wall);
        int frames = Math.Max(1, done);
        metrics["frame_interval_ms"] = intervals.Count > 0 ? intervals.Average() : wallMs / frames;
        metrics["frame_interval_p95_ms"] = intervals.Count > 0 ? Percentile(intervals, 0.95) : wallMs / frames;
        metrics["cpu_ms_per_frame"] = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / frames;
        metrics["alloc_kb_per_frame"] = (GC.GetTotalAllocatedBytes(precise: false) - allocated) / 1024.0 / frames;
        metrics["gen0_per_100_frames"] = (GC.CollectionCount(0) - gen0) * 100.0 / frames;
        metrics["gen2_per_100_frames"] = (GC.CollectionCount(2) - gen2) * 100.0 / frames;
        if (!scenario.Animated)
        {
            metrics["ui_ms_per_frame"] = Ms((long)uiTicks) / frames;
        }

        if (_counters is not null && counters is { } before && glyphs is { } glyphsBefore)
        {
            var after = _counters.Read();
            long rendered = Math.Max(1, after.Frames - before.Frames);
            metrics["presented_fps"] = (after.Frames - before.Frames) * 1000.0 / wallMs;
            metrics["render_ms_per_frame"] = Ms(after.RenderTicks - before.RenderTicks) / rendered;
            metrics["present_ms_per_frame"] = Ms(after.PresentTicks - before.PresentTicks) / rendered;
            metrics["dirty_pct"] = after.PixelsPresented == before.PixelsPresented ? 0 : 100.0 * (after.PixelsRendered - before.PixelsRendered) / (after.PixelsPresented - before.PixelsPresented);
            var glyphsAfter = _counters.Glyphs();
            long lookups = (glyphsAfter.Hits - glyphsBefore.Hits) + (glyphsAfter.Misses - glyphsBefore.Misses);
            if (lookups > 0)
            {
                metrics["glyph_hit_pct"] = 100.0 * (glyphsAfter.Hits - glyphsBefore.Hits) / lookups;
            }
        }
    }

    private void RunLayout(PerfScenarioResult result)
    {
        var first = new List<double>();
        var relayout = new List<double>();
        for (int r = 0; r < Repetitions + 1; r++)
        {
            FrameworkElement root = LayoutBenchmark.Build();
            long t = Stopwatch.GetTimestamp();
            root.Measure(new Size(1200, double.PositiveInfinity));
            root.Arrange(new Rect(0, 0, 1200, root.DesiredSize.Height));
            double a = Ms(Stopwatch.GetTimestamp() - t);
            t = Stopwatch.GetTimestamp();
            root.Measure(new Size(900, double.PositiveInfinity));
            root.Arrange(new Rect(0, 0, 900, root.DesiredSize.Height));
            double b = Ms(Stopwatch.GetTimestamp() - t);
            if (r > 0)
            {
                first.Add(a);
                relayout.Add(b);
            }
        }

        result.Metrics["first_layout_ms"] = Median(first);
        result.Metrics["relayout_ms"] = Median(relayout);
    }

    /// <summary>Waits until the window has presented frames after showing (WPF raises ContentRendered after the first).</summary>
    private void WaitForFrames(Window window, int frames, TimeSpan timeout)
    {
        bool rendered = false;
        window.ContentRendered += (s, e) => rendered = true;
        var watch = Stopwatch.StartNew();
        while (!rendered && watch.Elapsed < timeout)
        {
            Drain();
        }

        WaitForRenderer();
    }

    private void WaitForRenderer()
    {
        // Lets the composition thread finish the frames already submitted.
        Drain();
        if (_counters is null)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        long frames = _counters.Read().Frames;
        while (watch.ElapsedMilliseconds < 2000)
        {
            System.Threading.Thread.Sleep(20);
            Drain();
            long now = _counters.Read().Frames;
            if (now == frames)
            {
                break;
            }

            frames = now;
        }
    }

    public static void Drain()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        if (sorted.Length == 0)
        {
            return 0;
        }

        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static double Percentile(List<double> values, double p)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        return sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
    }
}
