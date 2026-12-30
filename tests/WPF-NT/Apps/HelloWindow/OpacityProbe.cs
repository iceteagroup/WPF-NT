// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfNt.Apps.HelloWindow;

/// <summary>
/// Whole-window opacity on a real desktop (<c>HELLO_OPACITY=1</c>; the scripts' <c>opacity</c> part): a red backdrop
/// window, a blue window with <c>Opacity</c> 0.5 over it (then 0.25, then 1), a window opened and closed with Motion's
/// <c>window-open</c> and <c>window-close</c> (stretched to 3 seconds so that a script samples several frames), and a
/// popup with half-transparent content over the backdrop; with <c>HELLO_OPACITY_TRANSPARENT=1</c> also a window with
/// <c>AllowsTransparency</c>, then resized. Each phase prints <c>PHASE name</c> and the screen points
/// (device pixels) the script reads: <c>AT name x y</c>. The application exits after the last phase.
/// <para>
/// A phase is held for a fixed time (<c>HELLO_OPACITY_HOLD_MS</c>), or, with <c>HELLO_OPACITY_SYNC</c> naming a file,
/// until the script has measured it: the application prints <c>WAIT name</c> and goes on once the file has a line
/// <c>name</c> (the script appends one per phase it is done with; at most a minute). A slow script (one process per
/// pixel read on macOS) then cannot fall behind the phases.
/// </para>
/// </summary>
internal static class OpacityProbe
{
    // Pure colors: the blend of blue at alpha a over red is (255 (1 - a), 0, 255 a).
    private static readonly Brush s_red = new SolidColorBrush(Color.FromRgb(255, 0, 0));
    private static readonly Brush s_blue = new SolidColorBrush(Color.FromRgb(0, 0, 255));

    internal static bool IsEnabled => Environment.GetEnvironmentVariable("HELLO_OPACITY") is not null;

