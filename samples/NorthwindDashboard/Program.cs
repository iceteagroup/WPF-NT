// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using NorthwindDashboard.Data;
using NorthwindDashboard.Dialogs;
using System.Windows.Media;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace NorthwindDashboard;

/// <summary>
/// Runs the dashboard in a real window (on the platform WPF NT selects: the OS's native backend, SDL3 on Wayland).
/// Options:
/// <list type="bullet">
/// <item><c>--size WxH</c>: the window size (default 1600x1000; 1024x768 is a tablet, 412x915 a phone in portrait;
/// the width chooses the Phone / Tablet / Default profile).</item>
/// <item><c>--view &lt;name&gt;</c>: starts on a view (Overview, Sales, Orders, Fulfillment, Products, Customers, Team).</item>
/// <item><c>--search &lt;query&gt;</c>: opens the search palette.</item>
/// <item><c>--rtl</c>: lays the dashboard out right to left (FlowDirection.RightToLeft on the main window).</item>
/// <item><c>--lang he|ar</c>: shows the shell's labels (brand caption, navigation, search) in Hebrew or Arabic, next to the
/// English data (a demonstration of mixed right-to-left and left-to-right text; use with <c>--rtl</c>).</item>
/// <item><c>--snapshot &lt;dir&gt;</c>: renders with the headless platform and saves every view (or the one of
/// <c>--view</c>) and the order dialog as &lt;dir&gt;/NN-View.png, at <c>--size</c>, or at the three reference sizes
/// into &lt;dir&gt;/desktop, &lt;dir&gt;/tablet and &lt;dir&gt;/phone when no size is given.</item>
/// <item><c>--perf &lt;file&gt;</c>: measures the first frame and the view switches (each view shown for the first time,
/// then again) and writes them as name=value lines (tests/WPF-NT/Perf, docs/PERFORMANCE.md).</item>
/// <item><c>--scale S</c>: with the headless platform (<c>WPFNT_PLATFORM=Headless</c>, <c>--snapshot</c>), windows of S
/// device pixels per logical unit (1.5 and 2.0 are Windows' 150% and 200%): <c>--size</c> stays in logical units, so
/// 1600x1000 at 2.0 is a window of 3200x2000 pixels (high-DPI measurements, docs/PERFORMANCE.md). Native backends take
/// the scale of the monitor.</item>
/// </list>
/// </summary>
public static class Program
{
    private static HeadlessPlatform s_headless;
    private static bool s_rtl;
    private static string s_lang;

    /// <summary>The private data an agent may read but not change: phone numbers, addresses, contacts, salaries.</summary>
    private static bool IsPrivate(string path)
        => path is not null && path.Split('.', '/').Last() is var name
            && (name.Contains("Phone", StringComparison.OrdinalIgnoreCase) || name.Contains("Address", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Contact", StringComparison.OrdinalIgnoreCase) || name.Contains("Salary", StringComparison.OrdinalIgnoreCase));

    [STAThread]
    public static int Main(string[] args)
    {
        // The live app formats for en-US (dates, currency).
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;

        // The Northwind data (a JSON resource, sorted and linked) loads on another core while WPF loads the theme and
        // the window, which needs it (docs/PERFORMANCE.md, "Startup"); the window waits for it if it is not done yet.
        ThreadPool.UnsafeQueueUserWorkItem(static _ => _ = NorthwindDatabase.Instance, null);

        if (Option(args, "--scale") is string scale)
        {
            // Read by the headless platform when it creates windows (WpfNt.Platform.Headless.HeadlessWindowing.Scale).
            Environment.SetEnvironmentVariable("WPFNT_HEADLESS_SCALE", scale);
        }

        string snapshot = Option(args, "--snapshot");
        s_rtl = Array.IndexOf(args, "--rtl") >= 0;
        s_lang = Option(args, "--lang");
        if (snapshot is not null)
        {
            s_headless = new HeadlessPlatform();
            App.OfflineMaps = true;
            WpfNt.Platform.PlatformServices.Use(s_headless);
        }
        else if (Option(args, "--perf") is not null)
        {
            // Measurements do not depend on the network (map tiles).
            App.OfflineMaps = true;
        }

        // MCP (docs/MCP.md, "Hooks"): when an agent drives the dashboard, every call is audited in the trace output (the
        // logs tool shows it), and the agent may not change the customers' and employees' private data. Enabled with
        // WPF_NT_MCP=1 (or a name).
        if (Environment.GetEnvironmentVariable("WPF_NT_MCP") is { Length: > 0 } mcp && mcp is not ("0" or "false" or "off"))
        {
            Application.EnableMcp(new McpOptions
            {
                Name = mcp is "1" or "true" or "on" ? null : mcp,
                BeforeCall = call =>
                {
                    if (call.Tool == "props_set" && IsPrivate(call.Arguments["path"]?.ToString())
                        || call.Tool == "invoke" && call.Arguments["action"]?.ToString() == "edit_cell" && IsPrivate(call.Arguments["arguments"]?["column"]?.ToString()))
                    {
                        call.Refuse("the dashboard does not let an agent change private data");
                    }
                },
                AfterCall = call => System.Diagnostics.Trace.WriteLine($"Northwind audit: MCP call #{call.CallId} from {call.Client}: {call.Tool} {call.Outcome} in "
                    + $"{call.Duration.TotalMilliseconds:0} ms" + (call.Error is null ? "" : " (" + call.Error + ")")),
            });
        }

        var app = new App();
        app.InitializeComponent();

        // The startup trace (WPFNT_TRACE_STARTUP=1, the startup_* metrics of --perf): the application's own steps.
        StartupTrace.Mark("app_resources");

        Size? size = null;
        if (Option(args, "--size") is string text && text.Split('x', 'X') is [string w, string h] &&
            int.TryParse(w, out int width) && int.TryParse(h, out int height))
        {
            size = new Size(width, height);
        }

        DashboardArea? view = Option(args, "--view") is string name && Enum.TryParse(name, true, out DashboardArea area) ? area : null;

        if (snapshot is not null)
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            return Snapshot(snapshot, size, view);
        }

        var window = new MainWindow { Width = size?.Width ?? 1600, Height = size?.Height ?? 1000, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        StartupTrace.Mark("main_window");
        if (s_rtl)
        {
            window.FlowDirection = FlowDirection.RightToLeft;
        }

        Localize(window, s_lang);
        if (view is DashboardArea start)
        {
            window.ShowView(start);
        }

        if (Option(args, "--search") is string query)
        {
            window.Loaded += (s, e) => window.Shell.OpenSearch(query);
        }

        if (Option(args, "--perf") is string perf)
        {
            window.ContentRendered += (s, e) => window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                Measure(window, perf);
                window.Close();
            }));
        }

