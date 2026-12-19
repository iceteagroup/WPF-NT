// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

/// <summary>
/// The surface of a <see cref="MediaPlayerView"/>: the video (its <see cref="MediaElement"/>), the poster, the scrims and
/// the controls, laid out as the video layout or the compact audio layout. While the player is full screen it is the
/// content of the full screen window.
/// </summary>
internal sealed class MediaStage : VisualControl
{
    private readonly MediaPlayerView _owner;
    private readonly MediaElement _media;
    private readonly MediaScrimLayer _scrim;
    private readonly List<UIElement> _children = [];
    private readonly Dictionary<UIElement, bool> _wanted = [];
    private readonly HashSet<UIElement> _dropped = [];
    private ContextMenu _speedMenu;
    private bool _wasPlaying;
    private Rect _artwork = Rect.Empty, _errorIcon = Rect.Empty;
    private double _barTop;

    static MediaStage()
    {
        FocusableProperty.OverrideMetadata(typeof(MediaStage), new FrameworkPropertyMetadata(false));
    }

    internal MediaStage(MediaPlayerView owner, MediaElement media)
    {
        _owner = owner;
        _media = media;
        _scrim = new MediaScrimLayer(this);
        Title = new MediaText(this, MediaTextRole.Title, 15, FontWeights.SemiBold);
        Subtitle = new MediaText(this, MediaTextRole.Subtitle, 13, FontWeights.Normal);
        BigPlay = new MediaButton(this, MediaButtonKind.Big, () => _owner.TogglePlayPause());
        Spinner = new MediaSpinner(this);
        ErrorText = new MediaText(this, MediaTextRole.Error, 15, FontWeights.SemiBold) { Alignment = TextAlignment.Center, MaxLines = 2 };
        ErrorDetail = new MediaText(this, MediaTextRole.ErrorDetail, 12, FontWeights.Normal) { Alignment = TextAlignment.Center, MaxLines = 2 };
        Retry = new MediaButton(this, MediaButtonKind.Action, () => _owner.Retry());
        Seek = new MediaSlider(this) { ThumbOnHover = true };
        Seek.DragStarted = OnSeekStarted;
        Seek.Changing = OnSeekChanging;
        Seek.Committed = OnSeekCommitted;
        CurrentTime = new MediaText(this, MediaTextRole.Time, 11, FontWeights.Normal);
        TotalTime = new MediaText(this, MediaTextRole.Time, 11, FontWeights.Normal) { Alignment = TextAlignment.Right };
        PlayButton = new MediaButton(this, MediaButtonKind.Plain, () => _owner.TogglePlayPause()) { Toggled = () => _owner.IsPlaying };
        StopButton = new MediaButton(this, MediaButtonKind.Plain, () => _owner.Stop()) { Icon = MediaGlyphs.Stop };
        BackButton = new MediaButton(this, MediaButtonKind.Plain, () => _owner.SeekBy(-_owner.SkipStep)) { Icon = MediaGlyphs.SkipBack };
        ForwardButton = new MediaButton(this, MediaButtonKind.Plain, () => _owner.SeekBy(_owner.SkipStep)) { Icon = MediaGlyphs.SkipForward };
        MuteButton = new MediaButton(this, MediaButtonKind.Plain, () =>
        {
            if (_owner.IsMuted || _owner.Volume > 0)
            {
                _owner.IsMuted = !_owner.IsMuted;
            }
            else
            {
                _owner.Volume = 0.5;
            }
        })
        { Toggled = () => _owner.IsMuted };
        Volume = new MediaSlider(this) { SmallChange = 0.05, LargeChange = 0.2, Neutral = true };
        Volume.Changing = v => SetVolume(v);
        Volume.Committed = v => SetVolume(v);
        Time = new MediaText(this, MediaTextRole.Time, 12, FontWeights.Normal) { Alignment = TextAlignment.Center };
        SpeedButton = new MediaButton(this, MediaButtonKind.Text, OpenSpeedMenu);
        FullScreenButton = new MediaButton(this, MediaButtonKind.Plain, () => _owner.IsFullScreen = !_owner.IsFullScreen) { Toggled = () => _owner.IsFullScreen };

        // Children in drawing (and tab) order: the video, the scrims, then the controls.
        foreach (UIElement child in new UIElement[]
        {
            _media, _scrim, Title, Subtitle, Spinner, BigPlay, ErrorText, ErrorDetail, Retry, Seek, CurrentTime, TotalTime,
            PlayButton, StopButton, BackButton, ForwardButton, MuteButton, Volume, Time, SpeedButton, FullScreenButton,
        })
        {
            _children.Add(child);
            AddVisualChild(child);
            AddLogicalChild(child);
        }

        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
    }

    internal MediaText Title { get; }

    internal MediaText Subtitle { get; }

    internal MediaButton BigPlay { get; }

    internal MediaSpinner Spinner { get; }