    internal static int Run(Application app)
    {
        TimeSpan animation = TimeSpan.FromMilliseconds(ReadInt("HELLO_OPACITY_ANIMATION_MS", 3000));
        TimeSpan hold = TimeSpan.FromMilliseconds(ReadInt("HELLO_OPACITY_HOLD_MS", 3000));
        string? sync = Environment.GetEnvironmentVariable("HELLO_OPACITY_SYNC");
        var backdrop = new Window
        {
            Title = "WPF NT opacity backdrop",
            Left = 60,
            Top = 60,
            Width = 640,
            Height = 440,
            ResizeMode = ResizeMode.NoResize,
            Background = s_red,
            Content = new Border { Background = s_red },
        };
        var steps = new Queue<(string Name, Action Action)>();
        Window? probe = null, motion = null;
        Popup? popup = null;

        void Next()
        {
            if (steps.Count == 0)
            {
                Print("PHASE done");
                app.Shutdown();
                return;
            }

            (string name, Action action) = steps.Dequeue();
            Print("PHASE " + name);
            action();
        }

        void After(TimeSpan delay, Action action)
        {
            var timer = new DispatcherTimer { Interval = delay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                action();
            };
            timer.Start();
        }

        // Holds the phase: for the hold time, or until the script appends the phase's name to the sync file.
        void Hold(string name)
        {
            if (string.IsNullOrEmpty(sync))
            {
                After(hold, Next);
                return;
            }

            Print("WAIT " + name);
            DateTime deadline = DateTime.UtcNow.AddMinutes(1);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            timer.Tick += (_, _) =>
            {
                if (Released(sync, name) || DateTime.UtcNow > deadline)
                {
                    timer.Stop();
                    Next();
                }
            };
            timer.Start();
        }

        // The window over the backdrop's middle, with the system's frame: the frame fades with the content.
        Window Over(string title, double opacity) => new()
        {
            Title = title,
            Owner = backdrop,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = backdrop.Left + 110,
            Top = backdrop.Top + 110,
            Width = 420,
            Height = 260,
            Background = s_blue,
            Opacity = opacity,
            Content = new Border { Background = s_blue },
        };

        steps.Enqueue(("half", () =>
        {
            probe = Over("WPF NT opacity probe", 0.5);
            probe.ContentRendered += (_, _) => After(TimeSpan.FromMilliseconds(1200), () =>
            {
                PrintPoints(backdrop, probe);
                Hold("half");
            });
            probe.Show();
        }));
        steps.Enqueue(("quarter", () =>
        {
            probe!.Opacity = 0.25;
            Hold("quarter");
        }));
        steps.Enqueue(("opaque", () =>
        {
            probe!.Opacity = 1;
            Hold("opaque");
        }));
        steps.Enqueue(("translucent-again", () =>
        {
            probe!.Opacity = 0.5;
            Hold("translucent-again");
        }));
        steps.Enqueue(("probe-closed", () =>
        {
            probe!.Close();
            After(TimeSpan.FromMilliseconds(1500), () => Hold("probe-closed"));
        }));

        // Motion's window-open and window-close, slowed down: the platform window's opacity animates.
        steps.Enqueue(("opening", () =>
        {
            motion = Over("WPF NT opacity motion", 1);
            Motion.SetRespectReducedMotion(motion, false);
            Motion.SetEnter(motion, MotionPresets.WindowOpen.With(duration: animation));
            Motion.SetExit(motion, MotionPresets.WindowClose.With(duration: animation));
            motion.Closed += (_, _) =>
            {
                Print("PHASE motion-closed");
                After(TimeSpan.FromMilliseconds(1500), () => Hold("motion-closed"));
            };
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(UIElement.OpacityProperty, typeof(Window))
                .AddValueChanged(motion, (_, _) => Print(FormattableString.Invariant($"WINDOW-OPACITY {motion.Opacity:0.###}")));
            motion.Show();
            After(animation + TimeSpan.FromMilliseconds(800), () =>
            {
                Print(FormattableString.Invariant($"OPENED opacity={motion.Opacity:0.###} running={motion.Motion().IsRunning}"));
                Next();
            });
        }));
        steps.Enqueue(("opened", () => Hold("opened")));

        // Close waits for window-close; the Closed handler goes on.
        steps.Enqueue(("closing", () => motion!.Close()));

        // A popup with half-transparent content over the backdrop (per-pixel alpha, not the window's opacity).
        steps.Enqueue(("popup", () =>
        {
            popup = new Popup
            {
                PlacementTarget = backdrop,
                Placement = PlacementMode.Relative,
                HorizontalOffset = 170,
                VerticalOffset = 140,
                AllowsTransparency = true,
                Child = new Border { Width = 300, Height = 200, Background = s_blue, Opacity = 0.5 },
            };
            popup.Opened += (_, _) => After(TimeSpan.FromMilliseconds(1200), () =>
            {
                var child = (FrameworkElement)popup.Child;
                Print("AT PopupCenter " + Screen(child, child.ActualWidth / 2, child.ActualHeight / 2));
                Hold("popup");
            });
            popup.IsOpen = true;
        }));
        steps.Enqueue(("popup-closed", () =>
        {
            popup!.IsOpen = false;
            After(TimeSpan.FromMilliseconds(1000), Next);
        }));

        // AllowsTransparency: only what the window draws shows (an opaque and a half-transparent square), also after a resize.
        if (Environment.GetEnvironmentVariable("HELLO_OPACITY_TRANSPARENT") == "1")
        {
            Window? transparent = null;
            void PrintTransparent(string suffix)
            {
                Print($"AT TransparentEmpty{suffix} " + Screen(transparent!, transparent!.ActualWidth - 20, 20));
                Print($"AT TransparentHalf{suffix} " + Screen(transparent, transparent.ActualWidth / 2, transparent.ActualHeight / 2));
                Print($"AT TransparentOpaque{suffix} " + Screen(transparent, transparent.ActualWidth - 50, transparent.ActualHeight - 50));
            }

            steps.Enqueue(("transparent", () =>
            {
                transparent = Over("WPF NT opacity transparent", 1);
                transparent.WindowStyle = WindowStyle.None;
                transparent.AllowsTransparency = true;
                transparent.Background = Brushes.Transparent;
                transparent.Content = new Grid
                {
                    Children =
                    {
                        new Border { Width = 100, Height = 100, Background = s_blue, Opacity = 0.5 },
                        new Border { Width = 100, Height = 100, Background = s_blue, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom },
                    },
                };
                transparent.ContentRendered += (_, _) => After(TimeSpan.FromMilliseconds(1200), () =>
                {
                    PrintTransparent("");
                    Hold("transparent");
                });
                transparent.Show();
            }));
            steps.Enqueue(("transparent-resized", () =>
            {
                transparent!.Width = 500;
                transparent.Height = 300;
                After(TimeSpan.FromMilliseconds(1200), () =>
                {
                    PrintTransparent("Resized");
                    Hold("transparent-resized");
                });
            }));
            steps.Enqueue(("transparent-closed", () =>
            {
                transparent!.Close();
                After(TimeSpan.FromMilliseconds(1000), Next);
            }));
        }

        backdrop.ContentRendered += (_, _) => After(TimeSpan.FromMilliseconds(1500), () =>
        {
            Print("AT Backdrop " + Screen(backdrop, 40, 40));
            Print("PHASE backdrop");
            Next();
        });
        Print("OPACITY PROBE " + WpfNt.Platform.PlatformServices.Current.Name);
        return app.Run(backdrop);
    }

    private static void PrintPoints(Window backdrop, Window probe)
    {
        Print("AT Backdrop " + Screen(backdrop, 40, 40));
        Print("AT ProbeCenter " + Screen(probe, probe.ActualWidth / 2, probe.ActualHeight / 2));
        Print("AT ProbeCorner " + Screen(probe, 20, 20));
        PresentationSource? source = PresentationSource.FromVisual(probe);
        double scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        Print(FormattableString.Invariant($"SCALE {scale:0.##}"));
    }

    private static bool Released(string path, string name)
    {
        try
        {
            return File.Exists(path) && File.ReadAllLines(path).Any(line => line.Trim() == name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The script is writing the file: read it again on the next tick.
            return false;
        }
    }

    private static string Screen(Visual visual, double x, double y)
    {
        Point p = visual.PointToScreen(new Point(x, y));
        return FormattableString.Invariant($"{p.X:0} {p.Y:0}");
    }

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

    private static void Print(string line) => Console.WriteLine(line);
}