        return app.Run(window);
    }

    // --lang: the shell's labels in Hebrew or Arabic (the views and the data stay in English).
    private static void Localize(MainWindow window, string lang)
    {
        string[] labels = lang switch
        {
            "he" => ["\u05E0\u05D5\u05E8\u05EA'\u05D5\u05D5\u05D9\u05E0\u05D3 \u00B7 \u05DC\u05D5\u05D7 \u05DE\u05DB\u05D9\u05E8\u05D5\u05EA", "\u05DC\u05D5\u05D7 \u05D1\u05E7\u05E8\u05D4", "\u05E1\u05E7\u05D9\u05E8\u05D4", "\u05DE\u05DB\u05D9\u05E8\u05D5\u05EA", "\u05D4\u05D6\u05DE\u05E0\u05D5\u05EA", "\u05DE\u05E9\u05DC\u05D5\u05D7\u05D9\u05DD", "\u05DE\u05D5\u05E6\u05E8\u05D9\u05DD", "\u05DC\u05E7\u05D5\u05D7\u05D5\u05EA", "\u05E6\u05D5\u05D5\u05EA", "\u05E0\u05EA\u05D5\u05E0\u05D9 Northwind", "\u05D7\u05D9\u05E4\u05D5\u05E9\u2026  Ctrl+K"],
            "ar" => ["\u0646\u0648\u0631\u062B\u0648\u064A\u0646\u062F \u00B7 \u0644\u0648\u062D\u0629 \u0627\u0644\u0645\u0628\u064A\u0639\u0627\u062A", "\u0644\u0648\u062D\u0629 \u0627\u0644\u0642\u064A\u0627\u062F\u0629", "\u0646\u0638\u0631\u0629 \u0639\u0627\u0645\u0629", "\u0627\u0644\u0645\u0628\u064A\u0639\u0627\u062A", "\u0627\u0644\u0637\u0644\u0628\u0627\u062A", "\u0627\u0644\u0634\u062D\u0646", "\u0627\u0644\u0645\u0646\u062A\u062C\u0627\u062A", "\u0627\u0644\u0639\u0645\u0644\u0627\u0621", "\u0627\u0644\u0641\u0631\u064A\u0642", "\u0628\u064A\u0627\u0646\u0627\u062A Northwind", "\u0628\u062D\u062B\u2026  Ctrl+K"],
            _ => null,
        };
        if (labels is null)
        {
            return;
        }

        window.brandCaption.Text = labels[0];
        window.navigationLabel.Text = labels[1];
        window.overviewButton.Content = labels[2];
        window.salesButton.Content = labels[3];
        window.ordersButton.Content = labels[4];
        window.fulfillmentButton.Content = labels[5];
        window.productsButton.Content = labels[6];
        window.customersButton.Content = labels[7];
        window.teamButton.Content = labels[8];
        window.sourceLabel.Text = labels[9];
        window.searchButton.Content = labels[10];
    }

    // --perf: the first frame and the view switches, timed to the last frame presented after each switch.
    private static void Measure(MainWindow window, string file)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var lines = new List<string>();
        void Add(string name, double value) => lines.Add(name + "=" + value.ToString("0.0", CultureInfo.InvariantCulture));
        WaitForFrames(0);
        Add("first_frame_ms", (DateTime.Now - process.StartTime).TotalMilliseconds);

        // Where the time to the first frame went (WpfNt.Platform.Diagnostics.StartupTrace, docs/PERFORMANCE.md):
        // startup_<step>_ms is a step's time (from the previous step's end; runtime: from the process start),
        // startup_<step>_at_ms when it ended, startup_work_<name>_ms work timed inside the steps (some of it on other
        // threads: the classification tables and the font index).
        double previous = 0;
        foreach ((string name, double ms) in StartupTrace.Marks)
        {
            Add($"startup_{name}_ms", ms - previous);
            Add($"startup_{name}_at_ms", ms);
            previous = ms;
        }

        foreach ((string name, double ms) in StartupTrace.Durations)
        {
            Add($"startup_work_{name}_ms", ms);
        }

        Add("startup_gc_collections", StartupTrace.GcCollections);

        // The window as shown (a screen smaller than --size makes it smaller, and its width chooses the layout profile:
        // on a 1024x768 screen the Tablet profile, with tooltips on the sidebar's buttons), and its scale.
        Matrix scale = PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice;
        Add("window_width_px", window.ActualWidth * scale.M11);
        Add("window_height_px", window.ActualHeight * scale.M22);
        Add("window_scale", scale.M11);
        lines.Add("window_profile=" + Controls.Responsive.ActiveProfile);
        // WPFNT_PERF_ONLY=whole: only the whole frames and the resize drag (profiling).
        if (Environment.GetEnvironmentVariable("WPFNT_PERF_ONLY") == "whole")
        {
            MeasureWholeFrames(window, lines);
            File.WriteAllLines(file, lines);
            return;
        }

        foreach (bool again in new[] { false, true })
        {
            var times = new List<double>();
            var layouts = new List<double>();
            var renders = new List<double>();
            foreach (DashboardArea area in Enum.GetValues<DashboardArea>().Skip(again ? 0 : 1).Append(DashboardArea.Overview).Distinct())
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp(), render = RenderStatistics.RenderTicks;
                window.ShowView(area);
                window.UpdateLayout();
                double layout = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                double ms = WaitForFrames(start);
                times.Add(ms);
                layouts.Add(layout);
                renders.Add((RenderStatistics.RenderTicks - render) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                Add($"switch_{(again ? "again" : "first")}_{area.ToString().ToLowerInvariant()}_ms", ms);
            }

            Add(again ? "switch_again_ms" : "switch_first_ms", times.Average());

            // Where the time goes: creating the view and its layout (UI thread, until UpdateLayout returns) and drawing
            // its frames (composition thread); the rest is recording render data and waiting for frames.
            Add(again ? "switch_again_layout_ms" : "switch_first_layout_ms", layouts.Average());
            Add(again ? "switch_again_render_ms" : "switch_first_render_ms", renders.Average());
        }

        MeasureWholeFrames(window, lines);
        MeasureInteractions(window, lines);

        GC.Collect();
        Add("working_set_mb", Environment.WorkingSet / (1024.0 * 1024.0));
        Add("managed_heap_mb", GC.GetTotalMemory(false) / (1024.0 * 1024.0));
        File.WriteAllLines(file, lines);
    }

    // --perf: what a whole frame costs (the first frame of a view, a resize, anything drawn whole), per view: the window is
    // resized by a logical unit and back, five times, and each step's whole frame is timed (the composition thread's time,
    // whole_<view>_render_ms, median; whole_<view>_step_ms, from the resize to the frame presented, layout included).
    // Then a resize drag: the window narrowed and widened again in 20 steps of 24 logical units (resize_*, through
    // Interact: input-to-frame latency, composition per frame, whole frames), as a user's resize drag does.
    // A step whose frame does not come within StepMissMilliseconds is given up and counted (whole_missed_steps,
    // resize_missed_steps): a size change that does not resize the window costs seconds, not minutes.
    private static void MeasureWholeFrames(MainWindow window, List<string> lines)
    {
        void Add(string key, double value) => lines.Add(key + "=" + value.ToString("0.0", CultureInfo.InvariantCulture));
        double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // The steps start from the size the window has, not from Width/Height as asked: a system limits a window to
        // its screen (Windows: the runner's 1024x768 screen makes 1600x1000 a 1028x749 client area), and a step from
        // the asked 1600 to 1599 would not change the window at all (no WM_SIZE, no frame).
        double width = window.ActualWidth, height = window.ActualHeight;
        window.Width = width;
        window.Height = height;
        var renders = new List<double>();
        var steps = new List<double>();
        int missed = 0;
        foreach (DashboardArea area in Enum.GetValues<DashboardArea>())
        {
            window.ShowView(area);
            WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
            var viewRenders = new List<double>();
            var viewSteps = new List<double>();
            for (int i = 0; i < 10; i++)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                window.Width = i % 2 == 0 ? width - 1 : width;
                if (!TryWaitForFrames(start, StepMissMilliseconds, out _))
                {
                    missed++;
                }

                IReadOnlyList<FrameRecord> frames = RenderStatistics.FramesSince(start);
                if (frames.Count == 0)
                {
                    continue;
                }

                int main = frames.OrderByDescending(f => (long)f.Width * f.Height).First().Window;
                foreach (FrameRecord frame in frames)
                {
                    if (frame.Window == main && frame.Full is not null)
                    {
                        viewRenders.Add(Ms(frame.RenderTicks));
                    }
                }

                long first = frames.Where(f => f.Window == main).Select(f => f.Timestamp).DefaultIfEmpty(0).Min();
                if (first > 0)
                {
                    viewSteps.Add(Ms(first - start));
                }
            }

            viewRenders.Sort();
            viewSteps.Sort();
            string name = area.ToString().ToLowerInvariant();
            if (viewRenders.Count > 0)
            {
                Add($"whole_{name}_render_ms", viewRenders[viewRenders.Count / 2]);
                renders.Add(viewRenders[viewRenders.Count / 2]);
            }

            if (viewSteps.Count > 0)
            {
                Add($"whole_{name}_step_ms", viewSteps[viewSteps.Count / 2]);
                steps.Add(viewSteps[viewSteps.Count / 2]);
            }
        }

        Add("whole_render_ms", renders.Count == 0 ? 0 : renders.Average());
        Add("whole_step_ms", steps.Count == 0 ? 0 : steps.Average());
        Add("whole_missed_steps", missed);

        window.ShowView(DashboardArea.Overview);
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
        Interact(lines, "resize", 20, i =>
        {
            double delta = 24 * (i < 10 ? i + 1 : 19 - i);
            window.Width = width - delta;
            window.Height = height - (delta / 2);
        }, StepMissMilliseconds);

        window.Width = width;
        window.Height = height;
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp(), StepMissMilliseconds);

        if (OperatingSystem.IsWindows() && WpfNt.Platform.PlatformServices.Current is not HeadlessPlatform && GetActiveWindow() is var hwnd && hwnd != IntPtr.Zero)
        {
            // The same drag inside Windows' sizing loop (WM_ENTERSIZEMOVE to WM_EXITSIZEMOVE, as a border drag): each
            // step renders and presents its frame before the size change returns (resize_live_*).
            SendMessage(hwnd, 0x0231, IntPtr.Zero, IntPtr.Zero);
            Interact(lines, "resize_live", 20, i =>
            {
                double delta = 24 * (i < 10 ? i + 1 : 19 - i);
                window.Width = width - delta;
                window.Height = height - (delta / 2);
            }, StepMissMilliseconds);
            SendMessage(hwnd, 0x0232, IntPtr.Zero, IntPtr.Zero);
            window.Width = width;
            window.Height = height;
            WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp(), StepMissMilliseconds);
        }
    }

    // How long a resize step waits for its first frame before it is counted as missed.
    private const int StepMissMilliseconds = 3000;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static extern IntPtr GetActiveWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    // --perf: interactions as a user makes them, through the window's input (device pixels, the platform's path):
    // hovering the sidebar, selecting rows of the orders grid and scrolling it with the wheel. For each, the latency
    // from the input to the first frame that shows it, and the render time and redrawn area of the frames.
    private static void MeasureInteractions(MainWindow window, List<string> lines)
    {
        var client = (IPlatformWindowClient)PresentationSource.FromVisual(window);
        Matrix toDevice = PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice;
        Point Device(FrameworkElement element, double x, double y) => toDevice.Transform(element.TransformToAncestor(window).Transform(new Point(x, y)));
        // On a native backend the system's cursor is where the injected pointer is: otherwise the system reports the real
        // cursor (left wherever it was, often in the window) between the injected moves, and hover and drags follow both
        // (on Windows, a second frame per input and the dragged card jumping back and forth).
        bool nativeCursor = OperatingSystem.IsWindows() && WpfNt.Platform.PlatformServices.Current is not HeadlessPlatform;
        Point origin = nativeCursor ? window.PointToScreen(new Point(0, 0)) : default;
        void Pointer(PointerEventKind kind, Point p, PointerButton button = PointerButton.None, double wheel = 0)
        {
            if (nativeCursor)
            {
                SetCursorPos((int)Math.Round(origin.X + p.X), (int)Math.Round(origin.Y + p.Y));
            }

            client.OnPointer(new PointerEvent(kind, p.X, p.Y, button, kind is PointerEventKind.ButtonDown or PointerEventKind.ButtonUp ? 1 : 0, 0, wheel, KeyModifiers.None, Environment.TickCount));
        }

        window.ShowView(DashboardArea.Overview);
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());

        var buttons = new[] { window.overviewButton, window.salesButton, window.ordersButton, window.fulfillmentButton, window.productsButton, window.customersButton, window.teamButton };

        // The pointer starts on the last button, as the cycle leaves it: the first step onto the first button (the
        // selected view's, which shows no hover of its own) then ends the last one's hover, as every later round does.
        // From elsewhere that step showed nothing new, and its first frame was the button's tooltip a second later
        // (the Tablet profile's icon rail), counted as its latency (latency_max_ms of about 1040 ms on Windows).
        Pointer(PointerEventKind.Move, Device(window.teamButton, window.teamButton.ActualWidth / 2, window.teamButton.ActualHeight / 2));
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
        Interact(lines, "hover_sidebar", 28, i =>
        {
            System.Windows.Controls.Button button = buttons[i % buttons.Length];
            Pointer(PointerEventKind.Move, Device(button, button.ActualWidth / 2, button.ActualHeight / 2));
        });

        // Pointer moves faster than frames (a 250 Hz mouse sweeping the sidebar): input is handled as it comes and
        // frames follow at the renderer's pace (interlocked presentation), so the last frame shows the last move soon.
        long frames = RenderStatistics.Frames;
        long last = 0;
        var burstCounters = Counters.Take();
        long burstStart = System.Diagnostics.Stopwatch.GetTimestamp();
        TraceStart("hover_burst");
        for (int i = 0; i < 60; i++)
        {
            System.Windows.Controls.Button button = buttons[(i / 3) % buttons.Length];
            last = System.Diagnostics.Stopwatch.GetTimestamp();
            Pointer(PointerEventKind.Move, Device(button, 10 + (i % 3 * 20), button.ActualHeight / 2));
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(4);
        }

        WaitForFrames(last);
        lines.Add("hover_burst_inputs=60.0");
        lines.Add("hover_burst_frames=" + (RenderStatistics.Frames - frames).ToString("0.0", CultureInfo.InvariantCulture));
        lines.Add("hover_burst_settle_ms=" + (Math.Max(0, RenderStatistics.LastPresentTimestamp - last) * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("0.0", CultureInfo.InvariantCulture));
        Breakdown(lines, "hover_burst", burstStart, 60, burstCounters);

        // Away from the sidebar, so it shows no hover in the next measurements.
        Pointer(PointerEventKind.Move, Device(window.contentPanel, 1, 1));
        window.ShowView(DashboardArea.Orders);
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
        if (Find<System.Windows.Controls.Control>(window, c => c.Name == "ordersGrid") is not { } grid)
        {
            return;
        }

        // RowHeight 54 and ColumnHeaderHeight 40 (OrdersView.xaml): the centers of the first rows.
        Interact(lines, "datagrid_select", 16, i =>
        {
            Point p = Device(grid, Math.Min(260, grid.ActualWidth / 2), 40 + (54 * ((i % 8) + 0.5)));
            Pointer(PointerEventKind.Move, p);
            Pointer(PointerEventKind.ButtonDown, p, PointerButton.Left);
            Pointer(PointerEventKind.ButtonUp, p, PointerButton.Left);
        });

        Interact(lines, "datagrid_scroll", 20, i =>
        {
            Point p = Device(grid, grid.ActualWidth / 2, grid.ActualHeight / 2);
            Pointer(PointerEventKind.Wheel, p, wheel: i < 10 ? -1 : 1);
        });

        // Continuous scrolling: 30 wheel notches 16 ms apart (a wheel spun), down then up, input handled as it comes
        // and frames at the renderer's pace; then a touch fling of the grid (panning enabled, inertia).
        Point center = Device(grid, grid.ActualWidth / 2, grid.ActualHeight / 2);
        Burst(lines, "datagrid_wheel_burst", 30, i => Pointer(PointerEventKind.Wheel, center, wheel: i < 15 ? -1 : 1));
        if (Find<System.Windows.Controls.ScrollViewer>(grid, _ => true) is { } gridViewer)
        {
            // A touch screen has no pointer hovering the grid.
            Pointer(PointerEventKind.Move, Device(window.contentPanel, 1, 1));
            gridViewer.PanningMode = System.Windows.Controls.PanningMode.VerticalOnly;
            if (Environment.GetEnvironmentVariable("WPFNT_TRACE_SCROLL") is not null)
            {
                gridViewer.AddHandler(UIElement.ManipulationInertiaStartingEvent, new EventHandler<System.Windows.Input.ManipulationInertiaStartingEventArgs>((s, e) =>
                    TraceOutput.WriteLine($"[perf] inertia from {e.InitialVelocities.LinearVelocity}")), true);
                gridViewer.AddHandler(UIElement.ManipulationDeltaEvent, new EventHandler<System.Windows.Input.ManipulationDeltaEventArgs>((s, e) =>
                    TraceOutput.WriteLine($"[perf] delta {e.DeltaManipulation.Translation.Y:0.0} inertial {e.IsInertial} at {Environment.TickCount % 100000}")), true);
            }

            bool manipulating = false;
            gridViewer.ManipulationStarted += (s, e) => manipulating = true;
            gridViewer.AddHandler(UIElement.ManipulationCompletedEvent, new EventHandler<System.Windows.Input.ManipulationCompletedEventArgs>((s, e) => manipulating = false), true);
            var touch = (IPlatformWindowClient)PresentationSource.FromVisual(window);
            void Touch(TouchEventKind kind, double y) => touch.OnTouch(new TouchEvent(kind, 1, center.X, y, true, Environment.TickCount));
            double below = Math.Min(250, (Device(grid, 0, grid.ActualHeight).Y - center.Y) - 20);
            Burst(lines, "datagrid_fling", 8, i =>
            {
                // Down, six quick moves upwards (40 device pixels per 8 ms), up while moving: the grid keeps moving. The
                // finger goes down on the rows (the Tablet profile's grid is shorter than 500 pixels).
                if (i == 0)
                {
                    Touch(TouchEventKind.Down, center.Y + below);
                }
                else if (i < 7)
                {
                    Touch(TouchEventKind.Move, center.Y + below - (i * 40));
                }
                else
                {
                    Touch(TouchEventKind.Up, center.Y + below - (6 * 40));
                }
            }, interval: 8, busy: () => manipulating);
            if (Environment.GetEnvironmentVariable("WPFNT_TRACE_SCROLL") is not null)
            {
                TraceOutput.WriteLine($"[perf] fling ended at offset {gridViewer.VerticalOffset}");
            }

            gridViewer.ScrollToVerticalOffset(0);
            WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
        }

        // Dragging a card of the fulfillment board across the next lane and back (each step a pointer move).
        window.ShowView(DashboardArea.Fulfillment);
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
        if (Find<FrameworkElement>(window, c => c.Name == "kanbanBoard") is not { } board ||
            board.GetType().GetProperty("DataSource")?.GetValue(board) is not System.Collections.IEnumerable cards ||
            cards.Cast<object>().FirstOrDefault() is not { } card ||
            board.GetType().GetMethod("GetCardBounds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(board, [card]) is not Rect bounds || bounds.IsEmpty)
        {
            return;
        }

        Point start = new(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        Pointer(PointerEventKind.Move, Device(board, start.X, start.Y));
        Pointer(PointerEventKind.ButtonDown, Device(board, start.X, start.Y), PointerButton.Left);
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
        Interact(lines, "kanban_drag", 24, i =>
        {
            double dx = (i < 12 ? i + 1 : 24 - i) * 20;
            Pointer(PointerEventKind.Move, Device(board, start.X + dx, start.Y + (dx / 4)));
        });

        Pointer(PointerEventKind.ButtonUp, Device(board, start.X, start.Y), PointerButton.Left);
        WaitForFrames(System.Diagnostics.Stopwatch.GetTimestamp());
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static extern bool SetCursorPos(int x, int y);

    private static T Find<T>(DependencyObject parent, Func<T, bool> match) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T t && match(t))
            {
                return t;
            }

            if (Find(child, match) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // Runs the steps of an interaction, each followed by the frames it causes, and records name_* measurements.
    // A step whose first frame does not come within missMilliseconds is counted (missed_steps) and left out of settle_ms.
    private static void Interact(List<string> lines, string name, int steps, Action<int> step, int missMilliseconds = WaitMilliseconds)
    {
        void Add(string key, double value) => lines.Add($"{name}_{key}=" + value.ToString("0.0", CultureInfo.InvariantCulture));
        double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long frames = RenderStatistics.Frames, full = RenderStatistics.FullFrames, render = RenderStatistics.RenderTicks;
        long present = RenderStatistics.PresentTicks, pixels = RenderStatistics.PixelsRendered, area = RenderStatistics.PixelsPresented;
        long allocated = RenderStatistics.RenderAllocatedBytes, layerFrames = RenderStatistics.ScrollLayerFrames;
        long untracked = RenderStatistics.FullFramesFor(FullFrameReason.Untracked), resized = RenderStatistics.FullFramesFor(FullFrameReason.Resized);
        long large = RenderStatistics.FullFramesFor(FullFrameReason.Large);
        int collections = GC.CollectionCount(0);
        var latencies = new List<double>();
        var settles = new List<double>();
        var counters = Counters.Take();
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        TraceStart(name);

        var starts = new List<long>();
        int missed = 0;
        for (int i = 0; i < steps; i++)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            starts.Add(start);
            step(i);
            if (TryWaitForFrames(start, missMilliseconds, out double settle))
            {
                settles.Add(settle);
            }
            else
            {
                missed++;
            }

            long first = RenderStatistics.FirstPresentAfter(start);
            if (first > 0)
            {
                latencies.Add(Ms(first - start));
            }
        }

        // The latency of what the main window shows: a step that changes nothing there (the pointer onto the
        // selected button) has no first frame of its own, and the first frame after it can be a tooltip shown a
        // second later (the Tablet profile's sidebar): latency_max_ms counts it, main_latency_max_ms does not.
        IReadOnlyList<FrameRecord> stepFrames = RenderStatistics.FramesSince(begin);
        int mainWindow = stepFrames.Count == 0 ? -1 : stepFrames.OrderByDescending(f => (long)f.Width * f.Height).First().Window;
        var mainLatencies = new List<double>();
        for (int i = 0; i < starts.Count; i++)
        {
            long end = i + 1 < starts.Count ? starts[i + 1] : long.MaxValue;
            long mainFirst = stepFrames.Where(f => f.Window == mainWindow && f.Timestamp > starts[i] && f.Timestamp < end).Select(f => f.Timestamp).DefaultIfEmpty(0).Min();
            long anyFirst = stepFrames.Where(f => f.Timestamp > starts[i] && f.Timestamp < end).Select(f => f.Timestamp).DefaultIfEmpty(0).Min();
            if (mainFirst > 0)
            {
                mainLatencies.Add(Ms(mainFirst - starts[i]));
            }

            if (RenderStatistics.TraceRender || Environment.GetEnvironmentVariable("WPFNT_TRACE_SCROLL") is not null)
            {
                TraceOutput.WriteLine($"[perf] {name} step {i}: first frame {(anyFirst > 0 ? $"{Ms(anyFirst - starts[i]):0.0} ms" : "none")}, of the main window {(mainFirst > 0 ? $"{Ms(mainFirst - starts[i]):0.0} ms" : "none")}");
            }
        }

        mainLatencies.Sort();

        long count = RenderStatistics.Frames - frames;
        latencies.Sort();
        Add("latency_ms", latencies.Count == 0 ? 0 : latencies[latencies.Count / 2]);
        Add("latency_max_ms", latencies.Count == 0 ? 0 : latencies[^1]);
        Add("main_latency_ms", mainLatencies.Count == 0 ? 0 : mainLatencies[mainLatencies.Count / 2]);
        Add("main_latency_max_ms", mainLatencies.Count == 0 ? 0 : mainLatencies[^1]);
        Add("steps_without_main_frame", starts.Count - mainLatencies.Count);
        Add("missed_steps", missed);

        // Input to the last frame it caused (all of its changes shown, e.g. the scroll and the hover change it brings).
        settles.Sort();
        Add("settle_ms", settles.Count == 0 ? 0 : settles[settles.Count / 2]);
        Add("frames", count);
        Add("full_frames", RenderStatistics.FullFrames - full);
        Add("frame_render_ms", count == 0 ? 0 : Ms(RenderStatistics.RenderTicks - render) / count);
        Add("frame_present_ms", count == 0 ? 0 : Ms(RenderStatistics.PresentTicks - present) / count);
        Add("render_alloc_kb", count == 0 ? 0 : (RenderStatistics.RenderAllocatedBytes - allocated) / 1024.0 / count);
        Add("gen0_collections", GC.CollectionCount(0) - collections);
        Add("redrawn_percent", RenderStatistics.PixelsPresented == area ? 0 : 100.0 * (RenderStatistics.PixelsRendered - pixels) / (RenderStatistics.PixelsPresented - area));
        Add("layer_frames", RenderStatistics.ScrollLayerFrames - layerFrames);

        // Why frames were drawn whole, and the average size of the windows presented (a small window that redraws
        // whole, a popup, shows as frames with a small area).
        Add("full_untracked", RenderStatistics.FullFramesFor(FullFrameReason.Untracked) - untracked);
        Add("full_resized", RenderStatistics.FullFramesFor(FullFrameReason.Resized) - resized);
        Add("full_large", RenderStatistics.FullFramesFor(FullFrameReason.Large) - large);
        Add("frame_area_kpx", count == 0 ? 0 : (RenderStatistics.PixelsPresented - area) / 1000.0 / count);
        Breakdown(lines, name, begin, steps, counters);
    }

    // Prints a [perf] marker to standard error when frames or scrolls are traced (WPFNT_TRACE_RENDER, WPFNT_TRACE_SCROLL).
    private static void TraceStart(string name)
    {
        if (RenderStatistics.TraceRender || Environment.GetEnvironmentVariable("WPFNT_TRACE_SCROLL") is not null)
        {
            TraceOutput.WriteLine($"[perf] {name}");
        }
    }

    // The counters an interaction reports as differences (Breakdown).
    private readonly record struct Counters(long[] Reasons, long[] Releases, long[] Events, long Candidates, long Scrolled, long Invalidations, long CacheRenders, long CacheComposites)
    {
        internal static Counters Take() => new(
            Enum.GetValues<FullFrameReason>().Select(RenderStatistics.FullFramesFor).ToArray(),
            Enum.GetValues<ScrollLayerRelease>().Select(RenderStatistics.ScrollLayerReleasesFor).ToArray(),
            Enum.GetValues<WindowEvent>().Select(RenderStatistics.WindowEventsFor).ToArray(),
            RenderStatistics.ScrollCandidateFrames,
            RenderStatistics.ScrolledFrames,
            RenderStatistics.ScrollLayerInvalidations,
            RenderStatistics.BitmapCacheRenders,
            RenderStatistics.BitmapCacheComposites);
    }

    // Where an interaction's frames came from: the main window's frames per input step and those of other windows (popups,
    // a closed popup's target), every reason for whole frames, scrolls that shifted pixels or were drawn without the
    // shift, scroll layers released (by reason) or unpainted, bitmap caches rendered and composited, and the window events
    // (resizes, exposes, visibility changes) the platform reported.
    private static void Breakdown(List<string> lines, string name, long begin, int steps, Counters before)
    {
        void Add(string key, double value) => lines.Add($"{name}_{key}=" + value.ToString("0.0", CultureInfo.InvariantCulture));
        string Key(string text) => string.Concat(text.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
        Counters after = Counters.Take();
        IReadOnlyList<FrameRecord> frames = RenderStatistics.FramesSince(begin);

        // The main window is the largest one that presented frames.
        int main = frames.Count == 0 ? -1 : frames.OrderByDescending(f => (long)f.Width * f.Height).First().Window;
        int mainFrames = frames.Count(f => f.Window == main);
        Add("main_frames", mainFrames);
        Add("main_frames_per_step", steps == 0 ? 0 : (double)mainFrames / steps);
        Add("other_window_frames", frames.Count - mainFrames);
        Add("windows", frames.Select(f => f.Window).Distinct().Count());
        Add("main_full_frames", frames.Count(f => f.Window == main && f.Full is not null));
        FullFrameReason[] reasons = Enum.GetValues<FullFrameReason>();
        for (int i = 0; i < reasons.Length; i++)
        {
            if (reasons[i] is not (FullFrameReason.Untracked or FullFrameReason.Resized or FullFrameReason.Large))
            {
                Add("full_" + Key(reasons[i].ToString()), after.Reasons[i] - before.Reasons[i]);
            }
        }

        Add("scroll_candidates", after.Candidates - before.Candidates);
        Add("scrolled_frames", after.Scrolled - before.Scrolled);
        Add("layer_unpainted", after.Invalidations - before.Invalidations);
        ScrollLayerRelease[] releases = Enum.GetValues<ScrollLayerRelease>();
        for (int i = 0; i < releases.Length; i++)
        {
            Add("layer_released_" + Key(releases[i].ToString()), after.Releases[i] - before.Releases[i]);
        }

        Add("cache_renders", after.CacheRenders - before.CacheRenders);
        Add("cache_composites", after.CacheComposites - before.CacheComposites);
        WindowEvent[] events = Enum.GetValues<WindowEvent>();
        for (int i = 0; i < events.Length; i++)
        {
            Add("window_" + Key(events[i].ToString()), after.Events[i] - before.Events[i]);
        }
    }

    // Inputs at a fixed interval, handled as they come (frames follow at the renderer's pace), then the frames until they
    // stop (an inertial fling runs on): frames, the time from the first input to the last frame, the composition thread's
    // time per frame, the redrawn share, and what the scroll layer gave (frames that copied from it, the share of the
    // pixels it gave among those redrawn or copied, the bands painted at idle and their time).
    private static void Burst(List<string> lines, string name, int steps, Action<int> step, int interval = 16, Func<bool> busy = null)
    {
        void Add(string key, double value) => lines.Add($"{name}_{key}=" + value.ToString("0.0", CultureInfo.InvariantCulture));
        double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        // A pause first (as a user makes one): pending work is done, scroll layers are painted ahead.
        for (var pause = System.Diagnostics.Stopwatch.StartNew(); pause.ElapsedMilliseconds < 500;)
        {
            var idle = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => idle.Continue = false));
            Dispatcher.PushFrame(idle);
            Thread.Sleep(15);
        }

        long frames = RenderStatistics.Frames, full = RenderStatistics.FullFrames, render = RenderStatistics.RenderTicks;
        long pixels = RenderStatistics.PixelsRendered, area = RenderStatistics.PixelsPresented;
        long layerFrames = RenderStatistics.ScrollLayerFrames, layerPixels = RenderStatistics.ScrollLayerPixels;
        long bands = RenderStatistics.ScrollLayerBands, bandTicks = RenderStatistics.ScrollLayerBandTicks;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var latencies = new List<double>();
        var inputs = new List<long>();
        var counters = Counters.Take();
        TraceStart(name);

        for (int i = 0; i < steps; i++)
        {
            long at = System.Diagnostics.Stopwatch.GetTimestamp();
            inputs.Add(at);
            step(i);
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            while (Ms(System.Diagnostics.Stopwatch.GetTimestamp() - at) < interval)
            {
                frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(1);
            }
        }

        for (var running = System.Diagnostics.Stopwatch.StartNew(); busy?.Invoke() == true && running.ElapsedMilliseconds < 10000;)
        {
            // An inertial motion runs on (its frames can be further apart than WaitForFrames waits).
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }

        WaitForFrames(start);
        foreach (long at in inputs)
        {
            long first = RenderStatistics.FirstPresentAfter(at);
            if (first > 0)
            {
                latencies.Add(Ms(first - at));
            }
        }

        long count = RenderStatistics.Frames - frames;
        latencies.Sort();
        long redrawn = RenderStatistics.PixelsRendered - pixels, copied = RenderStatistics.ScrollLayerPixels - layerPixels;
        Add("frames", count);
        Add("full_frames", RenderStatistics.FullFrames - full);
        Add("duration_ms", Ms(RenderStatistics.LastPresentTimestamp - start));
        Add("latency_ms", latencies.Count == 0 ? 0 : latencies[latencies.Count / 2]);
        Add("frame_render_ms", count == 0 ? 0 : Ms(RenderStatistics.RenderTicks - render) / count);
        Add("redrawn_percent", RenderStatistics.PixelsPresented == area ? 0 : 100.0 * redrawn / (RenderStatistics.PixelsPresented - area));
        Add("layer_frames", RenderStatistics.ScrollLayerFrames - layerFrames);
        Add("layer_percent", redrawn + copied == 0 ? 0 : 100.0 * copied / (redrawn + copied));
        Add("layer_bands", RenderStatistics.ScrollLayerBands - bands);
        Add("layer_band_ms", Ms(RenderStatistics.ScrollLayerBandTicks - bandTicks));
        Breakdown(lines, name, start, steps, counters);
    }

    // How long WaitForFrames processes work at most.
    private const int WaitMilliseconds = 10000;

    // Processes pending work until frames stop coming; returns the milliseconds from start to the last frame presented.
    private static double WaitForFrames(long start, int missMilliseconds = WaitMilliseconds)
    {
        TryWaitForFrames(start, missMilliseconds, out double ms);
        return ms;
    }

    // As WaitForFrames; false when no frame was presented after start within missMilliseconds (given up then).
    private static bool TryWaitForFrames(long start, int missMilliseconds, out double ms)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long frames = -1;
        int quiet = 0;
        bool presented = false;
        while (watch.ElapsedMilliseconds < WaitMilliseconds)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            long now = WpfNt.Platform.Diagnostics.RenderStatistics.Frames;
            presented = WpfNt.Platform.Diagnostics.RenderStatistics.LastPresentTimestamp > start;
            quiet = now == frames && presented ? quiet + 1 : 0;
            if (quiet >= 3 || (!presented && watch.ElapsedMilliseconds >= missMilliseconds))
            {
                break;
            }

            frames = now;
            Thread.Sleep(15);
        }

        ms = (WpfNt.Platform.Diagnostics.RenderStatistics.LastPresentTimestamp - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return presented;
    }

    private static string Option(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    // Shows the main window at each size, every view (or one), and the order dialog of the most recent order.
    private static int Snapshot(string directory, Size? size, DashboardArea? only)
    {
        var sizes = size is Size s
            ? new[] { (Folder: directory, Size: s) }
            : new[] { (Folder: Path.Combine(directory, "desktop"), Size: new Size(1600, 1000)), (Folder: Path.Combine(directory, "tablet"), Size: new Size(1024, 768)), (Folder: Path.Combine(directory, "phone"), Size: new Size(412, 915)) };

        var window = new MainWindow { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = 0, Top = 0, Width = sizes[0].Size.Width, Height = sizes[0].Size.Height };
        if (s_rtl)
        {
            window.FlowDirection = FlowDirection.RightToLeft;
        }

        Localize(window, s_lang);
        window.Show();
        HeadlessWindow main = s_headless.HeadlessWindows.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        foreach (var (folder, client) in sizes)
        {
            Directory.CreateDirectory(folder);
            // Setting Width/Height of a shown window does not resize the headless platform window (WPF NT), so the
            // platform window is resized the way a user resizes it, and WPF follows.
            window.Width = client.Width;
            window.Height = client.Height;
            main.Resize(client.Width, client.Height);
            Settle(300);
            int index = 1;
            foreach (DashboardArea area in Enum.GetValues<DashboardArea>())
            {
                if (only is DashboardArea one && one != area)
                {
                    index++;
                    continue;
                }

                window.ShowView(area);
                Settle(300);
                if (Environment.GetEnvironmentVariable("NW_DEBUG") is not null)
                {
                    Dump(window.CurrentView);
                }

                Save(main, Path.Combine(folder, $"{index++:00}-{area}.png"));
            }

            if (only is null or DashboardArea.Orders)
            {
                window.ShowView(DashboardArea.Orders);
                Settle(100);
                var order = window.Dashboard.Database.Orders[^1];
                OrderDialog dialog = OrderDialog.Create(window, window.Dashboard, order);
                dialog.Show();
                Settle(300);
                HeadlessWindow popup = s_headless.HeadlessWindows.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel && w != main);
                SaveComposite(main, popup, Path.Combine(folder, "08-OrderDialog.png"));
                dialog.Close();
                Settle(100);
            }
        }

        if (Environment.GetEnvironmentVariable("NW_SNAPSHOT_EXTRAS") is not null)
        {
            Extras(window, main, directory);
        }

        window.Close();
        return 0;
    }

    // NW_SNAPSHOT_EXTRAS=1: interaction checks through the headless input (x-*.png): navigation by clicking the
    // sidebar, the period selector, the search palette (Ctrl+K and typing), drill-down to a customer, the order
    // search, the Phone drawer, and the profile switches Default → Tablet → Phone → Default by resizing.
    private static void Extras(MainWindow window, HeadlessWindow main, string directory)
    {
        void Shot(string name)
        {
            Settle(300);
            SaveWithPopups(main, Path.Combine(directory, "x-" + name + ".png"));
        }

        void Resize(int width, int height)
        {
            window.Width = width;
            window.Height = height;
            try
            {
                main.Resize(width, height);
            }
            catch (NullReferenceException ex) when (ex.StackTrace?.Contains("Popup.PopupSecurityHelper", StringComparison.Ordinal) == true)
            {
                // WPF NT: the closed search palette's popup is still measured (see App).
                TraceOutput.WriteLine("Ignored: WPF NT measured a closed popup during a resize.");
            }

            Settle(300);
        }

        Point Center(FrameworkElement element) =>
            element.TransformToAncestor(window).Transform(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

        Resize(1600, 1000);
        window.ShowView(DashboardArea.Overview);
        Settle(200);

        // Click "Sales" in the sidebar, then "30D" in the period selector.
        Point sales = Center(window.salesButton);
        main.Click(sales.X, sales.Y);
        Settle(200);
        Point p30 = window.periodSelector.TransformToAncestor(window).Transform(new Point(window.periodSelector.ActualWidth / 10, window.periodSelector.ActualHeight / 2));
        main.Click(p30.X, p30.Y);
        Shot("sales-30d-clicked");
        Console.WriteLine($"period: selector {window.periodSelector.SelectedIndex}, shell {window.Shell.PeriodIndex}, {window.Dashboard.Period.Kind}");
        window.Shell.PeriodIndex = (int)PeriodKind.YearToDate;

        // Ctrl+K and typing a query.
        main.Key(0x4B, KeyModifiers.Control);
        Settle(200);
        main.Type("cha");
        Shot("palette-cha");
        main.Key(0x1B);
        Settle(100);
        Console.WriteLine($"palette open after Escape: {window.Palette.IsOpen}");
        window.Palette.Hide();
        Settle(100);

        // Drill-down: a customer from the palette's records, and the orders of a customer.
        window.Dashboard.Navigate(DashboardArea.Customers, window.Dashboard.Database.FindCustomer("ERNSH"));
        Shot("customers-selected");
        window.Dashboard.Navigate(DashboardArea.Orders, window.Dashboard.Database.FindCustomer("ERNSH"));
        Shot("orders-of-customer");

        // Profile switches by resizing the window, on the Orders view.
        int step = 0;
        foreach ((int w, int h) in new[] { (1024, 768), (412, 915), (1600, 1000) })
        {
            Resize(w, h);
            Shot($"orders-{++step}-{w}x{h}-{Controls.Responsive.ActiveProfile}");
        }

        // The Phone drawer.
        Resize(412, 915);
        window.ShowView(DashboardArea.Overview);
        window.OpenMenu();
        Shot("phone-drawer");
        Resize(1600, 1000);
        Shot("back-to-default");
    }

    // NW_DEBUG: the column widths of the view's grids.
    private static void Dump(DependencyObject element)
    {
        if (element is System.Windows.Controls.DataGrid grid)
        {
            Console.WriteLine($"DataGrid {grid.Name} {grid.ActualWidth:0}x{grid.ActualHeight:0}: " + string.Join(", ", grid.Columns.Select(c => $"{c.Header}={c.Width}/{c.ActualWidth:0} d={c.Width.DesiredValue} v={c.Width.DisplayValue}")));
        }

        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
        {
            Dump(System.Windows.Media.VisualTreeHelper.GetChild(element, i));
        }
    }

    // Saves premultiplied BGRA pixels as a PNG with WPF's encoder.
    private static void SavePng(string path, byte[] premultipliedBgra, int width, int height)
    {
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, premultipliedBgra, width * 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }

    private static void Save(HeadlessWindow window, string path)
    {
        (byte[] pixels, int width, int height) = window.GetFrame() ?? throw new InvalidOperationException("The window has not presented a frame.");
        SavePng(path, pixels, width, height);
        Console.WriteLine(path);
    }

    // The main window with its open popups (the search palette, menus) drawn over it.
    private static void SaveWithPopups(HeadlessWindow main, string path)
    {
        (byte[] back, int width, int height) = main.GetFrame().Value;
        byte[] result = (byte[])back.Clone();
        foreach (HeadlessWindow popup in s_headless.HeadlessWindows.Windows.Where(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible))
        {
            if (popup.GetFrame() is not (byte[] top, int dw, int dh))
            {
                continue;
            }

            int ox = popup.ScreenPosition.X - main.ScreenPosition.X, oy = popup.ScreenPosition.Y - main.ScreenPosition.Y;
            for (int y = 0; y < dh; y++)
            {
                for (int x = 0; x < dw; x++)
                {
                    int tx = ox + x, ty = oy + y;
                    if (tx < 0 || ty < 0 || tx >= width || ty >= height)
                    {
                        continue;
                    }

                    int si = ((y * dw) + x) * 4, di = ((ty * width) + tx) * 4;
                    double a = top[si + 3] / 255.0;
                    for (int k = 0; k < 4; k++)
                    {
                        result[di + k] = (byte)Math.Min(255, top[si + k] + (result[di + k] * (1 - a)));
                    }
                }
            }
        }

        SavePng(path, result, width, height);
        Console.WriteLine(path);
    }

    // The dialog over the main window, washed like a modal mask.
    private static void SaveComposite(HeadlessWindow main, HeadlessWindow dialog, string path)
    {
        (byte[] back, int width, int height) = main.GetFrame().Value;
        (byte[] top, int dw, int dh) = dialog.GetFrame().Value;
        byte[] result = (byte[])back.Clone();
        for (int i = 0; i < result.Length; i += 4)
        {
            for (int k = 0; k < 3; k++)
            {
                result[i + k] = (byte)((result[i + k] * 0.55) + (255 * 0.45 * result[i + 3] / 255.0));
            }
        }

        int ox = dialog.ScreenPosition.X - main.ScreenPosition.X, oy = dialog.ScreenPosition.Y - main.ScreenPosition.Y;
        for (int y = 0; y < dh; y++)
        {
            for (int x = 0; x < dw; x++)
            {
                int tx = ox + x, ty = oy + y;
                if (tx < 0 || ty < 0 || tx >= width || ty >= height)
                {
                    continue;
                }

                int si = ((y * dw) + x) * 4, di = ((ty * width) + tx) * 4;
                double a = top[si + 3] / 255.0;
                for (int k = 0; k < 4; k++)
                {
                    result[di + k] = (byte)Math.Min(255, top[si + k] + (result[di + k] * (1 - a)));
                }
            }
        }

        SavePng(path, result, width, height);
        Console.WriteLine(path);
    }

    // Processes pending work (layout, rendering, timers) until the frames settle.
    // Frames of a large window take a while to render, so the frames have settled when none came for a quiet period.
    private static void Settle(int minimumMilliseconds, int quietMilliseconds = 400)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int last = -1;
        long changed = 0;
        while (watch.ElapsedMilliseconds < minimumMilliseconds || watch.ElapsedMilliseconds - changed < quietMilliseconds)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            int frames = s_headless.HeadlessWindows.Windows.Sum(w => w.FrameCount);
            if (frames != last)
            {
                last = frames;
                changed = watch.ElapsedMilliseconds;
            }

            Thread.Sleep(10);
            if (watch.ElapsedMilliseconds > 20000)
            {
                break;
            }
        }
    }
}
