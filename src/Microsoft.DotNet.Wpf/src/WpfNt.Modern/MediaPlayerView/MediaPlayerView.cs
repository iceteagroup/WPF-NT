// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

/// <summary>
/// A ready-made media player: a <see cref="MediaElement"/> with transport controls (play/pause, stop, a seek bar with
/// the buffered and played ranges, the time, volume and mute, a playback speed menu and full screen), a loading
/// indicator, an error state with retry, a poster, and a compact audio layout (artwork, title and artist) for media
/// without video.
/// </summary>
/// <remarks>
/// Keyboard: Space or K play/pause, Left/Right seek 5 seconds, J/L 10 seconds, Up/Down volume, M mute, F full screen
/// (Escape leaves it), Home/End the start and the end, Shift+. and Shift+, the playback speed. The routed commands
/// <see cref="MediaCommands.TogglePlayPause"/>, <see cref="MediaCommands.Play"/>, <see cref="MediaCommands.Pause"/>,
/// <see cref="MediaCommands.Stop"/>, <see cref="MediaCommands.IncreaseVolume"/>,
/// <see cref="MediaCommands.DecreaseVolume"/> and <see cref="MediaCommands.MuteVolume"/> are handled. Over video the
/// controls hide after <see cref="ControlsHideDelay"/> of inactivity while playing and come back on pointer moves,
/// touches and keys; in the audio layout they are always shown. <see cref="MediaOpened"/>, <see cref="MediaEnded"/>
/// and <see cref="MediaFailed"/> are the inner <see cref="MediaElement"/>'s routed events (their source is that
/// element), also while the video is shown full screen.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
/// <MediaPlayerView Source="https://example.com/clip.mp4" Title="Big Buck Bunny" Subtitle="Blender Foundation"
///                  Poster="poster.jpg" Width="640" Height="360" />
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Source)), DefaultEvent(nameof(MediaOpened))]
[Description("Plays audio and video with transport controls.")]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class MediaPlayerView : VisualControl
{
    /// <summary>The speeds of the playback speed menu.</summary>
    public static IReadOnlyList<double> PlaybackSpeeds { get; } = [0.5, 1, 1.25, 1.5, 2];

    private static readonly string[] s_audioExtensions = [".mp3", ".wav", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".flac", ".wma", ".mka"];

    #region Properties

    /// <summary>Identifies the <see cref="Source"/> property.</summary>
    public static readonly DependencyProperty SourceProperty = VisualProps.Register<MediaPlayerView, Uri>(nameof(Source), null, VisualProps.Measure, (p, _, _) => p.OnSourceChanged());

    /// <summary>Identifies the <see cref="AutoPlay"/> property.</summary>
    public static readonly DependencyProperty AutoPlayProperty = VisualProps.Register<MediaPlayerView, bool>(nameof(AutoPlay), false, VisualProps.None);

    /// <summary>Identifies the <see cref="IsMuted"/> property.</summary>
    public static readonly DependencyProperty IsMutedProperty = VisualProps.Register<MediaPlayerView, bool>(nameof(IsMuted), false, VisualProps.None,
        (p, _, v) => p.OnVolumeChanged(), bindsTwoWay: true);

    /// <summary>Identifies the <see cref="Volume"/> property.</summary>
    public static readonly DependencyProperty VolumeProperty = VisualProps.Register<MediaPlayerView, double>(nameof(Volume), 0.5, VisualProps.None,
        (p, _, _) => p.OnVolumeChanged(), v => !double.IsNaN(v), (_, v) => Math.Clamp(v, 0, 1), bindsTwoWay: true);

    /// <summary>Identifies the <see cref="Position"/> property.</summary>
    public static readonly DependencyProperty PositionProperty = VisualProps.Register<MediaPlayerView, TimeSpan>(nameof(Position), TimeSpan.Zero, VisualProps.None,
        (p, _, v) => p.OnPositionPropertyChanged(v), bindsTwoWay: true);

    private static readonly DependencyPropertyKey DurationPropertyKey = ReadOnly(nameof(Duration), TimeSpan.Zero);

    /// <summary>Identifies the <see cref="Duration"/> property.</summary>
    public static readonly DependencyProperty DurationProperty = DurationPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsPlayingPropertyKey = ReadOnly(nameof(IsPlaying), false);

    /// <summary>Identifies the <see cref="IsPlaying"/> property.</summary>
    public static readonly DependencyProperty IsPlayingProperty = IsPlayingPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey StatePropertyKey = ReadOnly(nameof(State), MediaPlayerViewState.Closed);

    /// <summary>Identifies the <see cref="State"/> property.</summary>
    public static readonly DependencyProperty StateProperty = StatePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey ErrorMessagePropertyKey = ReadOnly<string>(nameof(ErrorMessage), null);

    /// <summary>Identifies the <see cref="ErrorMessage"/> property.</summary>
    public static readonly DependencyProperty ErrorMessageProperty = ErrorMessagePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasVideoPropertyKey = ReadOnly(nameof(HasVideo), false);

    /// <summary>Identifies the <see cref="HasVideo"/> property.</summary>
    public static readonly DependencyProperty HasVideoProperty = HasVideoPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsAudioLayoutPropertyKey = ReadOnly(nameof(IsAudioLayout), false, VisualProps.Measure);

    /// <summary>Identifies the <see cref="IsAudioLayout"/> property.</summary>
    public static readonly DependencyProperty IsAudioLayoutProperty = IsAudioLayoutPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey AreControlsVisiblePropertyKey = ReadOnly(nameof(AreControlsVisible), true);

    /// <summary>Identifies the <see cref="AreControlsVisible"/> property.</summary>
    public static readonly DependencyProperty AreControlsVisibleProperty = AreControlsVisiblePropertyKey.DependencyProperty;

    /// <summary>Identifies the <see cref="SpeedRatio"/> property.</summary>
    public static readonly DependencyProperty SpeedRatioProperty = VisualProps.Register<MediaPlayerView, double>(nameof(SpeedRatio), 1.0, VisualProps.None,
        (p, _, _) => p.OnSpeedChanged(), v => v > 0 && double.IsFinite(v), bindsTwoWay: true);

    /// <summary>Identifies the <see cref="Poster"/> property.</summary>
    public static readonly DependencyProperty PosterProperty = VisualProps.Register<MediaPlayerView, ImageSource>(nameof(Poster), null, VisualProps.Measure, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="Title"/> property.</summary>
    public static readonly DependencyProperty TitleProperty = VisualProps.Register<MediaPlayerView, string>(nameof(Title), null, VisualProps.Measure, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="Subtitle"/> property.</summary>
    public static readonly DependencyProperty SubtitleProperty = VisualProps.Register<MediaPlayerView, string>(nameof(Subtitle), null, VisualProps.Measure, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="Mode"/> property.</summary>
    public static readonly DependencyProperty ModeProperty = VisualProps.Register<MediaPlayerView, MediaPlayerViewMode>(nameof(Mode), MediaPlayerViewMode.Auto, VisualProps.Measure, (p, _, _) => p.UpdateLayoutMode());

    /// <summary>Identifies the <see cref="Stretch"/> property.</summary>
    public static readonly DependencyProperty StretchProperty = VisualProps.Register<MediaPlayerView, Stretch>(nameof(Stretch), Stretch.Uniform, VisualProps.Measure, (p, _, v) => p._media.Stretch = v);

    /// <summary>Identifies the <see cref="IsFullScreen"/> property.</summary>
    public static readonly DependencyProperty IsFullScreenProperty = VisualProps.Register<MediaPlayerView, bool>(nameof(IsFullScreen), false, VisualProps.None,
        (p, _, v) => p.OnFullScreenChanged(v), bindsTwoWay: true);

    /// <summary>Identifies the <see cref="ControlsHideDelay"/> property.</summary>
    public static readonly DependencyProperty ControlsHideDelayProperty = VisualProps.Register<MediaPlayerView, TimeSpan>(nameof(ControlsHideDelay), TimeSpan.FromSeconds(3), VisualProps.None,
        (p, _, _) => p.RestartHideTimer());

    /// <summary>Identifies the <see cref="ButtonSize"/> property.</summary>
    public static readonly DependencyProperty ButtonSizeProperty = VisualProps.Register<MediaPlayerView, double>(nameof(ButtonSize), double.NaN, VisualProps.Measure,
        (p, _, _) => p.ViewChanged(), v => double.IsNaN(v) || (v >= 16 && v <= 128));

    /// <summary>Identifies the <see cref="SeekStep"/> property.</summary>
    public static readonly DependencyProperty SeekStepProperty = VisualProps.Register<MediaPlayerView, TimeSpan>(nameof(SeekStep), TimeSpan.FromSeconds(5), VisualProps.None);

    /// <summary>Identifies the <see cref="SkipStep"/> property.</summary>
    public static readonly DependencyProperty SkipStepProperty = VisualProps.Register<MediaPlayerView, TimeSpan>(nameof(SkipStep), TimeSpan.FromSeconds(10), VisualProps.None, (p, _, _) => p.ViewChanged());

    private static DependencyPropertyKey ReadOnly<T>(string name, T defaultValue, FrameworkPropertyMetadataOptions options = VisualProps.Render) =>
        DependencyProperty.RegisterReadOnly(name, typeof(T), typeof(MediaPlayerView), new FrameworkPropertyMetadata(defaultValue, options));

    /// <summary>Gets or sets the media: an absolute <c>file</c>, <c>http</c> or <c>https</c> URI, or a relative URI (see docs/MEDIA.md).</summary>
    [Category("Media"), DefaultValue(null), Description("The media to play.")]
    public Uri Source { get => (Uri)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>Gets or sets whether the media starts playing as soon as it is opened.</summary>
    [Category("Media"), DefaultValue(false), Description("Whether playback starts when the media opens.")]
    public bool AutoPlay { get => (bool)GetValue(AutoPlayProperty); set => SetValue(AutoPlayProperty, value); }

    /// <summary>Gets or sets whether the sound is muted.</summary>
    [Category("Media"), DefaultValue(false), Description("Whether the sound is muted.")]
    public bool IsMuted { get => (bool)GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }

    /// <summary>Gets or sets the volume, from 0 to 1 (values outside are clamped).</summary>
    [Category("Media"), DefaultValue(0.5), Description("The volume (0 to 1).")]
    public double Volume { get => (double)GetValue(VolumeProperty); set => SetValue(VolumeProperty, value); }

    /// <summary>Gets or sets the playback position; setting it seeks. Updated while the media plays (binds two way).</summary>
    [Category("Media"), Description("The playback position.")]
    public TimeSpan Position { get => (TimeSpan)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }

    /// <summary>Gets the duration of the opened media (zero before it opens, or for a live stream).</summary>
    [Browsable(false)]
    public TimeSpan Duration => (TimeSpan)GetValue(DurationProperty);

    /// <summary>Gets whether the media plays (or will play as soon as it opens).</summary>
    [Browsable(false)]
    public bool IsPlaying => (bool)GetValue(IsPlayingProperty);

    /// <summary>Gets the playback state.</summary>
    [Browsable(false)]
    public MediaPlayerViewState State => (MediaPlayerViewState)GetValue(StateProperty);

    /// <summary>Gets the reason the media failed (the message of the <see cref="MediaFailed"/> exception), or null.</summary>
    [Browsable(false)]
    public string ErrorMessage => (string)GetValue(ErrorMessageProperty);

    /// <summary>Gets whether the opened media has video.</summary>
    [Browsable(false)]
    public bool HasVideo => (bool)GetValue(HasVideoProperty);

    /// <summary>Gets whether the compact audio layout is shown (<see cref="Mode"/> Audio, or Auto with media without video).</summary>
    [Browsable(false)]
    public bool IsAudioLayout => (bool)GetValue(IsAudioLayoutProperty);

    /// <summary>Gets whether the transport controls are shown (they hide over playing video after <see cref="ControlsHideDelay"/>).</summary>
    [Browsable(false)]
    public bool AreControlsVisible => (bool)GetValue(AreControlsVisibleProperty);

    /// <summary>Gets or sets the playback speed (1 is normal); the speed menu offers <see cref="PlaybackSpeeds"/>.</summary>
    [Category("Media"), DefaultValue(1.0), Description("The playback speed (1 is normal).")]
    public double SpeedRatio { get => (double)GetValue(SpeedRatioProperty); set => SetValue(SpeedRatioProperty, value); }

    /// <summary>Gets or sets the image shown before playback starts, and the artwork of the audio layout.</summary>
    [Category("Appearance"), DefaultValue(null), Description("The image shown before playback and the audio artwork.")]
    public ImageSource Poster { get => (ImageSource)GetValue(PosterProperty); set => SetValue(PosterProperty, value); }

    /// <summary>Gets or sets the title (shown over the video and in the audio layout).</summary>
    [Category("Appearance"), DefaultValue(null), Description("The title of the media.")]
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Gets or sets the subtitle: the artist, author or show.</summary>
    [Category("Appearance"), DefaultValue(null), Description("The artist, author or show.")]
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

    /// <summary>Gets or sets the layout: Auto (audio layout for media without video), Video or Audio.</summary>
    [Category("Appearance"), DefaultValue(MediaPlayerViewMode.Auto), Description("Video, audio, or chosen by the media.")]
    public MediaPlayerViewMode Mode { get => (MediaPlayerViewMode)GetValue(ModeProperty); set => SetValue(ModeProperty, value); }

    /// <summary>Gets or sets how the video fills its area.</summary>
    [Category("Appearance"), DefaultValue(Stretch.Uniform), Description("How the video fills its area.")]
    public Stretch Stretch { get => (Stretch)GetValue(StretchProperty); set => SetValue(StretchProperty, value); }

    /// <summary>Gets or sets whether the video fills the screen (a borderless maximized window; Escape leaves it).</summary>
    [Category("Behavior"), DefaultValue(false), Description("Whether the video is shown full screen.")]
    public bool IsFullScreen { get => (bool)GetValue(IsFullScreenProperty); set => SetValue(IsFullScreenProperty, value); }

    /// <summary>Gets or sets how long the controls stay over playing video without input (zero keeps them shown).</summary>
    [Category("Behavior"), Description("Inactivity before the controls over playing video hide.")]
    public TimeSpan ControlsHideDelay { get => (TimeSpan)GetValue(ControlsHideDelayProperty); set => SetValue(ControlsHideDelayProperty, value); }

    /// <summary>
    /// Gets or sets the size of the transport buttons; NaN (the default) picks it from the theme: the minimum touch
    /// target of the iOS (44) and Android (48) themes, 32 otherwise.
    /// </summary>
    [Category("Appearance"), DefaultValue(double.NaN), Description("The size of the transport buttons (NaN: from the theme).")]
    public double ButtonSize { get => (double)GetValue(ButtonSizeProperty); set => SetValue(ButtonSizeProperty, value); }

    /// <summary>Gets or sets the seek of Left and Right (5 seconds).</summary>
    [Category("Behavior"), Description("The seek of the Left and Right keys.")]
    public TimeSpan SeekStep { get => (TimeSpan)GetValue(SeekStepProperty); set => SetValue(SeekStepProperty, value); }

    /// <summary>Gets or sets the seek of J and L and of the audio layout's skip buttons (10 seconds).</summary>
    [Category("Behavior"), Description("The seek of the J and L keys and of the skip buttons.")]
    public TimeSpan SkipStep { get => (TimeSpan)GetValue(SkipStepProperty); set => SetValue(SkipStepProperty, value); }

    #endregion

    #region Events

    /// <summary>Identifies the <see cref="MediaOpened"/> routed event (the inner <see cref="MediaElement"/>'s).</summary>
    public static readonly RoutedEvent MediaOpenedEvent = MediaElement.MediaOpenedEvent.AddOwner(typeof(MediaPlayerView));

    /// <summary>Identifies the <see cref="MediaEnded"/> routed event (the inner <see cref="MediaElement"/>'s).</summary>
    public static readonly RoutedEvent MediaEndedEvent = MediaElement.MediaEndedEvent.AddOwner(typeof(MediaPlayerView));

    /// <summary>Identifies the <see cref="MediaFailed"/> routed event (the inner <see cref="MediaElement"/>'s).</summary>
    public static readonly RoutedEvent MediaFailedEvent = MediaElement.MediaFailedEvent.AddOwner(typeof(MediaPlayerView));

    /// <summary>Occurs when the media has been opened.</summary>
    [Category("Media")]
    public event RoutedEventHandler MediaOpened { add => AddHandler(MediaOpenedEvent, value); remove => RemoveHandler(MediaOpenedEvent, value); }

    /// <summary>Occurs when the media has played to its end.</summary>
    [Category("Media")]
    public event RoutedEventHandler MediaEnded { add => AddHandler(MediaEndedEvent, value); remove => RemoveHandler(MediaEndedEvent, value); }

    /// <summary>Occurs when the media cannot be opened or played.</summary>
    [Category("Media")]
    public event EventHandler<ExceptionRoutedEventArgs> MediaFailed { add => AddHandler(MediaFailedEvent, value); remove => RemoveHandler(MediaFailedEvent, value); }

    #endregion

    private readonly MediaElement _media;
    private readonly MediaStage _stage;
    private readonly DispatcherTimer _clock;
    private readonly DispatcherTimer _hideTimer;
    private bool _opened, _wantPlay, _everPlayed, _buffering, _syncingPosition, _attached = true, _stageHosted = true;

    static MediaPlayerView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MediaPlayerView), new FrameworkPropertyMetadata(typeof(MediaPlayerView)));
        FocusableProperty.OverrideMetadata(typeof(MediaPlayerView), new FrameworkPropertyMetadata(true));
        KeyboardNavigation.DirectionalNavigationProperty.OverrideMetadata(typeof(MediaPlayerView), new FrameworkPropertyMetadata(KeyboardNavigationMode.None));

        void Bind(RoutedCommand command, Action<MediaPlayerView> run, Func<MediaPlayerView, bool> canRun = null) =>
            CommandManager.RegisterClassCommandBinding(typeof(MediaPlayerView), new CommandBinding(command,
                (s, e) =>
                {
                    run((MediaPlayerView)s);
                    e.Handled = true;
                },
                (s, e) =>
                {
                    var player = (MediaPlayerView)s;
                    e.CanExecute = player.IsEnabled && (canRun?.Invoke(player) ?? true);
                    e.Handled = true;
                }));

        Bind(MediaCommands.TogglePlayPause, p => p.TogglePlayPause(), p => p.Source is not null);
        Bind(MediaCommands.Play, p => p.Play(), p => p.Source is not null);
        Bind(MediaCommands.Pause, p => p.Pause(), p => p.Source is not null);
        Bind(MediaCommands.Stop, p => p.Stop(), p => p.Source is not null);
        Bind(MediaCommands.IncreaseVolume, p => p.ChangeVolume(0.05));
        Bind(MediaCommands.DecreaseVolume, p => p.ChangeVolume(-0.05));
        Bind(MediaCommands.MuteVolume, p => p.IsMuted = !p.IsMuted);
    }

    /// <summary>Creates an empty player.</summary>
    public MediaPlayerView()
    {
        _media = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            ScrubbingEnabled = true,
            Stretch = Stretch.Uniform,
            Volume = 0.5,
        };
        _media.MediaOpened += OnMediaOpened;
        _media.MediaEnded += OnMediaEnded;
        _media.MediaFailed += OnMediaFailed;
        _media.BufferingStarted += (_, _) => SetBuffering(true);
        _media.BufferingEnded += (_, _) => SetBuffering(false);

        _stage = new MediaStage(this, _media);
        AddVisualChild(_stage);
        AddLogicalChild(_stage);

        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _clock.Tick += (_, _) => Sync();
        _hideTimer = new DispatcherTimer(DispatcherPriority.Background);
        _hideTimer.Tick += (_, _) => OnHideTimer();

        Loaded += (_, _) => OnLoadedChanged(true);
        Unloaded += (_, _) => OnLoadedChanged(false);
        UpdateLayoutMode();
    }

    /// <summary>The inner media element.</summary>
    internal MediaElement Media => _media;

    /// <summary>The element that holds the video and the controls (shown in the full screen window while full screen).</summary>
    internal MediaStage Stage => _stage;

    #region Methods

    /// <summary>Starts or resumes playback (from the start after the end); opens the media first when needed.</summary>
    public void Play()
    {
        if (Source is null || State == MediaPlayerViewState.Failed)
        {
            return;
        }

        if (State == MediaPlayerViewState.Ended)
        {
            _media.Stop();
            SetPosition(TimeSpan.Zero);
        }

        _wantPlay = true;
        _everPlayed = true;
        _media.Play();
        if (_opened)
        {
            SetState(MediaPlayerViewState.Playing);
        }

        UpdatePlaying();
        _clock.Start();
        ShowControls();
    }

    /// <summary>Pauses playback.</summary>
    public void Pause()
    {
        if (Source is null || State == MediaPlayerViewState.Failed)
        {
            return;
        }

        _wantPlay = false;
        _media.Pause();
        if (_opened && State != MediaPlayerViewState.Ended)
        {
            SetState(MediaPlayerViewState.Paused);
        }

        Sync();
        UpdatePlaying();
        ShowControls();
    }

    /// <summary>Plays when paused, pauses when playing.</summary>
    public void TogglePlayPause()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    /// <summary>Stops playback and goes back to the start (the poster shows again).</summary>
    public void Stop()
    {
        if (Source is null || State == MediaPlayerViewState.Failed)
        {
            return;
        }

        _wantPlay = false;
        _everPlayed = false;
        _media.Stop();
        SetPosition(TimeSpan.Zero);
        if (_opened)
        {
            SetState(MediaPlayerViewState.Paused);
        }

        UpdatePlaying();
        ShowControls();
    }

    /// <summary>Seeks to <paramref name="position"/> (clamped to the media).</summary>
    public void Seek(TimeSpan position)
    {
        if (Source is null)
        {
            return;
        }

        TimeSpan duration = Duration;
        if (position < TimeSpan.Zero)
        {
            position = TimeSpan.Zero;
        }

        if (duration > TimeSpan.Zero && position > duration)
        {
            position = duration;
        }

        _media.Position = position;
        SetPosition(position);
        if (State == MediaPlayerViewState.Ended && position < duration)
        {
            // Back into the media after its end: paused there (WPF's clock needs a stop to play again).
            _media.Stop();
            _media.Position = position;
            if (_wantPlay)
            {
                _media.Play();
            }

            SetState(_wantPlay ? MediaPlayerViewState.Playing : MediaPlayerViewState.Paused);
            UpdatePlaying();
        }

        _stage.UpdateParts();
        ShowControls();
    }

    /// <summary>Seeks by <paramref name="offset"/> from the current position.</summary>
    public void SeekBy(TimeSpan offset) => Seek(Position + offset);

    /// <summary>Opens the media again after a failure.</summary>
    public void Retry()
    {
        Uri source = Source;
        if (source is null)
        {
            return;
        }

        bool play = _wantPlay || AutoPlay;
        _media.Source = null;
        OpenSource(play);
    }

    #endregion

    #region Media

    private void OnSourceChanged()
    {
        _wantPlay = false;
        _everPlayed = false;
        OpenSource(AutoPlay);
    }

    private void OpenSource(bool play)
    {
        _opened = false;
        _buffering = false;
        SetValue(ErrorMessagePropertyKey, null);
        SetValue(DurationPropertyKey, TimeSpan.Zero);
        SetValue(HasVideoPropertyKey, false);
        SetPosition(TimeSpan.Zero);
        Uri source = Source;
        _media.Source = source;
        SetState(source is null ? MediaPlayerViewState.Closed : MediaPlayerViewState.Loading);
        _wantPlay = play && source is not null;
        if (source is not null && _attached)
        {
            // Manual behavior: the first Play or Pause opens the media.
            if (_wantPlay)
            {
                _everPlayed = true;
                _media.Play();
            }
            else
            {
                _media.Pause();
            }

            _clock.Start();
        }

        UpdatePlaying();
        UpdateLayoutMode();
        ShowControls();
        _stage.UpdateParts();
    }

    private void OnLoadedChanged(bool loaded)
    {
        if (IsFullScreen)
        {
            return;
        }

        if (loaded && !_attached)
        {
            _attached = true;
            if (Source is not null && !_opened && State == MediaPlayerViewState.Loading)
            {
                OpenSource(_wantPlay || AutoPlay);
            }
        }
        else if (!loaded)
        {
            // Removed from its window: pause (the media stays open, like a page switch).
            _attached = false;
            if (_wantPlay)
            {
                Pause();
            }

            _clock.Stop();
            _hideTimer.Stop();
        }
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        _opened = true;
        SetValue(DurationPropertyKey, _media.NaturalDuration.HasTimeSpan ? _media.NaturalDuration.TimeSpan : TimeSpan.Zero);
        SetValue(HasVideoPropertyKey, _media.HasVideo);
        _media.Volume = Volume;
        _media.IsMuted = IsMuted;
        _media.SpeedRatio = SpeedRatio;
        if (Position > TimeSpan.Zero)
        {
            _media.Position = Position;
        }

        SetState(_wantPlay ? MediaPlayerViewState.Playing : MediaPlayerViewState.Paused);
        UpdatePlaying();
        UpdateLayoutMode();
        InvalidateMeasure();
        _stage.InvalidateMeasure();
        ShowControls();
        _stage.UpdateParts();
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        SetPosition(Duration > TimeSpan.Zero ? Duration : _media.Position);
        SetState(MediaPlayerViewState.Ended);
        UpdatePlaying();
        _clock.Stop();
        ShowControls();
        _stage.UpdateParts();
    }

    private void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _opened = false;
        SetValue(ErrorMessagePropertyKey, e.ErrorException?.Message);
        SetState(MediaPlayerViewState.Failed);
        UpdatePlaying();
        _clock.Stop();
        ShowControls();
        _stage.UpdateParts();
    }

    private void SetBuffering(bool buffering)
    {
        _buffering = buffering;
        _stage.UpdateParts();
    }

    /// <summary>Whether the loading indicator shows: opening, or buffering while playing.</summary>
    internal bool ShowsLoading => State == MediaPlayerViewState.Loading || (_buffering && State == MediaPlayerViewState.Playing);

    /// <summary>Whether playback started since the media was opened or stopped.</summary>
    internal bool HasEverPlayed => _everPlayed;

    /// <summary>Whether the poster (rather than the video frame) shows: before playback starts.</summary>
    internal bool ShowsPoster => Poster is not null && !_everPlayed && State is MediaPlayerViewState.Closed or MediaPlayerViewState.Loading or MediaPlayerViewState.Paused;

    /// <summary>The buffered (downloaded) part of the media, 0 to 1.</summary>
    internal double BufferedFraction => _opened ? Math.Clamp(_media.DownloadProgress, 0, 1) : 0;

    /// <summary>Reads the position from the media (the clock does this while playing; tests call it directly).</summary>
    internal void Sync()
    {
        if (_opened && !_stage.IsScrubbing && State is MediaPlayerViewState.Playing or MediaPlayerViewState.Paused)
        {
            SetPosition(_media.Position);
        }

        if (State is not (MediaPlayerViewState.Playing or MediaPlayerViewState.Loading))
        {
            _clock.Stop();
        }

        _stage.UpdateParts();
    }

    private void SetPosition(TimeSpan position)
    {
        _syncingPosition = true;
        try
        {
            SetCurrentValue(PositionProperty, position);
        }
        finally
        {
            _syncingPosition = false;
        }
    }

    private void OnPositionPropertyChanged(TimeSpan value)
    {
        if (!_syncingPosition)
        {
            Seek(value);
        }
    }

    private void SetState(MediaPlayerViewState state)
    {
        if (State != state)
        {
            SetValue(StatePropertyKey, state);
            RestartHideTimer();
        }
    }

    private void UpdatePlaying()
    {
        bool playing = _wantPlay && State is MediaPlayerViewState.Playing or MediaPlayerViewState.Loading;
        if (IsPlaying != playing)
        {
            SetValue(IsPlayingPropertyKey, playing);
            System.Windows.Automation.Peers.MediaPlayerViewAutomationPeer.NotifyPlayingChanged(this, playing);
        }

        _stage.UpdateParts();
    }

    private void OnVolumeChanged()
    {
        _media.Volume = Volume;
        _media.IsMuted = IsMuted;
        _stage?.UpdateParts();
    }

    private void OnSpeedChanged()
    {
        _media.SpeedRatio = SpeedRatio;
        _stage?.UpdateParts();
    }

    /// <summary>Changes the volume by <paramref name="delta"/> (unmuting when it goes up).</summary>
    internal void ChangeVolume(double delta)
    {
        Volume = Math.Round(Math.Clamp(Volume + delta, 0, 1), 4);
        if (delta > 0 && IsMuted)
        {
            IsMuted = false;
        }

        ShowControls();
    }

    /// <summary>Moves to the next faster (<paramref name="direction"/> 1) or slower (-1) speed of <see cref="PlaybackSpeeds"/>.</summary>
    internal void StepSpeed(int direction)
    {
        double current = SpeedRatio;
        double next = direction > 0
            ? PlaybackSpeeds.Where(s => s > current + 1e-9).DefaultIfEmpty(PlaybackSpeeds[^1]).First()
            : PlaybackSpeeds.Where(s => s < current - 1e-9).DefaultIfEmpty(PlaybackSpeeds[0]).Last();
        SpeedRatio = next;
        ShowControls();
    }

    private void UpdateLayoutMode()
    {
        bool audio = Mode switch
        {
            MediaPlayerViewMode.Audio => true,
            MediaPlayerViewMode.Video => false,
            _ => _opened ? !_media.HasVideo : LooksLikeAudio(Source),
        };
        if (IsAudioLayout != audio)
        {
            SetValue(IsAudioLayoutPropertyKey, audio);
            if (audio && IsFullScreen)
            {
                IsFullScreen = false;
            }
        }

        ViewChanged();
    }

    /// <summary>Whether a source looks like audio before it opens (an audio file extension, or a headless audio URI).</summary>
    internal static bool LooksLikeAudio(Uri source)
    {
        if (source is null)
        {
            return false;
        }

        string path = source.IsAbsoluteUri ? source.AbsolutePath : source.OriginalString;
        int query = path.IndexOfAny(['?', '#']);
        if (query >= 0)
        {
            path = path[..query];
        }

        string extension = IO.Path.GetExtension(path);
        return s_audioExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Formats a time as m:ss, or h:mm:ss when <paramref name="scale"/> reaches an hour.</summary>
    internal static string FormatTime(TimeSpan time, TimeSpan scale)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        long seconds = (long)Math.Floor(time.TotalSeconds + 1e-6);
        return scale.TotalHours >= 1 || time.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", seconds / 3600, (seconds / 60) % 60, seconds % 60)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", seconds / 60, seconds % 60);
    }

    /// <summary>A speed as shown by the speed button and menu ("1.25×").</summary>
    internal static string FormatSpeed(double speed) => speed.ToString("0.##", CultureInfo.CurrentCulture) + "×";

    #endregion

    #region Controls visibility

    private bool CanAutoHide => !IsAudioLayout && State == MediaPlayerViewState.Playing && ControlsHideDelay > TimeSpan.Zero && !_stage.IsScrubbing;

    /// <summary>Shows the controls and restarts the inactivity timer.</summary>
    internal void ShowControls()
    {
        if (!AreControlsVisible)
        {
            SetValue(AreControlsVisiblePropertyKey, true);
            _stage.UpdateParts();
        }

        RestartHideTimer();
    }

    private void RestartHideTimer()
    {
        if (_hideTimer is null)
        {
            return;
        }

        _hideTimer.Stop();
        if (!CanAutoHide)
        {
            if (!AreControlsVisible)
            {
                SetValue(AreControlsVisiblePropertyKey, true);
                _stage.UpdateParts();
            }

            return;
        }

        _hideTimer.Interval = ControlsHideDelay;
        _hideTimer.Start();
    }

    private void OnHideTimer()
    {
        _hideTimer.Stop();
        if (!CanAutoHide)
        {
            return;
        }

        if (_stage.KeepsControls)
        {
            // The pointer is over the controls, a control has the keyboard focus or the speed menu is open.
            _hideTimer.Start();
            return;
        }

        HideControls();
    }

    /// <summary>Hides the controls over playing video (the inactivity timer's action).</summary>
    internal void HideControls()
    {
        if (CanAutoHide && AreControlsVisible)
        {
            SetValue(AreControlsVisiblePropertyKey, false);
            _stage.UpdateParts();
        }
    }

    #endregion

    #region Input

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        ModifierKeys modifiers = Keyboard.Modifiers;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (modifiers == ModifierKeys.Shift && key is Key.OemPeriod or Key.OemComma)
        {
            StepSpeed(key == Key.OemPeriod ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (modifiers != ModifierKeys.None)
        {
            return;
        }

        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        switch (key)
        {
            case Key.Space:
            case Key.K:
                TogglePlayPause();
                break;
            case Key.Left:
            case Key.Right:
                SeekBy((key == Key.Right) != rtl ? SeekStep : -SeekStep);
                break;
            case Key.J:
                SeekBy(-SkipStep);
                break;
            case Key.L:
                SeekBy(SkipStep);
                break;
            case Key.Up:
                ChangeVolume(0.05);
                break;
            case Key.Down:
                ChangeVolume(-0.05);
                break;
            case Key.M:
                IsMuted = !IsMuted;
                ShowControls();
                break;
            case Key.F:
                if (!IsAudioLayout)
                {
                    IsFullScreen = !IsFullScreen;
                }

                break;
            case Key.Escape:
                if (!IsFullScreen)
                {
                    return;
                }

                IsFullScreen = false;
                break;
            case Key.Home:
                Seek(TimeSpan.Zero);
                break;
            case Key.End:
                Seek(Duration);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        ShowControls();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        _stage.UpdateParts();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        _stage.UpdateParts();
    }

    /// <summary>Whether the player itself shows its keyboard focus ring.</summary>
    internal bool ShowsFocus => ShowFocus;

    #endregion

    #region Layout

    /// <summary>Re-lays out and re-renders the parts.</summary>
    internal void ViewChanged()
    {
        if (_stage is null)
        {
            return;
        }

        _stage.InvalidateMeasure();
        _stage.InvalidateArrange();
        _stage.UpdateParts();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private Size _lastSize;

    protected override int VisualChildrenCount => _stageHosted ? 1 : 0;

    protected override Visual GetVisualChild(int index) => _stageHosted && index == 0 ? _stage : throw new ArgumentOutOfRangeException(nameof(index));

    protected internal override Collections.IEnumerator LogicalChildren => (_stageHosted ? new object[] { _stage } : Array.Empty<object>()).GetEnumerator();

    protected override Size MeasureOverride(Size constraint)
    {
        if (VisualChildrenCount == 0)
        {
            // Full screen: keep the size the player had.
            return new Size(Math.Min(constraint.Width, _lastSize.Width), Math.Min(constraint.Height, _lastSize.Height));
        }

        _stage.Measure(constraint);
        _lastSize = _stage.DesiredSize;
        return _stage.DesiredSize;
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        if (VisualChildrenCount == 1)
        {
            if (IsAudioLayout)
            {
                // The audio card keeps its height: the player collapses to it.
                arrangeBounds = new Size(arrangeBounds.Width, Math.Min(arrangeBounds.Height, _stage.DesiredSize.Height));
            }

            _stage.Arrange(new Rect(arrangeBounds));
            _lastSize = arrangeBounds;
        }

        return arrangeBounds;
    }

    protected override void Paint(DrawingContext dc)
    {
        if (VisualChildrenCount == 0)
        {
            // The video is in the full screen window: a dark placeholder keeps the player's place.
            VisualPaint.FillRound(dc, Palette("MediaPlayerView.VideoBackground", "#000000", "#000000"), new Rect(0, 0, ActualWidth, ActualHeight), CornerRadiusFor(_stage.Look));
        }
    }

    #endregion

    #region Theme

    /// <summary>
    /// The palette color <paramref name="name"/>: a resource with that key, else (in the Fluent theme) the Fluent
    /// resource <paramref name="fluentKey"/>, else the light or dark default.
    /// </summary>
    internal Color Palette(string name, string light, string dark, string fluentKey = null) => PaletteOf(this, name, light, dark, fluentKey);

    internal static Color PaletteOf(FrameworkElement element, string name, string light, string dark, string fluentKey)
    {
        object resource = element.TryFindResource(name);
        if (resource is Color color)
        {
            return color;
        }

        if (resource is SolidColorBrush brush)
        {
            return brush.Color;
        }

        if (fluentKey is not null)
        {
            object fluent = element.TryFindResource(fluentKey);
            if (fluent is SolidColorBrush fluentBrush)
            {
                return fluentBrush.Color;
            }

            if (fluent is Color fluentColor)
            {
                return fluentColor;
            }
        }

        return ModernTheme.Parse(ModernTheme.UsesDark(element) ? dark : light);
    }

    /// <summary>The corner radius of the player's card and video for a look.</summary>
    internal static double CornerRadiusFor(MediaLook look) => look switch
    {
        MediaLook.Ios => 12,
        MediaLook.Material => 12,
        MediaLook.Fluent => 8,
        _ => 10,
    };

    #endregion
}

/// <summary>The theme family a <see cref="MediaPlayerView"/> matches (from the resources of the applied theme).</summary>
internal enum MediaLook
{
    Default,
    Fluent,
    Material,
    Ios,
}
