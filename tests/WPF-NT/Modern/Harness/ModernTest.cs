// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Base of the modern control tests. Controls are hosted in real WPF windows on the headless platform: input
/// injected into <see cref="HeadlessWindow"/> goes through WPF's input stack (hit testing, routed events, capture,
/// focus, popups), and snapshots are the frames WPF NT's renderer presented to the window.
/// </summary>
public abstract class ModernTest
{
    private static HeadlessPlatform s_platform;
    private readonly List<Window> _windows = new();

    /// <summary>Background of the snapshot windows.</summary>
    public static readonly Color LightBackground = Color.FromRgb(0xFF, 0xFF, 0xFF);

    /// <summary>Background of the dark snapshot windows.</summary>
    public static readonly Color DarkBackground = Color.FromRgb(0x1E, 0x20, 0x26);

    /// <summary>The headless windows.</summary>
    public static HeadlessWindowing Windowing => s_platform.HeadlessWindows;

    /// <summary>The headless platform.</summary>
    public static HeadlessPlatform Platform => s_platform;

    /// <summary>Where snapshots go: artifacts/snapshots/modern (or WPFNT_SNAPSHOTS).</summary>
    public static string SnapshotDirectory { get; } = Environment.GetEnvironmentVariable("WPFNT_SNAPSHOTS")
        ?? Path.Combine(FindRepoRoot(), "artifacts", "snapshots", "modern");

    /// <summary>
    /// What creates the headless platform's dispatcher loops, or null for the default: set by the host that runs the
    /// tests in a web page (tests/WPF-NT/Wasm), whose thread cannot wait on a monitor.
    /// </summary>
    public static Func<WpfNt.Platform.Threading.IDispatcherLoopClient, WpfNt.Platform.Threading.IDispatcherLoop> DispatcherLoopFactory { get; set; }

    internal static void Initialize()
    {
        s_platform = new HeadlessPlatform { DispatcherLoopFactory = DispatcherLoopFactory };
        WpfNt.Platform.PlatformServices.Use(s_platform);
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    }

    /// <summary>
    /// Shows <paramref name="content"/> in a window of the given client size at (40, 40) and returns its headless
    /// window. <paramref name="dark"/> sets <see cref="ModernTheme.IsDarkProperty"/> and a dark background.
    /// </summary>
    protected HeadlessWindow Host(FrameworkElement content, double width, double height, bool dark = false, Thickness? padding = null)
    {
        var window = new Window
        {
            Width = width,
            Height = height,
            Left = 40,
            Top = 40,
            WindowStyle = WindowStyle.None,
            Background = new SolidColorBrush(dark ? DarkBackground : LightBackground),
            Foreground = dark ? Brushes.White : Brushes.Black,
            Content = new Border { Padding = padding ?? new Thickness(0), Child = content },
        };
        ModernTheme.SetIsDark(window, dark);
        _windows.Add(window);
        window.Show();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents();
        return headless;
    }

