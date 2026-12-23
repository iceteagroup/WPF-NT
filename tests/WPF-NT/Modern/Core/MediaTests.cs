// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Media;
using WpfNt.Platform.Media.GStreamer;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Audio and video (docs/MEDIA.md): <c>MediaPlayer</c>, <c>MediaElement</c>, <c>VideoDrawing</c> and
/// <c>MediaTimeline</c> over the platform layer's media backend. Most tests use the headless platform's deterministic
/// fake player (synthetic frames: red, green, blue quarters and a gray quarter whose shade tells the frame, see
/// <see cref="HeadlessMedia"/>); the GStreamer tests decode the committed clips (tests/WPF-NT/Modern/Assets/Media,
/// generated with GStreamer's test sources) and run where GStreamer is installed. Snapshots:
/// artifacts/snapshots/modern/Media.
/// </summary>
public sealed class MediaTests : ModernTest
{
    private static HeadlessMedia Fake => (HeadlessMedia)Platform.Media;

    private static string Clip(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Media", name);

    /// <summary>Processes work until <paramref name="condition"/> holds (or fails after <paramref name="timeout"/> ms).</summary>
    private static void WaitUntil(Func<bool> condition, int timeout = 8000, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = null)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeout)
            {
                throw new Exception($"timed out waiting for {expression}");
            }

