// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Media;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <see cref="MediaPlayerView"/> on the headless platform's fake player (docs/MEDIA.md): playback, seeking by dragging
/// and clicking, time, volume, speed, the end and failures, the audio layout, the poster, keyboard shortcuts, full
/// screen, auto-hiding controls and automation. Snapshots: artifacts/snapshots/modern/Media/MediaPlayerView.*.png.
/// </summary>
public sealed class MediaPlayerViewTests : VisualTest
{
    private const string MediaGroup = "Media";

    private static HeadlessMedia Fake => (HeadlessMedia)Platform.Media;

    private static Uri Video(double duration = 4, int width = 160, int height = 90) =>
        new($"headless://video?duration={duration.ToString(System.Globalization.CultureInfo.InvariantCulture)}&width={width}&height={height}&fps=10");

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
            Thread.Sleep(5);
        }
    }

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

    /// <summary>Moves the fake player's clock and reads the position into the player.</summary>
    private static void Advance(MediaPlayerView player, double seconds)
    {
        Fake.Advance(TimeSpan.FromSeconds(seconds));
        DoEvents();
        player.Sync();
        DoEvents();
    }

    private static Point Center(FrameworkElement element) => CenterOf(element);

    /// <summary>A point of the seek bar (or the volume) at a fraction of its track.</summary>
    private static Point OnTrack(FrameworkElement slider, double fraction) =>
        PointIn(slider, new Point(8 + ((slider.ActualWidth - 16) * fraction), slider.ActualHeight / 2));

    private static void Click(HeadlessWindow window, Point p)
    {
        window.MouseMove(p.X, p.Y);
        window.Click(p.X, p.Y);
        DoEvents();
    }

    private MediaPlayerView Opened(out HeadlessWindow window, Uri source = null, double width = 480, double height = 270, bool dark = false, Action<MediaPlayerView> setup = null)
    {
        var player = new MediaPlayerView { Source = source ?? Video(), Width = width, Height = height };
        setup?.Invoke(player);
        window = Host(player, width + 40, height + 40, dark, new Thickness(20));
        WaitUntil(() => player.State is not (MediaPlayerViewState.Loading or MediaPlayerViewState.Closed));
        DoEvents();
        return player;
    }

    /// <summary>A vector poster: a dusk sky over hills (a <see cref="DrawingImage"/>, 320 × 180).</summary>
    internal static ImageSource Poster(bool square = false)
    {
        double w = square ? 180 : 320, h = 180;
        var group = new DrawingGroup();
        var sky = new LinearGradientBrush(Color.FromRgb(0x2B, 0x2F, 0x77), Color.FromRgb(0xF3, 0x8B, 0x6B), 90);
        group.Children.Add(new GeometryDrawing(sky, null, new RectangleGeometry(new Rect(0, 0, w, h))));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x8A)), null, new EllipseGeometry(new Point(w * 0.68, h * 0.52), 22, 22)));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x3A, 0x2E, 0x5C)), null,
            Geometry.Parse(FormattableString.Invariant($"M0,{h * 0.62} C{w * 0.2},{h * 0.45} {w * 0.35},{h * 0.7} {w * 0.55},{h * 0.6} S{w * 0.85},{h * 0.5} {w},{h * 0.62} V{h} H0 Z"))));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x1D, 0x1A, 0x38)), null,
            Geometry.Parse(FormattableString.Invariant($"M0,{h * 0.8} C{w * 0.3},{h * 0.68} {w * 0.6},{h * 0.9} {w},{h * 0.74} V{h} H0 Z"))));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    [Test]
    public void PlayPauseStop_Lifecycle()
    {
        WithManualClock(() =>
        {
            var events = new List<string>();
            MediaPlayerView player = Opened(out HeadlessWindow window, setup: p =>
            {
                p.MediaOpened += (_, e) => events.Add("opened:" + e.Source.GetType().Name);
                p.MediaEnded += (_, _) => events.Add("ended");
            });
            MediaStage stage = player.Stage;
            Equal(MediaPlayerViewState.Paused, player.State);
            Equal(TimeSpan.FromSeconds(4), player.Duration);
            True(player.HasVideo);
            False(player.IsAudioLayout);
            False(player.IsPlaying);
            True(stage.BigPlay.IsVisible);
            Equal("0:00 / 0:04", stage.Time.Text);
            Equal("opened:MediaElement", string.Join(",", events));

            // The big play button plays; the media's clock moves the position and the time.
            Click(window, Center(stage.BigPlay));
            True(player.IsPlaying);
            Equal(MediaPlayerViewState.Playing, player.State);
            False(stage.BigPlay.IsVisible);
            Advance(player, 1);
            Equal(TimeSpan.FromSeconds(1), player.Position);
            Equal("0:01 / 0:04", stage.Time.Text);

            // The play/pause button pauses.
            Equal("Pause", stage.PlayButton.AccessibleName);
            Click(window, Center(stage.PlayButton));
            False(player.IsPlaying);
            Equal(MediaPlayerViewState.Paused, player.State);
            Advance(player, 0.5);
            Equal(TimeSpan.FromSeconds(1), player.Position);

            // Methods; a click on the video toggles too.
            player.Play();
            Advance(player, 0.5);
            Equal(TimeSpan.FromSeconds(1.5), player.Position);
            Point video = PointIn(player, new Point(240, 100));
            Click(window, video);
            False(player.IsPlaying);
            player.Stop();
            Equal(TimeSpan.Zero, player.Position);
            Equal(TimeSpan.Zero, player.Media.Position);
            Equal(MediaPlayerViewState.Paused, player.State);

            // Position binds two way: setting it seeks.
            player.Position = TimeSpan.FromSeconds(2.5);
            Equal(TimeSpan.FromSeconds(2.5), player.Media.Position);
            Equal("0:02 / 0:04", stage.Time.Text);
            player.Seek(TimeSpan.FromSeconds(9));
            Equal(TimeSpan.FromSeconds(4), player.Position);
        });
    }

    [Test]
    public void SeekBar_ClickJumps_DragScrubs()
    {
        WithManualClock(() =>
        {
            MediaPlayerView player = Opened(out HeadlessWindow window, Video(duration: 8));
            MediaSlider seek = player.Stage.Seek;
            True(seek.IsVisible && seek.IsEnabled);
            Equal(8.0, seek.Maximum);

            // A click jumps.
            Click(window, OnTrack(seek, 0.75));
            Near(6, player.Position.TotalSeconds, 0.1);
            Near(6, player.Media.Position.TotalSeconds, 0.1);
            False(seek.IsDragging);

            // Dragging while playing scrubs (the media pauses under the thumb), then playback goes on from the drop.
            player.Play();
            Point from = OnTrack(seek, 0.25), to = OnTrack(seek, 0.5);
            window.MouseMove(from.X, from.Y);
            window.MouseDown(from.X, from.Y);
            DoEvents();
            True(seek.IsDragging);
            Near(2, player.Position.TotalSeconds, 0.1);
            Point mid = OnTrack(seek, 0.375);
            window.MouseMove(mid.X, mid.Y);
            DoEvents();
            Near(3, player.Position.TotalSeconds, 0.1);
            Near(3, player.Media.Position.TotalSeconds, 0.1);
            Fake.Advance(TimeSpan.FromSeconds(1));
            DoEvents();
            Near(3, player.Media.Position.TotalSeconds, 0.1);
            window.MouseMove(to.X, to.Y);
            window.MouseUp(to.X, to.Y);
            DoEvents();
            False(seek.IsDragging);
            Near(4, player.Position.TotalSeconds, 0.1);
            True(player.IsPlaying);
            Advance(player, 1);
            Near(5, player.Position.TotalSeconds, 0.1);

            // The keyboard on the focused seek bar: the seek step.
            seek.Focus();
            Press(window, Key.Left);
            Near(0, player.Position.TotalSeconds, 0.1);
        });
    }

    [Test]
    public void Volume_Mute_AndSpeed()
    {
        WithManualClock(() =>
        {
            MediaPlayerView player = Opened(out HeadlessWindow window, Video(duration: 20), width: 560, height: 315);
            MediaStage stage = player.Stage;
            Equal(0.5, player.Volume);
            True(stage.Volume.IsVisible);

            // The mute button and the volume slider.
            Click(window, Center(stage.MuteButton));
            True(player.IsMuted);
            True(player.Media.IsMuted);
            Equal(0.0, stage.Volume.Value);
            Equal("Unmute", stage.MuteButton.AccessibleName);
            Click(window, OnTrack(stage.Volume, 0.8));
            False(player.IsMuted);
            Near(0.8, player.Volume, 0.02);
            Near(0.8, player.Media.Volume, 0.02);
            player.Volume = 3;
            Equal(1.0, player.Volume);

            // The speed menu: the speeds, the current one checked; a choice sets the speed of the media.
            Click(window, Center(stage.SpeedButton));
            ContextMenu menu = stage.SpeedMenu;
            True(menu is not null && menu.IsOpen);
            Equal("0.5×,Normal,1.25×,1.5×,2×", string.Join(",", menu.Items.OfType<MenuItem>().Select(i => i.Header)));
            True(menu.Items.OfType<MenuItem>().Single(i => i.IsChecked).Header.Equals("Normal"));
            MenuItem fast = menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "1.5×");
            fast.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            DoEvents();
            Equal(1.5, player.SpeedRatio);
            Equal(1.5, player.Media.SpeedRatio);
            Equal("1.5×", stage.SpeedButton.Label);
            player.Play();
            Advance(player, 2);
            Near(3, player.Position.TotalSeconds, 0.05);
            player.Pause();

            // Shift+. and Shift+, step through the speeds.
            player.Focus();
            Press(window, Key.OemPeriod, KeyModifiers.Shift);
            Equal(2.0, player.SpeedRatio);
            Press(window, Key.OemPeriod, KeyModifiers.Shift);
            Equal(2.0, player.SpeedRatio);
            Press(window, Key.OemComma, KeyModifiers.Shift);
            Press(window, Key.OemComma, KeyModifiers.Shift);
            Equal(1.25, player.SpeedRatio);
        });
    }

    [Test]
    public void Ended_ThenReplay_AndFailure_WithRetry()
    {
        WithManualClock(() =>
        {
            var events = new List<string>();
            MediaPlayerView player = Opened(out HeadlessWindow window, Video(duration: 2), setup: p =>
            {
                p.MediaEnded += (_, _) => events.Add("ended");
                p.MediaFailed += (_, e) => events.Add("failed:" + e.ErrorException.GetType().Name);
            });
            MediaStage stage = player.Stage;
            player.Play();
            Advance(player, 2.5);
            WaitUntil(() => player.State == MediaPlayerViewState.Ended);
            False(player.IsPlaying);
            Equal(TimeSpan.FromSeconds(2), player.Position);
            Equal("Replay", stage.PlayButton.AccessibleName);
            True(stage.BigPlay.IsVisible);
            Equal("ended", string.Join(",", events));

            // Play after the end starts again.
            Click(window, Center(stage.BigPlay));
            True(player.IsPlaying);
            Equal(MediaPlayerViewState.Playing, player.State);
            Advance(player, 0.5);
            Near(0.5, player.Position.TotalSeconds, 0.01);

            // A failure: the error, its reason and Retry; the transport is disabled.
            player.Source = new Uri("headless://fail?reason=notfound");
            WaitUntil(() => player.State == MediaPlayerViewState.Failed);
            True(player.ErrorMessage.Contains("was not found"), player.ErrorMessage);
            Equal("ended,failed:FileNotFoundException", string.Join(",", events));
            True(stage.Retry.IsVisible);
            True(stage.ErrorText.IsVisible);
            Equal("This media could not be played.", stage.ErrorText.Text);
            False(stage.Seek.IsVisible);
            False(player.IsPlaying);
            player.Play();
            False(player.IsPlaying);
            Snapshot(window, MediaGroup, "MediaPlayerView.error");

            // Retry opens the source again (it fails again here).
            events.Clear();
            Click(window, Center(stage.Retry));
            WaitUntil(() => events.Count > 0);
            Equal("failed:FileNotFoundException", string.Join(",", events));

            // A working source clears the error.
            player.Source = Video(duration: 3);
            WaitUntil(() => player.State == MediaPlayerViewState.Paused);
            Equal(null, player.ErrorMessage);
            False(stage.Retry.IsVisible);
        });
    }

    [Test]
    public void AudioOnlyMedia_SwitchesToTheCompactLayout()
    {
        WithManualClock(() =>
        {
            // The URI does not tell: the video layout until the media opens without video.
            var player = new MediaPlayerView { Source = new Uri("headless://audio?duration=3"), Width = 400, Title = "Morning Tone", Subtitle = "Test Signal Orchestra" };
            True(!player.IsAudioLayout || player.State != MediaPlayerViewState.Loading);
            HeadlessWindow window = Host(player, 440, 300, padding: new Thickness(20));
            WaitUntil(() => player.State == MediaPlayerViewState.Paused);
            DoEvents();
            False(player.HasVideo);
            True(player.IsAudioLayout);
            True(player.ActualHeight < 160, player.ActualHeight.ToString());
            MediaStage stage = player.Stage;
            True(stage.Title.IsVisible && stage.Subtitle.IsVisible);
            False(stage.BigPlay.IsVisible);
            False(stage.FullScreenButton.IsVisible);
            True(stage.BackButton.IsVisible && stage.ForwardButton.IsVisible);
            Equal("0:00", stage.CurrentTime.Text);
            Equal("0:03", stage.TotalTime.Text);

            // The controls never hide in the audio layout.
            player.ControlsHideDelay = TimeSpan.FromMilliseconds(30);
            Click(window, Center(stage.PlayButton));
            True(player.IsPlaying);
            Wait(150);
            True(player.AreControlsVisible);
            True(stage.Seek.IsVisible);
            Advance(player, 1);
            Equal("0:01", stage.CurrentTime.Text);

            // The skip buttons seek by SkipStep (10 s, clamped).
            Click(window, Center(stage.BackButton));
            Equal(TimeSpan.Zero, player.Position);
            Click(window, Center(stage.ForwardButton));
            Equal(TimeSpan.FromSeconds(3), player.Position);

            // Full screen is for video.
            player.IsFullScreen = true;
            False(player.IsFullScreen);

            // Mode Video forces the video layout; an audio extension picks the audio layout before opening.
            player.Mode = MediaPlayerViewMode.Video;
            DoEvents();
            False(player.IsAudioLayout);
            True(MediaPlayerView.LooksLikeAudio(new Uri("file:///music/song.MP3")));
            True(MediaPlayerView.LooksLikeAudio(new Uri("https://example.com/a/b.ogg?x=1")));
            False(MediaPlayerView.LooksLikeAudio(new Uri("https://example.com/clip.mp4")));
            True(MediaPlayerView.LooksLikeAudio(new Uri("tone.wav", UriKind.Relative)));
        });
    }

    [Test]
    public void Poster_ShowsBeforePlayback()
    {
        WithManualClock(() =>
        {
            MediaPlayerView player = Opened(out HeadlessWindow window, Video(duration: 4, width: 80, height: 60), width: 320, height: 180, setup: p => p.Poster = Poster());
            True(player.ShowsPoster);
            Equal(0.0, player.Media.Opacity);

            // The poster's sky (not the fake frame's red quarter) at the top left.
            Point topLeft = PointIn(player, new Point(30, 20));
            Color sky = PixelAt(window, (int)topLeft.X, (int)topLeft.Y);
            True(sky.B > sky.R, sky.ToString());

            player.Play();
            DoEvents();
            False(player.ShowsPoster);
            Equal(1.0, player.Media.Opacity);
            Advance(player, 0.3);
            player.Pause();
            DoEvents();
            Point red = PointIn(player, new Point(60, 50));
            Color frame = PixelAt(window, (int)red.X, (int)red.Y);
            True(frame.R > 200 && frame.G < 60, frame.ToString());

            // Stop goes back to the poster.
            player.Stop();
            True(player.ShowsPoster);
        });
    }

    [Test]
    public void KeyboardShortcuts_AndMediaCommands()
    {
        WithManualClock(() =>
        {
            MediaPlayerView player = Opened(out HeadlessWindow window, Video(duration: 60));
            player.Focus();
            DoEvents();
            True(player.IsKeyboardFocused);

            Press(window, Key.Space);
            True(player.IsPlaying);
            Press(window, Key.K);
            False(player.IsPlaying);
            Press(window, Key.Right);
            Equal(TimeSpan.FromSeconds(5), player.Position);
            Press(window, Key.L);
            Equal(TimeSpan.FromSeconds(15), player.Position);
            Press(window, Key.Left);
            Equal(TimeSpan.FromSeconds(10), player.Position);
            Press(window, Key.J);
            Equal(TimeSpan.Zero, player.Position);
            Press(window, Key.End);
            Equal(TimeSpan.FromSeconds(60), player.Position);
            Press(window, Key.Home);
            Equal(TimeSpan.Zero, player.Position);

            Press(window, Key.Up);
            Near(0.55, player.Volume, 1e-9);
            Press(window, Key.Down);
            Press(window, Key.Down);
            Near(0.45, player.Volume, 1e-9);
            Press(window, Key.M);
            True(player.IsMuted);
            Press(window, Key.M);
            False(player.IsMuted);

            // The focus ring of the player.
            True(player.ShowsFocus);

            // Routed media commands.
            MediaCommands.TogglePlayPause.Execute(null, player);
            True(player.IsPlaying);
            MediaCommands.Pause.Execute(null, player);
            False(player.IsPlaying);
            MediaCommands.MuteVolume.Execute(null, player);
            True(player.IsMuted);
            MediaCommands.IncreaseVolume.Execute(null, player);
            False(player.IsMuted);
            Near(0.5, player.Volume, 1e-9);
            MediaCommands.DecreaseVolume.Execute(null, player);
            Near(0.45, player.Volume, 1e-9);
            MediaCommands.Play.Execute(null, player);
            True(player.IsPlaying);
            MediaCommands.Stop.Execute(null, player);
            False(player.IsPlaying);
            True(MediaCommands.Stop.CanExecute(null, player));
            player.Source = null;
            DoEvents();
            False(MediaCommands.Stop.CanExecute(null, player));
            Equal(MediaPlayerViewState.Closed, player.State);

            // Tab reaches the transport buttons; Space on a focused button activates that button.
            player.Source = Video(duration: 60);
            WaitUntil(() => player.State == MediaPlayerViewState.Paused);
            player.Stage.StopButton.Focus();
            DoEvents();
            Press(window, Key.Tab);
            True(player.Stage.MuteButton.IsKeyboardFocused);
            Press(window, Key.Space);
            True(player.IsMuted);
            False(player.IsPlaying);
        });
    }

    [Test]
    public void FullScreen_HostsTheVideo_AndEscapeComesBack()
    {
        WithManualClock(() =>
        {
            var opened = 0;
            MediaPlayerView player = Opened(out HeadlessWindow window, setup: p => p.MediaOpened += (_, _) => opened++);
            int windows = Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible);
            player.Focus();
            Press(window, Key.F);
            True(player.IsFullScreen);
            Window full = player.FullScreenWindow;
            True(full is not null && full.IsVisible);
            Equal(WindowState.Maximized, full.WindowState);
            Equal(WindowStyle.None, full.WindowStyle);
            True(ReferenceEquals(full.Content, player.Stage));
            Equal(windows + 1, Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible));
            HeadlessWindow fullWindow = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible);
            DoEvents();
            True(player.Stage.ActualWidth > 480, player.Stage.ActualWidth.ToString());
            Equal("Exit full screen", player.Stage.FullScreenButton.AccessibleName);

            // Keys in the full screen window reach the player (its routed events continue to the player).
            fullWindow.Key(KeyInterop.VirtualKeyFromKey(Key.Space));
            DoEvents();
            True(player.IsPlaying);
            Advance(player, 1);
            Equal(TimeSpan.FromSeconds(1), player.Position);

            // The media keeps playing through the switch, and a new source still raises MediaOpened on the player.
            player.Source = Video(duration: 5);
            WaitUntil(() => opened == 2);
            True(player.IsFullScreen);

            fullWindow.Key(KeyInterop.VirtualKeyFromKey(Key.Escape));
            DoEvents();
            False(player.IsFullScreen);
            True(ReferenceEquals(System.Windows.Media.VisualTreeHelper.GetParent(player.Stage), player));
            Near(480, player.Stage.ActualWidth, 0.5);
            Equal(windows, Windowing.Windows.Count(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible));

            // The full screen button; closing the window by other means also comes back.
            Click(window, Center(player.Stage.FullScreenButton));
            True(player.IsFullScreen);
            player.FullScreenWindow.Close();
            DoEvents();
            False(player.IsFullScreen);
            True(ReferenceEquals(System.Windows.Media.VisualTreeHelper.GetParent(player.Stage), player));
        });
    }

    [Test]
    public void ControlsHide_WhilePlaying_AndComeBackOnPointerMoves()
    {
        WithManualClock(() =>
        {
            // The hide delay is a dispatcher timer on the machine's time: short (400 ms) where the test waits for the
            // controls to hide or to stay for longer than it, long (a minute) where it looks at controls just shown
            // (on a slow machine the frames after a pointer move took longer than the short delay).
            TimeSpan soon = TimeSpan.FromMilliseconds(400), later = TimeSpan.FromMinutes(1);
            MediaPlayerView player = Opened(out HeadlessWindow window, setup: p => p.ControlsHideDelay = soon);
            MediaStage stage = player.Stage;

            // Paused: the controls stay.
            Wait(200);
            True(player.AreControlsVisible);

            player.Play();
            Point away = PointIn(player, new Point(240, 60));
            window.MouseMove(away.X, away.Y);
            WaitUntil(() => !player.AreControlsVisible, 3000);
            False(stage.Seek.IsVisible);
            False(stage.PlayButton.IsVisible);

            // A pointer move shows them again.
            player.ControlsHideDelay = later;
            False(player.AreControlsVisible);
            window.MouseMove(away.X + 10, away.Y + 5);
            DoEvents();
            True(player.AreControlsVisible);
            True(stage.Seek.IsVisible);

            // The pointer over the controls keeps them.
            Point bar = Center(stage.MuteButton);
            window.MouseMove(bar.X, bar.Y);
            player.ControlsHideDelay = soon;
            Wait(900);
            True(player.AreControlsVisible);

            // A touch on hidden controls shows them without pausing.
            window.MouseMove(away.X, away.Y);
            WaitUntil(() => !player.AreControlsVisible, 3000);
            player.ControlsHideDelay = later;
            window.Tap(away.X, away.Y);
            DoEvents();
            True(player.AreControlsVisible);
            True(player.IsPlaying);

            // A second touch on the video hides them again, still without pausing.
            window.Tap(away.X, away.Y);
            DoEvents();
            False(player.AreControlsVisible);
            True(player.IsPlaying);
            window.Tap(away.X, away.Y);
            DoEvents();
            True(player.AreControlsVisible);

            // Pausing keeps them shown.
            player.Pause();
            Wait(200);
            True(player.AreControlsVisible);
        });
    }

    [Test]
    public void Automation_PlayPauseToggle_SeekAndVolumeRanges()
    {
        WithManualClock(() =>
        {
            MediaPlayerView player = Opened(out HeadlessWindow window, Video(duration: 10), setup: p => p.Title = "Clip");
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(player);
            Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            Equal("Clip", peer.GetName());
            Equal("MediaPlayerView", peer.GetClassName());
            var toggle = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle);
            Equal(ToggleState.Off, toggle.ToggleState);
            toggle.Toggle();
            True(player.IsPlaying);
            Equal(ToggleState.On, toggle.ToggleState);
            toggle.Toggle();
            False(player.IsPlaying);

            List<AutomationPeer> all = [];
            void Walk(AutomationPeer p)
            {
                foreach (AutomationPeer child in p.GetChildren() ?? [])
                {
                    all.Add(child);
                    Walk(child);
                }
            }

            Walk(peer);
            // The play/pause button (before playback the big play button over the video is a second "Play" button).
            AutomationPeer play = all.OfType<UIElementAutomationPeer>().Single(p => p.Owner == player.Stage.PlayButton);
            Equal(AutomationControlType.Button, play.GetAutomationControlType());
            True(play.GetPattern(PatternInterface.Invoke) is not null);
            True(play.GetPattern(PatternInterface.Toggle) is not null);
            ((IInvokeProvider)play.GetPattern(PatternInterface.Invoke)).Invoke();
            True(player.IsPlaying);
            Equal("Pause", play.GetName());
            Equal(ToggleState.On, ((IToggleProvider)play.GetPattern(PatternInterface.Toggle)).ToggleState);
            player.Pause();

            AutomationPeer seek = all.Single(p => p.GetName() == "Seek");
            Equal(AutomationControlType.Slider, seek.GetAutomationControlType());
            var seekRange = (IRangeValueProvider)seek.GetPattern(PatternInterface.RangeValue);
            Equal(10.0, seekRange.Maximum);
            False(seekRange.IsReadOnly);
            seekRange.SetValue(4);
            Equal(TimeSpan.FromSeconds(4), player.Position);
            Equal(4.0, seekRange.Value);
            Equal("0:04 of 0:10", seek.GetItemStatus());

            AutomationPeer volume = all.Single(p => p.GetName() == "Volume");
            var volumeRange = (IRangeValueProvider)volume.GetPattern(PatternInterface.RangeValue);
            Equal(1.0, volumeRange.Maximum);
            volumeRange.SetValue(0.3);
            Near(0.3, player.Volume, 1e-9);
            Equal("30%", volume.GetItemStatus());
            Throws<ArgumentOutOfRangeException>(() => volumeRange.SetValue(2));

            AutomationPeer mute = all.Single(p => p.GetName() == "Mute");
            ((IToggleProvider)mute.GetPattern(PatternInterface.Toggle)).Toggle();
            True(player.IsMuted);
            True(all.Any(p => p.GetName() == "Playback speed: 1×"));
            True(all.Any(p => p.GetName() == "Full screen"));

            // Texts follow the localizable properties.
            player.PlayText = "Abspielen";
            player.Stop();
            DoEvents();
            Equal("Abspielen", player.Stage.PlayButton.AccessibleName);
            player.Title = null;
            Equal("Media player", peer.GetName());
        });
    }

    [Test]
    public void TouchSizes_FollowTheMobileThemes()
    {
        foreach ((string theme, double size) in new[] { ("iOS.Light", 44.0), ("Android.Light", 48.0), (null, 32.0) })
        {
            var player = new MediaPlayerView { Source = Video(), Width = 480, Height = 270 };
            var window = new Window { Width = 520, Height = 310, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = player };
            if (theme is not null)
            {
#pragma warning disable WPF0001
                window.ThemeMode = new ThemeMode(theme);
#pragma warning restore WPF0001
            }

            window.Show();
            WaitUntil(() => player.State == MediaPlayerViewState.Paused);
            DoEvents();
            Equal(size, player.Stage.PlayButton.ActualWidth);
            Equal(size, player.Stage.MuteButton.ActualHeight);
            True(player.Stage.IsTouch == size >= 40);
            window.Close();
            DoEvents();
        }

        CloseWindows();
    }

    /// <summary>The video layout, paused with the controls shown, light and dark.</summary>
    [Test]
    public void Snapshots_Video()
    {
        WithManualClock(() =>
        {
            foreach (bool dark in new[] { false, true })
            {
                var player = new MediaPlayerView
                {
                    Source = Video(duration: 214, width: 160, height: 90),
                    Width = 560,
                    Height = 315,
                    Title = "Colour bars, take 3",
                    Subtitle = "Test pattern · Headless studio",
                    Volume = 0.7,
                };
                var poster = new MediaPlayerView
                {
                    Source = Video(duration: 95, width: 160, height: 90),
                    Width = 272,
                    Height = 153,
                    Poster = Poster(),
                    Title = "Dusk over the hills",
                };
                var failed = new MediaPlayerView { Source = new Uri("headless://fail?reason=format"), Width = 272, Height = 153 };
                var grid = new StackPanel
                {
                    Children =
                    {
                        player,
                        new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0), Children = { poster, new Border { Width = 16 }, failed } },
                    },
                };
                HeadlessWindow window = Host(grid, 592, 532, dark, new Thickness(16));
                WaitUntil(() => player.State == MediaPlayerViewState.Paused && poster.State == MediaPlayerViewState.Paused && failed.State == MediaPlayerViewState.Failed);
                player.Play();
                Advance(player, 1.2);
                player.Pause();
                player.Seek(TimeSpan.FromSeconds(83));
                DoEvents();
                Point hover = Center(player.Stage.Volume);
                window.MouseMove(hover.X, hover.Y);
                DoEvents();
                Snapshot(window, MediaGroup, $"MediaPlayerView.video.{(dark ? "dark" : "light")}");
                CloseWindows();
            }
        });
    }

    /// <summary>The audio layout (with artwork, without, failed), light and dark.</summary>
    [Test]
    public void Snapshots_Audio()
    {
        WithManualClock(() =>
        {
            foreach (bool dark in new[] { false, true })
            {
                var song = new MediaPlayerView { Source = new Uri("headless://audio?duration=245"), Width = 420, Title = "Golden Hour", Subtitle = "The Headless Quartet", Poster = Poster(square: true), Volume = 0.6 };
                var podcast = new MediaPlayerView { Source = new Uri("headless://audio?duration=3725"), Width = 420, Title = "Episode 42: Rendering video in software", Subtitle = "WPF NT Podcast", SpeedRatio = 1.25 };
                var failed = new MediaPlayerView { Source = new Uri("headless://fail?reason=notfound"), Mode = MediaPlayerViewMode.Audio, Width = 420, Title = "Missing track", Subtitle = "Unknown artist" };
                var column = Column(16, song, podcast, failed);
                HeadlessWindow window = Host(column, 452, 540, dark, new Thickness(16));
                WaitUntil(() => song.State == MediaPlayerViewState.Paused && podcast.State == MediaPlayerViewState.Paused && failed.State == MediaPlayerViewState.Failed);
                song.Play();
                Advance(song, 1);
                song.Seek(TimeSpan.FromSeconds(97));
                podcast.Seek(TimeSpan.FromSeconds(1312));
                DoEvents();
                True(song.IsAudioLayout && podcast.IsAudioLayout && failed.IsAudioLayout);
                Snapshot(window, MediaGroup, $"MediaPlayerView.audio.{(dark ? "dark" : "light")}");
                song.Pause();
                CloseWindows();
            }
        });
    }

    /// <summary>The Android, iOS and Fluent looks: an audio card and a video, light and dark.</summary>
    [Test]
    public void Snapshots_Themes()
    {
        WithManualClock(() =>
        {
            foreach (string theme in new[] { "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark", "Light", "Dark" })
            {
                var song = new MediaPlayerView { Source = new Uri("headless://audio?duration=245"), Width = 380, Title = "Golden Hour", Subtitle = "The Headless Quartet", Poster = Poster(square: true) };
                var video = new MediaPlayerView { Source = Video(duration: 214, width: 160, height: 90), Width = 380, Height = 214, Title = "Colour bars, take 3" };
                var panel = new StackPanel { Margin = new Thickness(16), Children = { song, new Border { Height = 16 }, video } };
                var window = new Window { Width = 412, Height = 470, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = panel };
#pragma warning disable WPF0001
                window.ThemeMode = new ThemeMode(theme);
#pragma warning restore WPF0001
                window.Show();
                HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
                WaitUntil(() => song.State == MediaPlayerViewState.Paused && video.State == MediaPlayerViewState.Paused);
                song.Seek(TimeSpan.FromSeconds(97));
                video.Play();
                Advance(video, 0.5);
                video.Pause();
                video.Seek(TimeSpan.FromSeconds(61));
                DoEvents();
                string name = theme.Replace("Light", "light").Replace("Dark", "dark");
                Snapshot(headless, MediaGroup, $"MediaPlayerView.theme.{(name.Contains('.') ? name : "Fluent." + name)}");
                window.Close();
                DoEvents();
            }

            CloseWindows();
        });
    }
}