    internal MediaText ErrorText { get; }

    internal MediaText ErrorDetail { get; }

    internal MediaButton Retry { get; }

    internal MediaSlider Seek { get; }

    internal MediaText CurrentTime { get; }

    internal MediaText TotalTime { get; }

    internal MediaButton PlayButton { get; }

    internal MediaButton StopButton { get; }

    internal MediaButton BackButton { get; }

    internal MediaButton ForwardButton { get; }

    internal MediaButton MuteButton { get; }

    internal MediaSlider Volume { get; }

    internal MediaText Time { get; }

    internal MediaButton SpeedButton { get; }

    internal MediaButton FullScreenButton { get; }

    internal MediaPlayerView Owner => _owner;

    /// <summary>The speed menu (while open).</summary>
    internal ContextMenu SpeedMenu => _speedMenu;

    /// <summary>Whether the seek bar is being dragged.</summary>
    internal bool IsScrubbing => Seek.IsDragging;

    /// <summary>Whether the controls must stay: the pointer is over them, one has the keyboard focus, or the speed menu is open.</summary>
    internal bool KeepsControls =>
        IsScrubbing || _speedMenu?.IsOpen == true
        || BarParts.Any(p => p.IsMouseOver || p.IsKeyboardFocusWithin)
        || (IsMouseOver && Mouse.GetPosition(this).Y >= _barTop);

    private IEnumerable<UIElement> BarParts => [Seek, PlayButton, StopButton, BackButton, ForwardButton, MuteButton, Volume, SpeedButton, FullScreenButton, Retry];

    #region Look

    /// <summary>The theme family (from the resources of the applied theme).</summary>
    internal MediaLook Look { get; private set; }

    /// <summary>Whether the controls are drawn over the video (light on dark) rather than on the themed card.</summary>
    internal bool IsOverlay => !_owner.IsAudioLayout;

    /// <summary>Whether the buttons are touch sized (a mobile theme, or a large <see cref="MediaPlayerView.ButtonSize"/>).</summary>
    internal bool IsTouch => ButtonExtent >= 40;

    /// <summary>The button size: <see cref="MediaPlayerView.ButtonSize"/>, else the theme's minimum touch target, else 32.</summary>
    internal double ButtonExtent { get; private set; } = 32;

    private void UpdateLook()
    {
        Look = TryFindResource("iOS.MinTouchSize") is double ? MediaLook.Ios
            : TryFindResource("Material.TouchTarget") is double ? MediaLook.Material
            : TryFindResource("ControlCornerRadius") is CornerRadius && TryFindResource("AccentFillColorDefaultBrush") is Brush ? MediaLook.Fluent
            : MediaLook.Default;
        double size = _owner.ButtonSize;
        if (double.IsNaN(size))
        {
            size = Look switch
            {
                MediaLook.Ios => TryFindResource("iOS.MinTouchSize") is double ios ? Math.Max(44, ios) : 44,
                MediaLook.Material => TryFindResource("Material.TouchTarget") is double material ? Math.Max(44, material) : 48,
                _ => 32,
            };
        }

        ButtonExtent = size;
    }

    internal Color PrimaryColor => _owner.Palette("MediaPlayerView.Primary", "#4F46E5", "#8B85FF", "AccentFillColorDefaultBrush");

    internal Color OnPrimaryColor => _owner.Palette("MediaPlayerView.PrimaryText", "#FFFFFF", "#FFFFFF", "TextOnAccentFillColorPrimaryBrush");

    internal Color SurfaceColor => _owner.Palette("MediaPlayerView.Background", "#FFFFFF", "#252932", "SolidBackgroundFillColorQuarternaryBrush");

    /// <summary>The color of icons and texts: white over video, the theme's text on the card.</summary>
    internal Color ForegroundColor => IsOverlay
        ? _owner.Palette("MediaPlayerView.OverlayText", "#FFFFFF", "#FFFFFF")
        : _owner.Palette("MediaPlayerView.Text", "#13213B", "#E8ECF4", "TextFillColorPrimaryBrush");

    internal Color MutedColor => IsOverlay
        ? VisualPaint.Alpha(ForegroundColor, 0.82)
        : _owner.Palette("MediaPlayerView.Muted", "#5B6578", "#A3ACBE", "TextFillColorSecondaryBrush");