            DoEvents();
            if (OperatingSystem.IsMacOS())
            {
                // AVFoundation reports an item's status through the main thread's run loop, which an application's
                // event loop (AppKit, SDL) runs; the test thread runs it here.
                MacRunLoop.RunFor(0.005);
            }
            else
            {
                Thread.Sleep(5);
            }
        }
    }

    private static class MacRunLoop
    {
        private static nint s_defaultMode;

        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
        private static extern int CFRunLoopRunInMode(nint mode, double seconds, byte returnAfterSourceHandled);

        public static void RunFor(double seconds)
        {
            if (s_defaultMode == 0)
            {
                nint cf = System.Runtime.InteropServices.NativeLibrary.Load("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation");
                s_defaultMode = System.Runtime.InteropServices.Marshal.ReadIntPtr(System.Runtime.InteropServices.NativeLibrary.GetExport(cf, "kCFRunLoopDefaultMode"));
            }

            CFRunLoopRunInMode(s_defaultMode, seconds, 0);
        }
    }

    /// <summary>Runs <paramref name="test"/> with the fake player's clock moved by hand (<see cref="HeadlessMedia.Advance"/>).</summary>
    private static void WithManualClock(Action test)
    {
        Fake.ManualClock = true;
        try
        {
            test();
        }
        finally
        {
            Fake.ManualClock = false;
        }
    }

    private static void Advance(double seconds)
    {
        Fake.Advance(TimeSpan.FromSeconds(seconds));
        DoEvents();
    }

    private static bool Near(Color c, byte r, byte g, byte b, int tolerance = 12) =>
        Math.Abs(c.R - r) <= tolerance && Math.Abs(c.G - g) <= tolerance && Math.Abs(c.B - b) <= tolerance;

    [Test]
    public void MediaPlayer_OpenPlayPauseSeek_EndsWithEvents()
    {
        WithManualClock(() =>
        {
            var player = new MediaPlayer();
            var events = new List<string>();
            player.MediaOpened += (_, _) => events.Add("opened");
            player.MediaEnded += (_, _) => events.Add("ended");
            player.MediaFailed += (_, e) => events.Add("failed:" + e.ErrorException.Message);
            player.Open(new Uri("headless://video?duration=2&width=64&height=48&fps=10"));
            WaitUntil(() => events.Contains("opened"));
            Equal(64, player.NaturalVideoWidth);
            Equal(48, player.NaturalVideoHeight);
            True(player.HasVideo);
            True(player.HasAudio);
            Equal(TimeSpan.FromSeconds(2), player.NaturalDuration.TimeSpan);
            Equal(TimeSpan.Zero, player.Position);
            Equal(1.0, player.DownloadProgress);

            // Paused until Play.
            Advance(0.5);
            Equal(TimeSpan.Zero, player.Position);
            player.Play();
            Advance(0.5);
            Equal(TimeSpan.FromSeconds(0.5), player.Position);
            player.Pause();
            Advance(0.5);
            Equal(TimeSpan.FromSeconds(0.5), player.Position);

            player.Position = TimeSpan.FromSeconds(1.5);
            Equal(TimeSpan.FromSeconds(1.5), player.Position);
            player.SpeedRatio = 2;
            player.Play();
            Advance(0.1);
            Equal(TimeSpan.FromSeconds(1.7), player.Position);
            Advance(0.5);
            WaitUntil(() => events.Contains("ended"));
            Equal(TimeSpan.FromSeconds(2), player.Position);

            player.Stop();
            Equal(TimeSpan.Zero, player.Position);
            player.Close();
            Equal("opened,ended", string.Join(",", events));
        });
    }

    [Test]
    public void MediaPlayer_VolumeBalanceMute_ReachTheBackend()
    {
        var player = new MediaPlayer();
        bool opened = false;
        player.MediaOpened += (_, _) => opened = true;
        player.Open(new Uri("headless://audio?duration=1"));
        WaitUntil(() => opened);
        player.Volume = 0.25;
        player.Balance = -0.5;
        Equal(0.25, player.Volume);
        Equal(-0.5, player.Balance);
        player.IsMuted = true;
        True(player.IsMuted);
        Equal(0.25, player.Volume);
        player.IsMuted = false;
        player.Close();
    }

    [Test]
    public void MediaPlayer_Failures_RaiseMediaFailed_WithTheBackendsMessage()
    {
        var player = new MediaPlayer();
        Exception error = null;
        player.MediaFailed += (_, e) => error = e.ErrorException;
        player.Open(new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "no-such-clip.webm")));
        WaitUntil(() => error is not null);
        True(error is System.IO.FileNotFoundException, error.GetType().Name);
        True(error.Message.Contains("not found"), error.Message);

        error = null;
        player.Open(new Uri("headless://fail?reason=format"));
        WaitUntil(() => error is not null);
        True(error is System.IO.FileFormatException, error.GetType().Name);

        // A backend that cannot play (no media framework) explains why.
        WpfNt.Platform.Media.PlatformMedia.Use(new UnavailableMedia("None", "WPF NT: no media here."));
        try
        {
            var other = new MediaPlayer();
            error = null;
            other.MediaFailed += (_, e) => error = e.ErrorException;
            other.Open(new Uri("headless://video"));
            WaitUntil(() => error is not null);
            True(error is NotSupportedException, error.GetType().Name);
            Equal("WPF NT: no media here.", error.Message);
        }
        finally
        {
            WpfNt.Platform.Media.PlatformMedia.Use(null);
        }
    }

    [Test]
    public void MediaPlayer_PlayingVideo_KeepsTheDisplayAwake()
    {
        WithManualClock(() =>
        {
            // While video plays, the player asks the platform to keep the display awake (Wayland: an idle inhibitor).
            int before = WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests;
            var player = new MediaPlayer();
            bool opened = false, ended = false;
            player.MediaOpened += (_, _) => opened = true;
            player.MediaEnded += (_, _) => ended = true;
            player.Open(new Uri("headless://video?duration=1&width=32&height=24"));
            WaitUntil(() => opened);
            Equal(before, WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests);
            player.Play();
            Equal(before + 1, WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests);
            player.Pause();
            Equal(before, WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests);
            player.Play();
            Equal(before + 1, WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests);
            Advance(1.5);
            WaitUntil(() => ended);
            Equal(before, WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests);
            player.Close();

            // Audio does not keep it awake.
            var audio = new MediaPlayer();
            bool audioOpened = false;
            audio.MediaOpened += (_, _) => audioOpened = true;
            audio.Open(new Uri("headless://audio?duration=1"));
            WaitUntil(() => audioOpened);
            audio.Play();
            Equal(before, WpfNt.Platform.Media.PlatformMedia.DisplayAwakeRequests);
            audio.Close();
        });
    }

    [Test]
    public void MediaPlayer_AudioOnly_HasNoVideo_AndPlaysToTheEnd()
    {
        WithManualClock(() =>
        {
            var player = new MediaPlayer();
            bool opened = false, ended = false;
            player.MediaOpened += (_, _) => opened = true;
            player.MediaEnded += (_, _) => ended = true;
            player.Open(new Uri(Clip("tone.wav")));
            WaitUntil(() => opened);
            False(player.HasVideo);
            True(player.HasAudio);
            Equal(0, player.NaturalVideoWidth);
            player.Play();
            Advance(2.5);
            WaitUntil(() => ended);
            player.Close();
        });
    }

    [Test]
    public void MediaPlayer_ScriptCommands_AndBuffering_AreRaised()
    {
        WithManualClock(() =>
        {
            var player = new MediaPlayer();
            var events = new List<string>();
            player.BufferingStarted += (_, _) => events.Add("buffering");
            player.BufferingEnded += (_, _) => events.Add("buffered");
            player.MediaOpened += (_, _) => events.Add("opened");
            player.ScriptCommand += (_, e) => events.Add($"{e.ParameterType}={e.ParameterValue}");
            player.Open(new Uri("headless://video?duration=2&buffering=1&markers=0.5:caption:Hello;1.5:url:next"));
            WaitUntil(() => events.Contains("opened"));
            player.Play();
            Advance(1);
            WaitUntil(() => events.Count >= 4);
            Advance(1);
            WaitUntil(() => events.Count >= 5);
            Equal("buffering,buffered,opened,caption=Hello,url=next", string.Join(",", events));
            player.Close();
        });
    }

    [Test]
    public void MediaElement_LoadedBehaviorPlay_PlaysWhenLoaded_AndFramesReachTheWindow()
    {
        WithManualClock(() =>
        {
            var element = new MediaElement { Source = new Uri("headless://video?duration=4&width=80&height=60&fps=10"), Width = 160, Height = 120, Stretch = Stretch.Fill };
            bool opened = false;
            element.MediaOpened += (_, _) => opened = true;
            HeadlessWindow window = Host(new Canvas { Children = { element } }, 200, 160);
            WaitUntil(() => opened);
            Equal(80, element.NaturalVideoWidth);
            Equal(TimeSpan.FromSeconds(4), element.NaturalDuration.TimeSpan);
            DoEvents();

            // Frame 0: the quarters, stretched over 160 x 120; the bottom-right shade is frame 0's.
            True(Near(PixelAt(window, 40, 30), 255, 0, 0), PixelAt(window, 40, 30).ToString());
            True(Near(PixelAt(window, 120, 30), 0, 255, 0), PixelAt(window, 120, 30).ToString());
            True(Near(PixelAt(window, 40, 90), 0, 0, 255), PixelAt(window, 40, 90).ToString());
            byte shade = HeadlessMedia.FrameShade(0);
            True(Near(PixelAt(window, 120, 90), shade, shade, shade), PixelAt(window, 120, 90).ToString());

            // Playing (LoadedBehavior Play is the default): frame 7 at 0.75 s.
            Advance(0.75);
            WaitUntil(() => element.Position >= TimeSpan.FromSeconds(0.75));
            shade = HeadlessMedia.FrameShade(7);
            WaitUntil(() => Near(PixelAt(window, 120, 90), shade, shade, shade, 2));
            Snapshot(window, "Media", "media-element-playing");
        });
    }

    [Test]
    public void RenderTargetBitmap_OfAMediaElement_DrawsTheFrameAtTheElementsOffset()
    {
        // The mobile test page's frame check (samples/NorthwindDashboard.Android/InputTestWindow.cs): a rendering of the
        // element alone holds the frame at the element's offset in its row (as in WPF), so an element after a button
        // renders nothing into a bitmap of its own size; a rendering of the root, sampled where the element is, has the
        // frame.
        WithManualClock(() =>
        {
            var element = new MediaElement { Source = new Uri("headless://video?duration=2&width=80&height=60&fps=10"), Width = 120, Height = 60, Stretch = Stretch.Fill, LoadedBehavior = MediaState.Manual, Margin = new Thickness(0, 4, 8, 4) };
            bool opened = false;
            element.MediaOpened += (_, _) => opened = true;
            var root = new StackPanel { Background = Brushes.White };
            root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new Button { Content = "Play media", Width = 130, Margin = new Thickness(16, 4, 8, 4) }, element } });
            HeadlessWindow window = Host(root, 320, 120);
            element.Pause();
            WaitUntil(() => opened);
            WaitUntil(() => Near(PixelAt(window, 154 + 30, 4 + 15), 255, 0, 0));

            var own = new System.Windows.Media.Imaging.RenderTargetBitmap(120, 60, 96, 96, PixelFormats.Pbgra32);
            own.Render(element);
            byte[] ownPixels = new byte[120 * 60 * 4];
            own.CopyPixels(ownPixels, 120 * 4, 0);
            Equal(0, (int)ownPixels[((15 * 120) + 30) * 4 + 3]);

            int width = (int)root.ActualWidth, height = (int)root.ActualHeight;
            Point origin = element.TransformToAncestor(root).Transform(new Point(0, 0));
            Equal(new Point(154, 4), origin);
            var whole = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            whole.Render(root);
            byte[] pixels = new byte[width * height * 4];
            whole.CopyPixels(pixels, width * 4, 0);
            Color At(double x, double y)
            {
                int i = (((int)(origin.Y + y) * width) + (int)(origin.X + x)) * 4;
                return Color.FromArgb(pixels[i + 3], pixels[i + 2], pixels[i + 1], pixels[i]);
            }

            True(Near(At(30, 15), 255, 0, 0), At(30, 15).ToString());
            True(Near(At(90, 15), 0, 255, 0), At(90, 15).ToString());
            True(Near(At(30, 45), 0, 0, 255), At(30, 45).ToString());
            element.Close();
        });
    }

    [Test]
    public void MediaElement_ManualBehavior_PlayPauseStop_AndSeekShowsTheFrame()
    {
        WithManualClock(() =>
        {
            var element = new MediaElement
            {
                Source = new Uri("headless://video?duration=4&width=80&height=60&fps=10"),
                LoadedBehavior = MediaState.Manual,
                ScrubbingEnabled = true,
                Width = 80,
                Height = 60,
            };
            bool opened = false, ended = false;
            element.MediaOpened += (_, _) => opened = true;
            element.MediaEnded += (_, _) => ended = true;
            HeadlessWindow window = Host(new Canvas { Children = { element } }, 120, 100);

            // Manual: the media opens with the first Play or Pause (as in WPF), and nothing plays until Play.
            DoEvents();
            False(opened);
            element.Pause();
            WaitUntil(() => opened);
            Advance(0.5);
            Equal(TimeSpan.Zero, element.Position);
            element.Play();
            Advance(0.5);
            Equal(TimeSpan.FromSeconds(0.5), element.Position);
            element.Pause();
            Advance(0.5);
            Equal(TimeSpan.FromSeconds(0.5), element.Position);

            // A seek while paused shows its frame (ScrubbingEnabled).
            element.Position = TimeSpan.FromSeconds(2.3);
            byte shade = HeadlessMedia.FrameShade(23);
            WaitUntil(() => Near(PixelAt(window, 60, 45), shade, shade, shade, 2));

            element.Stop();
            Equal(TimeSpan.Zero, element.Position);
            element.Play();
            Advance(4.5);
            WaitUntil(() => ended);

            // Play is not allowed unless LoadedBehavior is Manual.
            var automatic = new MediaElement { Source = new Uri("headless://video") };
            Throws<NotSupportedException>(automatic.Play);
        });
    }

    [Test]
    public void MediaElement_UnloadedBehaviorClose_ClosesTheMedia_WhenRemoved()
    {
        var element = new MediaElement { Source = new Uri("headless://video?duration=4"), UnloadedBehavior = MediaState.Close, Width = 80, Height = 60 };
        bool opened = false;
        element.MediaOpened += (_, _) => opened = true;
        var canvas = new Canvas { Children = { element } };
        Host(canvas, 120, 100);
        WaitUntil(() => opened);
        True(element.HasVideo);
        canvas.Children.Remove(element);
        DoEvents();
        WaitUntil(() => !element.HasVideo);
        Equal(TimeSpan.Zero, element.Position);
    }

    [Test]
    public void MediaElement_StretchOpacityAndTransform_ApplyToTheVideo()
    {
        var uniform = new MediaElement { Source = new Uri("headless://video?duration=4&width=80&height=60"), Width = 160, Height = 60, Stretch = Stretch.Uniform, LoadedBehavior = MediaState.Pause };
        var faded = new MediaElement { Source = new Uri("headless://video?duration=4&width=80&height=60"), Width = 80, Height = 60, Opacity = 0.5, LoadedBehavior = MediaState.Pause };
        var rotated = new MediaElement
        {
            Source = new Uri("headless://video?duration=4&width=80&height=60"),
            Width = 80,
            Height = 60,
            LoadedBehavior = MediaState.Pause,
            RenderTransform = new RotateTransform(180, 40, 30),
        };
        int opened = 0;
        foreach (MediaElement e in new[] { uniform, faded, rotated })
        {
            e.MediaOpened += (_, _) => opened++;
        }

        var canvas = new Canvas { Width = 400, Height = 100 };
        Canvas.SetLeft(faded, 180);
        Canvas.SetLeft(rotated, 280);
        canvas.Children.Add(uniform);
        canvas.Children.Add(faded);
        canvas.Children.Add(rotated);
        HeadlessWindow window = Host(canvas, 400, 100);
        WaitUntil(() => opened == 3);
        DoEvents();

        // Uniform: 80 x 60 centred in 160 x 60 (white on both sides).
        True(Near(PixelAt(window, 20, 15), 255, 255, 255), PixelAt(window, 20, 15).ToString());
        True(Near(PixelAt(window, 50, 15), 255, 0, 0), PixelAt(window, 50, 15).ToString());
        True(Near(PixelAt(window, 140, 45), 255, 255, 255), PixelAt(window, 140, 45).ToString());

        // Opacity 0.5 over white: red becomes pink.
        True(Near(PixelAt(window, 190, 10), 255, 128, 128, 6), PixelAt(window, 190, 10).ToString());

        // Rotated half a turn: blue at the top right.
        True(Near(PixelAt(window, 340, 10), 0, 0, 255), PixelAt(window, 340, 10).ToString());
        Snapshot(window, "Media", "stretch-opacity-transform");
    }

    [Test]
    public void VideoDrawing_InADrawingBrush_AndAVisualBrush_DrawTheFrame()
    {
        var player = new MediaPlayer();
        bool opened = false;
        player.MediaOpened += (_, _) => opened = true;
        player.Open(new Uri("headless://video?duration=4&width=80&height=60"));
        WaitUntil(() => opened);

        var drawing = new VideoDrawing { Player = player, Rect = new Rect(0, 0, 80, 60) };
        var rectangle = new Rectangle { Width = 160, Height = 120, Fill = new DrawingBrush(drawing) { Stretch = Stretch.Fill } };
        var media = new MediaElement { Source = new Uri("headless://video?duration=4&width=80&height=60"), Width = 80, Height = 60, LoadedBehavior = MediaState.Pause };
        bool mediaOpened = false;
        media.MediaOpened += (_, _) => mediaOpened = true;
        var mirror = new Rectangle { Width = 80, Height = 60, Fill = new VisualBrush(media) { Stretch = Stretch.Fill } };
        var canvas = new Canvas { Width = 360, Height = 130, Children = { rectangle, media, mirror } };
        Canvas.SetLeft(media, 180);
        Canvas.SetLeft(mirror, 270);
        HeadlessWindow window = Host(canvas, 360, 130);
        WaitUntil(() => mediaOpened);
        DoEvents();

        True(Near(PixelAt(window, 40, 30), 255, 0, 0), PixelAt(window, 40, 30).ToString());
        True(Near(PixelAt(window, 120, 30), 0, 255, 0), PixelAt(window, 120, 30).ToString());
        True(Near(PixelAt(window, 40, 90), 0, 0, 255), PixelAt(window, 40, 90).ToString());
        True(Near(PixelAt(window, 290, 10), 255, 0, 0), PixelAt(window, 290, 10).ToString());
        True(Near(PixelAt(window, 280, 50), 0, 0, 255), PixelAt(window, 280, 50).ToString());
        Snapshot(window, "Media", "video-drawing-brushes");
        player.Close();
    }

    [Test]
    public void MediaTimeline_InAStoryboard_DrivesTheMediaElement()
    {
        var element = new MediaElement { Width = 80, Height = 60 };
        bool opened = false;
        element.MediaOpened += (_, _) => opened = true;
        HeadlessWindow window = Host(new Canvas { Children = { element } }, 120, 100);
        var timeline = new MediaTimeline(new Uri("headless://video?duration=3&width=80&height=60"));
        Storyboard.SetTarget(timeline, element);
        var storyboard = new Storyboard { Children = { timeline } };
        // The storyboard's clock and the media run on a clock the test advances: on the machine's, the media clock's
        // three seconds also pass while the test waits (on a slow machine a wait for the frames to settle lasted until
        // the clock was over: Filling instead of Active, macOS CI).
        using TestClock time = TestClock.Start();
        storyboard.Begin(element, isControllable: true);
        WaitUntil(() => opened);
        time.Advance(0);
        True(element.Clock is not null);
        Equal(ClockState.Active, element.Clock.CurrentState);
        Equal(new Duration(TimeSpan.FromSeconds(3)), element.Clock.NaturalDuration);
        time.Advance(300);
        Near(0.3, element.Position.TotalSeconds, 0.02);
        Near(0.3, element.Clock.CurrentTime.Value.TotalSeconds, 0.02);

        // Pausing the storyboard pauses the media.
        storyboard.Pause(element);
        time.Advance(0);
        TimeSpan paused = element.Position;
        time.Advance(300);
        Equal(paused, element.Position);
        Equal(ClockState.Active, element.Clock.CurrentState);

        // Seeking the storyboard seeks the media.
        storyboard.Seek(element, TimeSpan.FromSeconds(2), TimeSeekOrigin.BeginTime);
        time.Advance(0);
        Near(2, element.Position.TotalSeconds, 0.02);
        Near(2, element.Clock.CurrentTime.Value.TotalSeconds, 0.02);

        // Resumed, both go on from there; the clock is over when the media is.
        storyboard.Resume(element);
        time.Advance(0);
        time.Advance(500);
        Near(2.5, element.Position.TotalSeconds, 0.02);
        Equal(ClockState.Active, element.Clock.CurrentState);
        time.Advance(600);
        Equal(ClockState.Filling, element.Clock.CurrentState);
        Near(3, element.Position.TotalSeconds, 0.02);
        storyboard.Stop(element);
    }

    [Test]
    public void SoundPlayerAction_PlaysItsSound_ThroughTheMediaBackend()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows plays it with System.Media.SoundPlayer (winmm), not the media backend.
            Console.WriteLine("  (skipped: Windows uses SoundPlayer)");
            return;
        }

        var opened = new System.Collections.Concurrent.ConcurrentQueue<Uri>();
        Action<Uri> handler = opened.Enqueue;
        Fake.MediaOpened += handler;
        try
        {
            var button = new Button { Content = "Ding", Width = 80, Height = 30 };
            var trigger = new System.Windows.EventTrigger(System.Windows.Controls.Primitives.ButtonBase.ClickEvent);
            trigger.Actions.Add(new SoundPlayerAction { Source = new Uri(Clip("tone.wav")) });
            button.Triggers.Add(trigger);
            Host(new Canvas { Children = { button } }, 120, 60);
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            WaitUntil(() => !opened.IsEmpty);
            True(opened.TryPeek(out Uri uri) && uri.IsFile && uri.LocalPath.EndsWith(".wav", StringComparison.Ordinal), uri?.ToString());
        }
        finally
        {
            Fake.MediaOpened -= handler;
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // GStreamer (real decoding of the committed clips; skipped where GStreamer is not installed)
    // -----------------------------------------------------------------------------------------------------------------

    private static bool UseGStreamer(Action test)
    {
        if (!OperatingSystem.IsLinux() || GStreamerMedia.UnavailableReason is { } reason)
        {
            Console.WriteLine("  (skipped: " + (OperatingSystem.IsLinux() ? GStreamerMedia.UnavailableReason : "not Linux") + ")");
            return false;
        }

        WpfNt.Platform.Media.PlatformMedia.Use(new GStreamerMedia());
        try
        {
            test();
        }
        finally
        {
            WpfNt.Platform.Media.PlatformMedia.Use(null);
        }

        return true;
    }

    [Test]
    public void GStreamer_WebM_OpensPlaysAndDrawsTheColorBars()
    {
        UseGStreamer(() =>
        {
            var element = new MediaElement { Source = new Uri(Clip("bars.webm")), Width = 160, Height = 120, LoadedBehavior = MediaState.Manual };
            bool opened = false, ended = false;
            Exception failure = null;
            element.MediaOpened += (_, _) => opened = true;
            element.MediaEnded += (_, _) => ended = true;
            element.MediaFailed += (_, e) => failure = e.ErrorException;
            HeadlessWindow window = Host(new Canvas { Children = { element } }, 200, 160);
            element.Pause();
            WaitUntil(() => opened || failure is not null);
            True(failure is null, failure?.Message);
            Equal(160, element.NaturalVideoWidth);
            Equal(120, element.NaturalVideoHeight);
            True(element.HasVideo);
            True(element.HasAudio);
            Near(2.0, element.NaturalDuration.TimeSpan.TotalSeconds, 0.1);

            // The SMPTE bars (videotestsrc, 100%): white, yellow, cyan, green, magenta, red, blue across the top.
            WaitUntil(() => PixelAt(window, 148, 30) is { B: > 120, R: < 80 });
            Snapshot(window, "Media", "gstreamer-webm-bars");
            Color gray = PixelAt(window, 11, 30), yellow = PixelAt(window, 34, 30), green = PixelAt(window, 80, 30), blue = PixelAt(window, 148, 30);
            True(Near(gray, 255, 255, 255, 30), gray.ToString());
            True(Near(yellow, 255, 255, 0, 30), yellow.ToString());
            True(Near(green, 0, 255, 0, 30), green.ToString());
            True(Near(blue, 0, 0, 255, 30), blue.ToString());

            element.Play();
            WaitUntil(() => element.Position > TimeSpan.FromSeconds(0.3));
            WaitUntil(() => ended, 6000);
            element.Close();
        });
    }

    [Test]
    public void GStreamer_SeekAndAudioOnly_AndMissingFile()
    {
        UseGStreamer(() =>
        {
            var player = new MediaPlayer();
            bool opened = false;
            Exception failure = null;
            player.MediaOpened += (_, _) => opened = true;
            player.MediaFailed += (_, e) => failure = e.ErrorException;
            player.Open(new Uri(Clip("bars.webm")));
            WaitUntil(() => opened || failure is not null);
            True(failure is null, failure?.Message);
            player.Position = TimeSpan.FromSeconds(1);
            WaitUntil(() => Math.Abs(player.Position.TotalSeconds - 1) < 0.1);
            player.Close();

            opened = false;
            player.Open(new Uri(Clip("tone.wav")));
            WaitUntil(() => opened || failure is not null);
            True(failure is null, failure?.Message);
            False(player.HasVideo);
            True(player.HasAudio);
            Near(1.0, player.NaturalDuration.TimeSpan.TotalSeconds, 0.05);
            player.Close();

            player.Open(new Uri(Clip("missing.webm")));
            WaitUntil(() => failure is not null);
            True(failure is System.IO.FileNotFoundException, failure.GetType().Name + ": " + failure.Message);
            player.Close();
        });
    }

    [Test]
    public void MediaPlayer_OpensAnInternetAddress()
    {
        // An address of the internet (reserved for documentation); the fake player asks nobody for it.
        foreach (string scheme in new[] { "http", "https" })
        {
            var player = new MediaPlayer();
            bool opened = false;
            Exception failure = null;
            player.MediaOpened += (_, _) => opened = true;
            player.MediaFailed += (_, e) => failure = e.ErrorException;
            player.Open(new Uri(scheme + "://203.0.113.5/clip.mp4"));
            WaitUntil(() => opened || failure is not null);
            True(opened, failure?.Message ?? "not opened");
            player.Close();
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Media Foundation (Windows: real decoding of bars.mp4, H.264 + AAC)
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Media on the internet opens (<c>MediaPlayerState.OpenMedia</c> does not check the address's security zone), so
    /// Media Foundation must not sign in to a server outside the intranet with the user's Windows account.
    /// </summary>
    [Test]
    public void MediaFoundation_ServerOutsideTheIntranetThatAsksForAWindowsSignIn_GetsNoCredentials()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("  (skipped: not Windows)");
            return;
        }

        using var server = new SignInServer();

        // The server does get credentials from a client that sends them.
        using (var handler = new System.Net.Http.HttpClientHandler { UseDefaultCredentials = true })
        using (var client = new System.Net.Http.HttpClient(handler))
        {
            _ = client.GetAsync($"http://127.0.0.1:{server.Port}/client").Result.StatusCode;
        }

        True(server.SignIns.Any(s => s.StartsWith("GET /client", StringComparison.Ordinal)), "the server saw no sign-in from HttpClient");

        WpfNt.Platform.Media.PlatformMedia.Use(new WpfNt.Platform.Media.MediaFoundation.MediaFoundationMedia());
        try
        {
            // An address with dots is outside the intranet for Windows. A plain name is inside, and there Media
            // Foundation does sign in (printed only: it depends on the machine's settings).
            foreach (string host in new[] { "127.0.0.1", "localhost" })
            {
                var player = new MediaPlayer();
                Exception failure = null;
                player.MediaFailed += (_, e) => failure = e.ErrorException;
                player.Open(new Uri($"http://{host}:{server.Port}/{host}.mp4"));
                WaitUntil(() => failure is not null, 30000);
                player.Close();
                Console.WriteLine($"  {host}: {server.Requests.Count(r => r.Contains($"/{host}.mp4", StringComparison.OrdinalIgnoreCase))} requests, {server.SignIns.Count(s => s.Contains($"/{host}.mp4", StringComparison.OrdinalIgnoreCase))} with credentials, {failure.GetType().Name}: {failure.Message}");
            }
        }
        finally
        {
            WpfNt.Platform.Media.PlatformMedia.Use(null);
        }

        True(server.Requests.Any(r => r.StartsWith("GET /127.0.0.1.mp4", StringComparison.Ordinal)), "Media Foundation did not ask the server");
        string[] signIns = server.SignIns.Where(s => s.StartsWith("GET /127.0.0.1.mp4", StringComparison.Ordinal)).ToArray();
        True(signIns.Length == 0, $"Media Foundation sent credentials {signIns.Length} times");
    }

    /// <summary>An HTTP server on every address of the machine that answers each request with 401, Negotiate or NTLM.</summary>
    private sealed class SignInServer : IDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener = System.Net.Sockets.TcpListener.Create(0);

        public SignInServer()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>The request lines.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();

        /// <summary>The request lines of requests with an Authorization header.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> SignIns { get; } = new();

        public void Dispose() => _listener.Stop();

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    _ = ServeAsync(await _listener.AcceptTcpClientAsync().ConfigureAwait(false));
                }
            }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException)
            {
            }
        }

        private async Task ServeAsync(System.Net.Sockets.TcpClient client)
        {
            try
            {
                using (client)
                using (var reader = new System.IO.StreamReader(client.GetStream()))
                {
                    while (await reader.ReadLineAsync().ConfigureAwait(false) is { Length: > 0 } request)
                    {
                        Requests.Enqueue(request);
                        while (await reader.ReadLineAsync().ConfigureAwait(false) is { Length: > 0 } header)
                        {
                            if (header.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                            {
                                SignIns.Enqueue(request + " " + header);
                            }
                        }

                        await client.GetStream().WriteAsync("HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Negotiate\r\nWWW-Authenticate: NTLM\r\nContent-Length: 0\r\n\r\n"u8.ToArray()).ConfigureAwait(false);
                    }
                }
            }
            catch (System.IO.IOException)
            {
            }
        }
    }

    [Test]
    public void MediaFoundation_Mp4_OpensPlaysAndDrawsTheColorBars()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("  (skipped: not Windows)");
            return;
        }

        WpfNt.Platform.Media.PlatformMedia.Use(new WpfNt.Platform.Media.MediaFoundation.MediaFoundationMedia());
        try
        {
            var element = new MediaElement { Source = new Uri(Clip("bars.mp4")), Width = 160, Height = 120, LoadedBehavior = MediaState.Manual };
            bool opened = false, ended = false;
            Exception failure = null;
            element.MediaOpened += (_, _) => opened = true;
            element.MediaEnded += (_, _) => ended = true;
            element.MediaFailed += (_, e) => failure = e.ErrorException;
            HeadlessWindow window = Host(new Canvas { Children = { element } }, 200, 160);
            element.Pause();
            WaitUntil(() => opened || failure is not null, 15000);
            True(failure is null, failure?.GetType().Name + ": " + failure?.Message);
            Equal(160, element.NaturalVideoWidth);
            Equal(120, element.NaturalVideoHeight);
            True(element.HasVideo);
            True(element.HasAudio);
            Near(2.0, element.NaturalDuration.TimeSpan.TotalSeconds, 0.15);
            WaitUntil(() => PixelAt(window, 148, 30) is { B: > 120, R: < 80 }, 15000);
            Snapshot(window, "Media", "mediafoundation-mp4-bars");
            Color white = PixelAt(window, 11, 30), yellow = PixelAt(window, 34, 30), green = PixelAt(window, 80, 30), blue = PixelAt(window, 148, 30);
            True(Near(white, 255, 255, 255, 30), white.ToString());
            True(Near(yellow, 255, 255, 0, 30), yellow.ToString());
            True(Near(green, 0, 255, 0, 30), green.ToString());
            True(Near(blue, 0, 0, 255, 30), blue.ToString());

            element.Play();
            WaitUntil(() => element.Position > TimeSpan.FromSeconds(0.3), 15000);
            WaitUntil(() => ended, 15000);

            var missing = new MediaPlayer();
            failure = null;
            missing.MediaFailed += (_, e) => failure = e.ErrorException;
            missing.Open(new Uri(Clip("missing.mp4")));
            WaitUntil(() => failure is not null, 15000);
            Console.WriteLine("  missing file: " + failure.GetType().Name + ": " + failure.Message);
            element.Close();
        }
        finally
        {
            WpfNt.Platform.Media.PlatformMedia.Use(null);
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // AVFoundation (macOS: real decoding of bars.mp4, H.264 + AAC)
    // -----------------------------------------------------------------------------------------------------------------

    [Test]
    public void AVFoundation_Mp4_OpensPlaysAndDrawsTheColorBars()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.WriteLine("  (skipped: not macOS)");
            return;
        }

        WpfNt.Platform.Media.PlatformMedia.Use(new WpfNt.Platform.Media.AVFoundation.AVFoundationMedia());
        try
        {
            var element = new MediaElement { Source = new Uri(Clip("bars.mp4")), Width = 160, Height = 120, LoadedBehavior = MediaState.Manual };
            bool opened = false, ended = false;
            Exception failure = null;
            element.MediaOpened += (_, _) => opened = true;
            element.MediaEnded += (_, _) => ended = true;
            element.MediaFailed += (_, e) => failure = e.ErrorException;
            HeadlessWindow window = Host(new Canvas { Children = { element } }, 200, 160);
            element.Pause();
            WaitUntil(() => opened || failure is not null, 15000);
            True(failure is null, failure?.GetType().Name + ": " + failure?.Message);
            Equal(160, element.NaturalVideoWidth);
            Equal(120, element.NaturalVideoHeight);
            True(element.HasVideo);
            True(element.HasAudio);
            Near(2.0, element.NaturalDuration.TimeSpan.TotalSeconds, 0.15);
            WaitUntil(() => PixelAt(window, 148, 30) is { B: > 120, R: < 80 }, 15000);
            Snapshot(window, "Media", "avfoundation-mp4-bars");
            Color white = PixelAt(window, 11, 30), yellow = PixelAt(window, 34, 30), green = PixelAt(window, 80, 30), blue = PixelAt(window, 148, 30);
            True(Near(white, 255, 255, 255, 30), white.ToString());
            True(Near(yellow, 255, 255, 0, 30), yellow.ToString());
            True(Near(green, 0, 255, 0, 30), green.ToString());
            True(Near(blue, 0, 0, 255, 30), blue.ToString());

            element.Play();
            WaitUntil(() => element.Position > TimeSpan.FromSeconds(0.3), 15000);
            WaitUntil(() => ended, 15000);

            var missing = new MediaPlayer();
            failure = null;
            missing.MediaFailed += (_, e) => failure = e.ErrorException;
            missing.Open(new Uri(Clip("missing.mp4")));
            WaitUntil(() => failure is not null, 15000);
            True(failure is System.IO.FileNotFoundException, failure.GetType().Name + ": " + failure.Message);
            element.Close();
        }
        finally
        {
            WpfNt.Platform.Media.PlatformMedia.Use(null);
        }
    }

    private static void False(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = null) => True(!condition, "expected false", expression);
}