    /// <summary>
    /// Processes pending work (layout, input, timers due, rendering) until the renderer is idle (every change so far
    /// rendered and presented to its window, see <see cref="RenderStatus"/>) and the window frames settle.
    /// </summary>
    /// <remarks>
    /// Settled: two turns in a row with the renderer idle and no new frame. While something animates there is a frame
    /// every 16 ms and the renderer is idle only between two of them: a fast machine gets its two turns in there, a
    /// slow one (where a turn takes longer than a frame) never did and waited for the animation's end (or 10 seconds),
    /// so a test looked at an animation or a media clock seconds later than on a fast machine (macOS CI). Presented
    /// frames therefore end the wait too (<see cref="RenderStatus.PresentedFrames"/>): after the first turn, which
    /// processed the work pending, three more frames presented have shown it (the frame committed and the one rendered
    /// ahead by then, and the next). What a test reads of an animation after this still depends on the machine's
    /// speed: such tests run on a <see cref="TestClock"/>.
    /// </remarks>
    public static void DoEvents(int minimumMilliseconds = 0)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int stable = 0;
        int lastFrames = -1;
        long presented = -1;
        while (true)
        {
            long turn = System.Diagnostics.Stopwatch.GetTimestamp();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            SlowDown(turn);
            bool idle = RenderStatus.IsIdle;
            int frames = Windowing.Windows.Sum(w => w.FrameCount);
            stable = idle && frames == lastFrames ? stable + 1 : 0;
            lastFrames = frames;
            if (presented < 0)
            {
                presented = RenderStatus.PresentedFrames;
            }

            bool shown = stable >= 2 || RenderStatus.PresentedFrames - presented >= 3;
            if ((shown && watch.ElapsedMilliseconds >= minimumMilliseconds) || watch.ElapsedMilliseconds > 10000)
            {
                break;
            }

            Thread.Sleep(idle ? 5 : 1);
        }
    }

    /// <summary>
    /// How many times slower the tests pretend the machine is (the environment variable <c>WPFNT_TEST_SLOW</c>, for
    /// example 4; 1 when unset): every turn of the dispatcher that a test pumps (<see cref="DoEvents"/> and the tests'
    /// own pumps, through <see cref="SlowDown"/>) is followed by a sleep that makes it take that many times longer, as
    /// on a slow or loaded machine (shared CI runners), where frames come further apart and animations, media and
    /// inertia on the machine's clock have moved further than on a fast one when a test looks. A test that passes only
    /// when the machine is fast fails under it; such tests run on a clock they advance (<see cref="TestClock"/>).
    /// </summary>
    public static double Slowdown { get; } = double.TryParse(Environment.GetEnvironmentVariable("WPFNT_TEST_SLOW"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double slow) && slow > 1 ? slow : 1;

    /// <summary>
    /// Sleeps for what a dispatcher turn that began at <paramref name="started"/> (<c>Stopwatch.GetTimestamp()</c>)
    /// would have taken longer on a machine <see cref="Slowdown"/> times slower; a turn counts as at least
    /// <c>WPFNT_TEST_SLOW_FLOOR</c> milliseconds (default 10: with 4, every turn takes 30 ms more, longer than a frame).
    /// Nothing without <c>WPFNT_TEST_SLOW</c>.
    /// </summary>
    public static void SlowDown(long started)
    {
        if (Slowdown > 1)
        {
            double elapsed = Math.Max(SlowFloor, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Thread.Sleep((int)Math.Min(2000, Math.Ceiling(elapsed * (Slowdown - 1))));
        }
    }

    /// <summary>
    /// A budget of wall-clock time (milliseconds) for work that pumps the dispatcher, as a slowed run sees it: times
    /// <see cref="Slowdown"/> (the sleeps of <c>WPFNT_TEST_SLOW</c> count against it, not the work).
    /// </summary>
    protected static double Budget(double milliseconds) => milliseconds * Slowdown;

    private static readonly double SlowFloor = double.TryParse(Environment.GetEnvironmentVariable("WPFNT_TEST_SLOW_FLOOR"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double floor) && floor >= 0 ? floor : 10;

    /// <summary>Lets time pass (animations, tooltips, timers) while processing work.</summary>
    public static void Wait(int milliseconds) => DoEvents(milliseconds);

    /// <summary>Center of an element in the client coordinates of its window.</summary>
    protected static Point CenterOf(FrameworkElement element) => PointIn(element, new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    /// <summary>A point of an element in the client coordinates of its window.</summary>
    protected static Point PointIn(FrameworkElement element, Point local)
    {
        var root = (Visual)PresentationSource.FromVisual(element).RootVisual;
        return element.TransformToAncestor(root).Transform(local);
    }

    /// <summary>Saves the window's last frame as artifacts/snapshots/modern/<paramref name="group"/>/<paramref name="name"/>.png.</summary>
    protected static string Snapshot(HeadlessWindow window, string group, string name)
    {
        DoEvents();
        (byte[] pixels, int width, int height) = window.GetFrame() ?? throw new InvalidOperationException("The window has not presented a frame.");
        string path = Path.Combine(SnapshotDirectory, group, name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Png.Write(path, pixels, width, height);
        return path;
    }

    /// <summary>Snapshots a control created by <paramref name="create"/> in light and dark (<c>name.light.png</c>, <c>name.dark.png</c>).</summary>
    protected void SnapshotThemes(string group, string name, double width, double height, Func<FrameworkElement> create, Thickness? padding = null, Action<HeadlessWindow, FrameworkElement> interact = null)
    {
        foreach (bool dark in new[] { false, true })
        {
            FrameworkElement content = create();
            HeadlessWindow window = Host(content, width, height, dark, padding ?? new Thickness(16));
            interact?.Invoke(window, content);
            Snapshot(window, group, $"{name}.{(dark ? "dark" : "light")}");
            CloseWindows();
        }
    }

    /// <summary>Returns the pixel (straight ARGB) of the window's last frame at a client point.</summary>
    protected static Color PixelAt(HeadlessWindow window, int x, int y)
    {
        (byte[] p, int w, _) = window.GetFrame().Value;
        int i = ((y * w) + x) * 4;
        byte a = p[i + 3];
        return a == 0 ? Colors.Transparent : Color.FromArgb(a, (byte)(p[i + 2] * 255 / a), (byte)(p[i + 1] * 255 / a), (byte)(p[i] * 255 / a));
    }

    internal void CloseWindows()
    {
        foreach (Window w in _windows)
        {
            w.Close();
        }

        _windows.Clear();
        foreach (HeadlessWindow h in Windowing.Windows.ToList())
        {
            h.Dispose();
        }

        DoEvents();
    }

    // Assertions.
    protected static void True(bool condition, string message = "expected true", [CallerArgumentExpression(nameof(condition))] string expression = null)
    {
        if (!condition)
        {
            throw new Exception($"{message}: {expression}");
        }
    }

    protected static void Equal<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string expression = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{expression}: expected <{expected}>, got <{actual}>");
        }
    }

    protected static void Near(double expected, double actual, double tolerance = 0.5, [CallerArgumentExpression(nameof(actual))] string expression = null)
    {
        if (Math.Abs(expected - actual) > tolerance)
        {
            throw new Exception($"{expression}: expected {expected} ± {tolerance}, got {actual}");
        }
    }

    protected static T Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T e)
        {
            return e;
        }

        throw new Exception($"expected {typeof(T).Name}");
    }

    protected static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "WPF-NT.slnx")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? Directory.GetCurrentDirectory();
    }
}