    internal Color TrackColor => IsOverlay
        ? Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF)
        : _owner.Palette("MediaPlayerView.Track", "#E2E6EE", "#3B414E", "ControlStrongStrokeColorDisabledBrush");

    internal Color BufferedColor => IsOverlay
        ? Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)
        : _owner.Palette("MediaPlayerView.Buffered", "#C2C9D6", "#59606F", "ControlStrongFillColorDisabledBrush");

    internal Color FocusColor => IsOverlay ? Colors.White : _owner.Palette("MediaPlayerView.Focus", "#4F46E5", "#8B85FF", "FocusStrokeColorOuterBrush");

    internal Color TextColor(MediaTextRole role) => role switch
    {
        MediaTextRole.Title => ForegroundColor,
        MediaTextRole.Error => IsOverlay ? Colors.White : DangerColor,
        MediaTextRole.Subtitle when !IsOverlay && _owner.State == MediaPlayerViewState.Failed => DangerColor,
        MediaTextRole.ErrorDetail => IsOverlay ? Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF) : MutedColor,
        _ => MutedColor,
    };

    internal Color DangerColor => _owner.Palette("MediaPlayerView.Danger", "#C42B1C", "#FF8A80", "SystemFillColorCriticalBrush");

    internal bool IsMenuOpen(MediaButton button) => button == SpeedButton && _speedMenu?.IsOpen == true;

    #endregion

    #region State

    /// <summary>Applies the player's state to the parts: icons, names, values, texts and what is shown.</summary>
    internal void UpdateParts()
    {
        MediaPlayerView o = _owner;
        MediaPlayerViewState state = o.State;
        bool audio = o.IsAudioLayout;
        bool failed = state == MediaPlayerViewState.Failed;
        bool ended = state == MediaPlayerViewState.Ended;
        bool controls = o.AreControlsVisible || audio;
        TimeSpan duration = o.Duration;

        PlayButton.Kind = audio ? MediaButtonKind.Filled : MediaButtonKind.Plain;
        PlayButton.Icon = o.IsPlaying ? MediaGlyphs.Pause : ended ? MediaGlyphs.Replay : MediaGlyphs.Play;
        PlayButton.AccessibleName = o.Text(o.IsPlaying ? nameof(o.PauseText) : ended ? nameof(o.ReplayText) : nameof(o.PlayText));
        BigPlay.Icon = ended ? MediaGlyphs.Replay : MediaGlyphs.Play;
        BigPlay.AccessibleName = o.Text(ended ? nameof(o.ReplayText) : nameof(o.PlayText));
        StopButton.AccessibleName = o.Text(nameof(o.StopText));
        int skip = (int)Math.Round(o.SkipStep.TotalSeconds);
        BackButton.Label = ForwardButton.Label = skip.ToString(Globalization.CultureInfo.CurrentCulture);
        BackButton.AccessibleName = VisualPaint.Format(o.Text(nameof(o.SeekBackText)), skip);
        ForwardButton.AccessibleName = VisualPaint.Format(o.Text(nameof(o.SeekForwardText)), skip);
        bool silent = o.IsMuted || o.Volume <= 0;
        MuteButton.Icon = silent ? MediaGlyphs.Muted : o.Volume < 0.5 ? MediaGlyphs.VolumeLow : MediaGlyphs.VolumeHigh;
        MuteButton.AccessibleName = o.Text(o.IsMuted ? nameof(o.UnmuteText) : nameof(o.MuteText));
        Volume.Maximum = 1;
        if (!Volume.IsDragging)
        {
            Volume.Value = o.IsMuted ? 0 : o.Volume;
        }

        Volume.AccessibleName = o.Text(nameof(o.VolumeText));
        Volume.ValueText = () => Math.Round((o.IsMuted ? 0 : o.Volume) * 100).ToString(Globalization.CultureInfo.CurrentCulture) + "%";
        Seek.Maximum = duration.TotalSeconds;
        if (!Seek.IsDragging)
        {
            Seek.Value = o.Position.TotalSeconds;
        }

        Seek.Buffered = o.BufferedFraction * duration.TotalSeconds;
        Seek.IsEnabled = duration > TimeSpan.Zero && !failed;
        Seek.SmallChange = o.SeekStep.TotalSeconds;
        Seek.LargeChange = o.SkipStep.TotalSeconds;
        Seek.AccessibleName = o.Text(nameof(o.SeekText));
        Seek.ValueText = () => VisualPaint.Format(o.Text(nameof(o.TimeText)), MediaPlayerView.FormatTime(o.Position, o.Duration), MediaPlayerView.FormatTime(o.Duration, o.Duration));
        string position = MediaPlayerView.FormatTime(o.Position, duration), total = MediaPlayerView.FormatTime(duration, duration);
        Time.Text = position + " / " + total;
        CurrentTime.Text = position;
        TotalTime.Text = total;
        SpeedButton.Label = MediaPlayerView.FormatSpeed(o.SpeedRatio);
        SpeedButton.AccessibleName = o.Text(nameof(o.SpeedText));
        FullScreenButton.Icon = o.IsFullScreen ? MediaGlyphs.ExitFullScreen : MediaGlyphs.FullScreen;
        FullScreenButton.AccessibleName = o.Text(o.IsFullScreen ? nameof(o.ExitFullScreenText) : nameof(o.FullScreenText));
        Retry.Label = o.Text(nameof(o.RetryText));
        Retry.AccessibleName = Retry.Label;
        ErrorText.Text = o.Text(nameof(o.ErrorText));
        ErrorDetail.Text = o.ErrorMessage;
        Title.Text = o.Title;
        Subtitle.Text = audio && failed ? o.Text(nameof(o.ErrorText)) : o.Subtitle;
        // Tab follows the layout's reading order.
        UIElement[] order = audio
            ? [Retry, Seek, StopButton, BackButton, PlayButton, ForwardButton, SpeedButton, MuteButton, Volume]
            : [BigPlay, Retry, Seek, PlayButton, StopButton, MuteButton, Volume, SpeedButton, FullScreenButton];
        for (int i = 0; i < order.Length; i++)
        {
            KeyboardNavigation.SetTabIndex(order[i], i);
        }

        foreach (MediaButton button in new[] { PlayButton, BigPlay, StopButton, BackButton, ForwardButton, MuteButton, SpeedButton, FullScreenButton, Retry })
        {
            button.ToolTip = button == Retry || button == BigPlay ? null : button.AccessibleName;
        }

        // What each layout shows.
        bool hasSource = o.Source is not null;
        bool loading = o.ShowsLoading;
        // Over video a failure replaces the controls; the audio card keeps them, disabled.
        bool bar = audio || (controls && !failed);
        bool startScreen = !o.HasEverPlayed && state == MediaPlayerViewState.Paused;
        Want(Title, !string.IsNullOrEmpty(o.Title) && (audio || (controls && !failed)));
        Want(Subtitle, audio ? !string.IsNullOrEmpty(Subtitle.Text) : !string.IsNullOrEmpty(o.Subtitle) && controls && !failed);
        Want(Spinner, loading && !failed);
        Want(BigPlay, !audio && hasSource && !loading && (startScreen || ended));
        Want(ErrorText, !audio && failed);
        Want(ErrorDetail, !audio && failed && !string.IsNullOrEmpty(o.ErrorMessage));
        Want(Retry, failed);
        Want(Seek, bar);
        Want(CurrentTime, audio && !failed);
        Want(TotalTime, audio && !failed);
        Want(PlayButton, bar);
        Want(StopButton, bar);
        Want(BackButton, audio);
        Want(ForwardButton, audio);
        Want(MuteButton, bar);
        Want(Volume, bar);
        Want(Time, bar);
        Want(SpeedButton, bar);
        Want(FullScreenButton, bar && !audio);
        foreach (MediaButton b in new[] { PlayButton, StopButton, BackButton, ForwardButton, SpeedButton })
        {
            b.IsEnabled = hasSource && !failed && (b != StopButton || state != MediaPlayerViewState.Closed);
        }

        MuteButton.IsEnabled = true;
        FullScreenButton.IsEnabled = !audio;
        _media.Opacity = audio || o.ShowsPoster || failed ? 0 : 1;
        Cursor = o.IsFullScreen && !o.AreControlsVisible ? Cursors.None : null;
        ApplyVisibility();
        foreach (UIElement child in _children)
        {
            if (child != _media)
            {
                child.InvalidateVisual();
            }
        }

        InvalidateVisual();
    }

    private void Want(UIElement part, bool shown) => _wanted[part] = shown;

    private void ApplyVisibility()
    {
        foreach ((UIElement part, bool shown) in _wanted)
        {
            Visibility visibility = shown && !_dropped.Contains(part) ? Visibility.Visible : Visibility.Hidden;
            if (part.Visibility != visibility)
            {
                if (visibility == Visibility.Hidden && part.IsKeyboardFocusWithin)
                {
                    // The focus stays in the player.
                    if (_owner.IsFullScreen)
                    {
                        Keyboard.Focus(Window.GetWindow(this));
                    }
                    else
                    {
                        _owner.Focus();
                    }
                }

                part.Visibility = visibility;
            }
        }
    }

    #endregion

    #region Seek and volume

    private void OnSeekStarted()
    {
        _wasPlaying = _owner.IsPlaying;
        if (_wasPlaying)
        {
            // Scrubbing: the media is paused while the thumb moves and shows the frame under it.
            _media.Pause();
        }

        _owner.ShowControls();
    }

    private void OnSeekChanging(double seconds)
    {
        _media.Position = TimeSpan.FromSeconds(seconds);
        _owner.SetCurrentValue(MediaPlayerView.PositionProperty, TimeSpan.FromSeconds(seconds));
        UpdateParts();
    }

    private void OnSeekCommitted(double seconds)
    {
        _owner.Seek(TimeSpan.FromSeconds(seconds));
        if (_wasPlaying && _owner.State == MediaPlayerViewState.Playing)
        {
            _media.Play();
        }

        _wasPlaying = false;
        _owner.ShowControls();
    }

    private void SetVolume(double value)
    {
        _owner.Volume = Math.Round(value, 4);
        if (_owner.IsMuted && value > 0)
        {
            _owner.IsMuted = false;
        }

        _owner.ShowControls();
    }

    private void OpenSpeedMenu()
    {
        _speedMenu ??= CreateSpeedMenu();
        foreach (MenuItem item in _speedMenu.Items.OfType<MenuItem>())
        {
            double speed = (double)item.Tag;
            item.Header = Math.Abs(speed - 1) < 1e-9 ? _owner.Text(nameof(_owner.NormalSpeedText)) : MediaPlayerView.FormatSpeed(speed);
            item.IsChecked = Math.Abs(speed - _owner.SpeedRatio) < 1e-9;
        }

        _speedMenu.PlacementTarget = SpeedButton;
        _speedMenu.Placement = PlacementMode.Top;
        _speedMenu.IsOpen = true;
        _owner.ShowControls();
        SpeedButton.InvalidateVisual();
    }

    private ContextMenu CreateSpeedMenu()
    {
        var menu = new ContextMenu();
        foreach (double speed in MediaPlayerView.PlaybackSpeeds)
        {
            var item = new MenuItem { IsCheckable = true, Tag = speed };
            item.Click += (_, _) =>
            {
                _owner.SpeedRatio = speed;
                _owner.ShowControls();
            };
            menu.Items.Add(item);
        }

        menu.Closed += (_, _) =>
        {
            SpeedButton.InvalidateVisual();
            _owner.ShowControls();
        };

        // The button is the menu's inheritance context: the menu takes the window's theme.
        SpeedButton.ContextMenu = menu;
        return menu;
    }

    #endregion

    #region Input

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        _owner.ShowControls();
    }

    protected override void OnPreviewTouchDown(TouchEventArgs e)
    {
        base.OnPreviewTouchDown(e);
        if (e.OriginalSource is MediaButton or MediaSlider || _owner.IsAudioLayout)
        {
            // A part: the touch is promoted to the mouse and the part handles it.
            _owner.ShowControls();
            return;
        }

        // A touch on the video shows hidden controls, or hides shown ones over playing video (no play/pause).
        if (_owner.AreControlsVisible && _owner.State == MediaPlayerViewState.Playing)
        {
            _owner.HideControls();
        }
        else
        {
            _owner.ShowControls();
        }

        e.Handled = true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        _owner.ShowControls();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled || !_owner.IsEnabled)
        {
            return;
        }

        e.Handled = true;
        if (!_owner.IsFullScreen)
        {
            _owner.Focus();
        }

        if (_owner.IsAudioLayout || _owner.State == MediaPlayerViewState.Failed)
        {
            return;
        }

        // A click on the video plays or pauses; a double click (its second press toggles back) switches full screen.
        _owner.TogglePlayPause();
        if (e.ClickCount == 2)
        {
            _owner.IsFullScreen = !_owner.IsFullScreen;
        }
    }

    #endregion

    #region Layout

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    protected internal override Collections.IEnumerator LogicalChildren => _children.ToList().GetEnumerator();

    private double SeekHeight => IsTouch ? 28 : 20;

    private double ArtSize => _owner.Poster is null ? 0 : IsTouch ? 72 : 64;

    private double Pad => IsTouch ? 16 : 14;

    private double VolumeWidth => IsTouch ? 96 : 76;

    private double SpeedWidth => Math.Max(IsTouch ? 52 : 44, SpeedButtonTextWidth() + 20);

    private double SpeedButtonTextWidth() => Math.Ceiling(VisualPaint.Measure(SpeedButton, SpeedButton.Label ?? "1×", VisualPaint.UIFont(SpeedButton, 12, FontWeights.SemiBold)).Width);

    protected override Size MeasureOverride(Size constraint)
    {
        UpdateLook();
        foreach (UIElement child in _children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        if (_owner.IsAudioLayout)
        {
            double width = double.IsInfinity(constraint.Width) ? 400 : constraint.Width;
            return new Size(width, Math.Min(constraint.Height, AudioHeight()));
        }

        bool fullScreen = _owner.IsFullScreen;
        double natural = _media.NaturalVideoWidth, naturalHeight = _media.NaturalVideoHeight;
        double aspect = natural > 0 && naturalHeight > 0 ? naturalHeight / natural : 9.0 / 16;
        double w = constraint.Width, h = constraint.Height;
        if (double.IsInfinity(w) && double.IsInfinity(h))
        {
            w = natural > 0 ? Math.Max(320, natural) : 480;
            h = Math.Round(w * aspect);
        }
        else if (double.IsInfinity(h))
        {
            h = Math.Round(w * aspect);
        }
        else if (double.IsInfinity(w))
        {
            w = Math.Round(h / aspect);
        }

        if (!fullScreen)
        {
            // Room for the controls.
            h = Math.Max(h, Math.Min(constraint.Height, ButtonExtent + SeekHeight + 24));
        }

        return new Size(w, h);
    }

    private double AudioHeight()
    {
        double row = Math.Max(ArtSize, TitleBlockHeight());
        return Pad + row + 10 + SeekHeight + 14 + ButtonExtent + 8 + Pad - 6;
    }

    private double TitleBlockHeight()
    {
        double h = 0;
        if (!string.IsNullOrEmpty(Title.Text))
        {
            h += Title.LineHeight;
        }

        if (!string.IsNullOrEmpty(Subtitle.Text))
        {
            h += Subtitle.LineHeight + 2;
        }

        return Math.Max(h, 20);
    }

    protected override Size ArrangeOverride(Size size)
    {
        _dropped.Clear();
        foreach (UIElement child in _children)
        {
            child.Arrange(new Rect(0, 0, 0, 0));
        }

        if (_owner.IsAudioLayout)
        {
            ArrangeAudio(size);
        }
        else
        {
            ArrangeVideo(size);
        }

        _scrim.Arrange(new Rect(size));
        ApplyVisibility();
        bool rounded = !_owner.IsFullScreen;
        Clip = rounded ? VisualPaint.RoundRect(new Rect(size), MediaPlayerView.CornerRadiusFor(Look)) : null;
        _scrim.InvalidateVisual();
        return size;
    }

    private void Place(UIElement part, Rect r)
    {
        switch (part)
        {
            case MediaButton b:
                b.Extent = r.Size;
                break;
            case MediaSlider s:
                s.Extent = r.Size;
                break;
            case MediaSpinner sp:
                sp.Extent = r.Size;
                break;
        }

        part.Arrange(r);
    }

    private void ArrangeVideo(Size size)
    {
        double w = size.Width, h = size.Height, b = ButtonExtent;
        _media.Arrange(new Rect(size));
        double side = IsTouch ? 10 : 8, bottom = IsTouch ? 8 : 4;
        double rowY = h - bottom - b;
        double seekH = SeekHeight;
        double seekY = rowY - seekH + (IsTouch ? 2 : 4);
        _barTop = seekY - 4;
        Place(Seek, new Rect(side - 2, seekY, Math.Max(0, w - (2 * side) + 4), seekH));

        // The row: Play, Stop, Mute, Volume, time | Speed, Full screen; the less important parts give way first.
        double timeW = Time.TextWidth + 12;
        var left = new List<(UIElement Part, double Width, int Drop)>
        {
            (PlayButton, b, 0), (StopButton, b, 3), (MuteButton, b, 0), (Volume, VolumeWidth, 1), (Time, timeW, 4),
        };
        var right = new List<(UIElement Part, double Width, int Drop)> { (SpeedButton, SpeedWidth, 2), (FullScreenButton, b, 0) };
        LayoutRow(side - 2, w - side + 2, rowY, b, left, [], right);

        // Title and artist at the top.
        double titleW = Math.Max(0, w - 32);
        Place(Title, new Rect(16, 12, titleW, Title.LineHeight));
        Place(Subtitle, new Rect(16, 12 + Title.LineHeight + 1, titleW, Subtitle.LineHeight));

        // The middle: the big play button, the spinner, or the error.
        double big = IsTouch ? 72 : 64;
        big = Math.Min(big, Math.Max(32, Math.Min(w, h) - 24));
        Place(BigPlay, new Rect(Math.Round((w - big) / 2), Math.Round((h - big) / 2), big, big));
        double spin = IsTouch ? 52 : 44;
        Place(Spinner, new Rect(Math.Round((w - spin) / 2), Math.Round((h - spin) / 2), spin, spin));

        double textW = Math.Max(0, Math.Min(w - 48, 440));
        double iconH = 36, gap = 10;
        double errorH = ErrorText.HeightFor(textW);
        double detailH = string.IsNullOrEmpty(ErrorDetail.Text) ? 0 : ErrorDetail.HeightFor(textW) + 4;
        double retryH = Math.Max(32, Math.Min(b, 40)), retryW = Math.Ceiling(VisualPaint.Measure(Retry, Retry.Label, VisualPaint.UIFont(Retry, 13, FontWeights.SemiBold)).Width) + 36;
        double block = iconH + gap + errorH + detailH + 14 + retryH;
        if (block > h - 16 && detailH > 0)
        {
            // A small player: the reason gives way first, then the icon.
            _dropped.Add(ErrorDetail);
            block -= detailH;
            detailH = 0;
        }

        if (block > h - 16)
        {
            block -= iconH + gap;
            iconH = 0;
            gap = 0;
        }
        double y = Math.Max(8, Math.Round((h - block) / 2));
        _errorIcon = iconH > 0 ? new Rect(Math.Round((w - iconH) / 2), y, iconH, iconH) : Rect.Empty;
        y += iconH + gap;
        Place(ErrorText, new Rect((w - textW) / 2, y, textW, errorH));
        y += errorH + 4;
        Place(ErrorDetail, new Rect((w - textW) / 2, y, textW, Math.Max(0, detailH - 4)));
        y += detailH + 10;
        Place(Retry, new Rect(Math.Round((w - retryW) / 2), y, retryW, retryH));
        _artwork = Rect.Empty;
    }

    private void ArrangeAudio(Size size)
    {
        double w = size.Width, b = ButtonExtent, p = Pad;
        _media.Arrange(new Rect(0, 0, 0, 0));
        double art = ArtSize;
        double row = Math.Max(art, TitleBlockHeight());
        _artwork = art > 0 ? new Rect(p, p, art, art) : Rect.Empty;
        double textX = art > 0 ? p + art + 14 : p;
        double retryW = 0;
        if (_owner.State == MediaPlayerViewState.Failed)
        {
            retryW = Math.Ceiling(VisualPaint.Measure(Retry, Retry.Label, VisualPaint.UIFont(Retry, 13, FontWeights.SemiBold)).Width) + 32;
            double retryH = Math.Min(b, 36);
            Place(Retry, new Rect(w - p - retryW, p + Math.Round((row - retryH) / 2), retryW, retryH));
            retryW += 12;
        }

        double textW = Math.Max(0, w - textX - p - retryW);
        double block = TitleBlockHeight();
        double ty = p + Math.Round((row - block) / 2);
        if (!string.IsNullOrEmpty(Title.Text))
        {
            Place(Title, new Rect(textX, ty, textW, Title.LineHeight));
            ty += Title.LineHeight + 2;
        }

        Place(Subtitle, new Rect(textX, ty, textW, Subtitle.LineHeight));

        double seekY = p + row + 10;
        double seekH = SeekHeight;
        _barTop = seekY;
        Place(Seek, new Rect(p - 8, seekY, Math.Max(0, w - (2 * p) + 16), seekH));
        double timeY = seekY + seekH - 4;
        double timeH = CurrentTime.LineHeight;
        Place(CurrentTime, new Rect(p, timeY, Math.Max(0, (w / 2) - p), timeH));
        Place(TotalTime, new Rect(w / 2, timeY, Math.Max(0, (w / 2) - p), timeH));

        // The row: Stop | Back, Play, Forward | Speed, Mute, Volume.
        double rowY = timeY + timeH + 2;
        double playSize = _owner.ButtonSize is double fixedSize && !double.IsNaN(fixedSize) ? b : b + (IsTouch ? 8 : 10);
        double rowH = playSize;
        var left = new List<(UIElement Part, double Width, int Drop)> { (StopButton, b, 3) };
        var center = new List<(UIElement Part, double Width, int Drop)> { (BackButton, b, 2), (PlayButton, playSize, 0), (ForwardButton, b, 2) };
        var right = new List<(UIElement Part, double Width, int Drop)> { (SpeedButton, SpeedWidth, 4), (MuteButton, b, 0), (Volume, VolumeWidth, 1) };
        LayoutRow(p - ((b - 24) / 2), w - p + 4, rowY, rowH, left, center, right, b);
        _errorIcon = Rect.Empty;
    }

    /// <summary>
    /// Lays out a row of parts in three groups (left, centered, right) between <paramref name="x0"/> and
    /// <paramref name="x1"/>; parts that do not fit are dropped, lowest <c>Drop</c> first (0: never).
    /// </summary>
    private void LayoutRow(double x0, double x1, double y, double height,
        List<(UIElement Part, double Width, int Drop)> left, List<(UIElement Part, double Width, int Drop)> center,
        List<(UIElement Part, double Width, int Drop)> right, double partHeight = double.NaN)
    {
        const double Gap = 2;
        var all = left.Concat(center).Concat(right).Where(i => _wanted.GetValueOrDefault(i.Part)).ToList();
        double available = x1 - x0;
        double Needed() => all.Where(i => !_dropped.Contains(i.Part)).Sum(i => i.Width + Gap) + (center.Count > 0 ? 24 : 0);
        foreach ((UIElement Part, double Width, int Drop) item in all.Where(i => i.Drop > 0).OrderBy(i => i.Drop))
        {
            if (Needed() <= available)
            {
                break;
            }

            _dropped.Add(item.Part);
        }

        bool Shown((UIElement Part, double Width, int Drop) i) => _wanted.GetValueOrDefault(i.Part) && !_dropped.Contains(i.Part);
        Rect Cell(double x, double width, UIElement part)
        {
            double h = part is MediaText ? height : Math.Min(height, part == PlayButton ? width : double.IsNaN(partHeight) ? height : partHeight);
            return new Rect(x, y + Math.Round((height - h) / 2), width, h);
        }

        double lx = x0;
        foreach ((UIElement Part, double Width, int Drop) item in left.Where(Shown))
        {
            Place(item.Part, Cell(lx, item.Width, item.Part));
            lx += item.Width + Gap;
        }

        double rx = x1;
        foreach ((UIElement Part, double Width, int Drop) item in Enumerable.Reverse(right).Where(Shown))
        {
            rx -= item.Width;
            Place(item.Part, Cell(rx, item.Width, item.Part));
            rx -= Gap;
        }

        List<(UIElement Part, double Width, int Drop)> middle = center.Where(Shown).ToList();
        if (middle.Count > 0)
        {
            double cw = middle.Sum(i => i.Width) + ((middle.Count - 1) * 8);
            double cx = Math.Round(((x0 + x1) / 2) - (cw / 2));
            cx = Math.Max(cx, lx + 4);
            cx = Math.Min(cx, rx - 4 - cw);
            foreach ((UIElement Part, double Width, int Drop) item in middle)
            {
                Place(item.Part, Cell(cx, item.Width, item.Part));
                cx += item.Width + 8;
            }
        }
    }

    #endregion

    #region Painting

    /// <summary>Under the video: the video background and the poster, or the audio card and its artwork.</summary>
    protected override void Paint(DrawingContext dc)
    {
        Rect r = new(0, 0, ActualWidth, ActualHeight);
        double radius = _owner.IsFullScreen ? 0 : MediaPlayerView.CornerRadiusFor(Look);
        if (!_owner.IsAudioLayout)
        {
            VisualPaint.FillRound(dc, _owner.Palette("MediaPlayerView.VideoBackground", "#000000", "#000000"), r, radius);
            if (_owner.ShowsPoster)
            {
                DrawPoster(dc, r);
            }

            return;
        }

        Color surface = SurfaceColor;
        Color border = _owner.Palette("MediaPlayerView.Border", "#E2E6EE", "#363C48", "CardStrokeColorDefaultBrush");
        VisualPaint.FillRound(dc, surface, r, radius);
        VisualPaint.StrokeRound(dc, border, r, radius, 1);
        if (!_artwork.IsEmpty && _owner.Poster is ImageSource poster)
        {
            double artRadius = Look == MediaLook.Fluent ? 4 : 8;
            Geometry clip = VisualPaint.RoundRect(_artwork, artRadius);
            VisualPaint.FillRound(dc, _owner.Palette("MediaPlayerView.PrimarySoft", "#ECEBFD", "#2F2D52"), _artwork, artRadius);
            VisualPaint.DrawImage(dc, poster, _artwork, cover: true, clip: clip);
        }
    }

    private void DrawPoster(DrawingContext dc, Rect r)
    {
        ImageSource poster = _owner.Poster;
        if (poster.Width <= 0 || poster.Height <= 0)
        {
            return;
        }

        Stretch stretch = _owner.Stretch;
        if (stretch == Stretch.Fill)
        {
            dc.DrawImage(poster, r);
            return;
        }

        if (stretch == Stretch.None)
        {
            dc.PushClip(new RectangleGeometry(r));
            dc.DrawImage(poster, new Rect((r.Width - poster.Width) / 2, (r.Height - poster.Height) / 2, poster.Width, poster.Height));
            dc.Pop();
            return;
        }

        VisualPaint.DrawImage(dc, poster, r, cover: stretch == Stretch.UniformToFill);
    }

    /// <summary>Over the video and under the controls: the scrims, the error and the focus ring.</summary>
    internal void PaintOverlay(DrawingContext dc, Rect r)
    {
        MediaPlayerView o = _owner;
        double radius = o.IsFullScreen ? 0 : MediaPlayerView.CornerRadiusFor(Look);
        if (!o.IsAudioLayout)
        {
            bool failed = o.State == MediaPlayerViewState.Failed;
            if (failed)
            {
                VisualPaint.FillRound(dc, Color.FromArgb(0xFF, 0x14, 0x16, 0x1C), r, radius);
                if (!_errorIcon.IsEmpty)
                {
                    VisualPaint.DrawIcon(dc, MediaGlyphs.Error, _errorIcon, o.Palette("MediaPlayerView.OverlayDanger", "#FF8A80", "#FF8A80"));
                }
            }
            else if (o.AreControlsVisible)
            {
                // A scrim under the controls (and under the title) keeps them readable on any frame.
                double barH = Math.Clamp(r.Height - _barTop + 36, 0, r.Height);
                var bottom = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xB0, 0, 0, 0), 90);
                bottom.Freeze();
                dc.DrawRectangle(bottom, null, new Rect(0, r.Height - barH, r.Width, barH));
                if (!string.IsNullOrEmpty(o.Title))
                {
                    double topH = Math.Min(r.Height / 2, 76);
                    var top = new LinearGradientBrush(Color.FromArgb(0x99, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90);
                    top.Freeze();
                    dc.DrawRectangle(top, null, new Rect(0, 0, r.Width, topH));
                }
            }
        }

        if (o.ShowsFocus)
        {
            Rect ring = r;
            ring.Inflate(-1, -1);
            VisualPaint.StrokeRound(dc, o.IsAudioLayout ? FocusColor : VisualPaint.FocusRing(o), ring, Math.Max(0, radius - 1), 2);
        }
    }

    #endregion
}
