// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

/// <summary>The icons of the <see cref="MediaPlayerView"/> (24 × 24 SVG, tinted with <c>currentColor</c>).</summary>
internal static class MediaGlyphs
{
    private const string Speaker = "<path fill='currentColor' d='M3.5 9.6v4.8c0 .5.4.9.9.9H7.6l4.3 3.6c.4.3 1.1.1 1.1-.5V5.6c0-.6-.7-.8-1.1-.5L7.6 8.7H4.4c-.5 0-.9.4-.9.9z'/>";

    internal const string Play = "<svg viewBox='0 0 24 24'><path fill='currentColor' d='M8 5.7v12.6c0 .8.9 1.3 1.6.9l9.7-6.3c.6-.4.6-1.4 0-1.8L9.6 4.8C8.9 4.4 8 4.9 8 5.7z'/></svg>";

    internal const string Pause = "<svg viewBox='0 0 24 24'><rect fill='currentColor' x='6' y='5' width='4.2' height='14' rx='1.3'/><rect fill='currentColor' x='13.8' y='5' width='4.2' height='14' rx='1.3'/></svg>";

    internal const string Stop = "<svg viewBox='0 0 24 24'><rect fill='currentColor' x='6.5' y='6.5' width='11' height='11' rx='2'/></svg>";

    internal const string Replay = "<svg viewBox='0 0 24 24'><path fill='none' stroke='currentColor' stroke-width='2.1' stroke-linecap='round' d='M12 4.6a7.6 7.6 0 1 1-7.2 5.2'/><path fill='currentColor' d='M13.2 1.4v6.4L8.4 4.6z'/></svg>";

    internal const string SkipBack = "<svg viewBox='0 0 24 24'><path fill='none' stroke='currentColor' stroke-width='1.7' stroke-linecap='round' d='M12 4.6a7.6 7.6 0 1 1-7.2 5.2'/><path fill='currentColor' d='M13.2 1.6v6L8.6 4.6z'/></svg>";

    internal const string SkipForward = "<svg viewBox='0 0 24 24'><path fill='none' stroke='currentColor' stroke-width='1.7' stroke-linecap='round' d='M12 4.6a7.6 7.6 0 1 0 7.2 5.2'/><path fill='currentColor' d='M10.8 1.6v6l4.6-3z'/></svg>";

    internal const string VolumeHigh = "<svg viewBox='0 0 24 24'>" + Speaker + "<path fill='none' stroke='currentColor' stroke-width='1.8' stroke-linecap='round' d='M15.8 9.2a4.2 4.2 0 0 1 0 5.6M18.4 6.6a8 8 0 0 1 0 10.8'/></svg>";

    internal const string VolumeLow = "<svg viewBox='0 0 24 24'>" + Speaker + "<path fill='none' stroke='currentColor' stroke-width='1.8' stroke-linecap='round' d='M15.8 9.2a4.2 4.2 0 0 1 0 5.6'/></svg>";

    internal const string Muted = "<svg viewBox='0 0 24 24'>" + Speaker + "<path fill='none' stroke='currentColor' stroke-width='1.8' stroke-linecap='round' d='M16.2 9.4l5.2 5.2M21.4 9.4l-5.2 5.2'/></svg>";

    internal const string FullScreen = "<svg viewBox='0 0 24 24'><path fill='none' stroke='currentColor' stroke-width='2' stroke-linecap='round' stroke-linejoin='round' d='M4.5 9.5v-4a1 1 0 0 1 1-1h4M14.5 4.5h4a1 1 0 0 1 1 1v4M19.5 14.5v4a1 1 0 0 1-1 1h-4M9.5 19.5h-4a1 1 0 0 1-1-1v-4'/></svg>";

    internal const string ExitFullScreen = "<svg viewBox='0 0 24 24'><path fill='none' stroke='currentColor' stroke-width='2' stroke-linecap='round' stroke-linejoin='round' d='M9.5 4.5v4a1 1 0 0 1-1 1h-4M19.5 9.5h-4a1 1 0 0 1-1-1v-4M14.5 19.5v-4a1 1 0 0 1 1-1h4M4.5 14.5h4a1 1 0 0 1 1 1v4'/></svg>";

    internal const string Error = "<svg viewBox='0 0 24 24'><circle cx='12' cy='12' r='9' fill='none' stroke='currentColor' stroke-width='1.8'/><path fill='none' stroke='currentColor' stroke-width='2' stroke-linecap='round' d='M12 7.4v5.8'/><circle cx='12' cy='16.6' r='1.25' fill='currentColor'/></svg>";

    internal const string Music = "<svg viewBox='0 0 24 24'><path fill='currentColor' d='M9 17.2V6.6c0-.5.3-.9.8-1l8.6-2.1c.6-.2 1.2.3 1.2 1v10.9a2.9 2.9 0 1 1-1.8-2.7V7.6L10.8 9.3v8.9A2.9 2.9 0 1 1 9 15.5z'/></svg>";
}

/// <summary>How a <see cref="MediaButton"/> is drawn.</summary>
internal enum MediaButtonKind
{
    /// <summary>An icon; a round hover layer.</summary>
    Plain,

    /// <summary>An icon on a filled primary circle (the audio layout's play button).</summary>
    Filled,

    /// <summary>The large play button in the middle of the video: an icon on a dark translucent circle.</summary>
    Big,

    /// <summary>A text (the speed); a pill hover layer.</summary>
    Text,

    /// <summary>A text on a filled pill (Retry).</summary>
    Action,
}

/// <summary>A transport button of a <see cref="MediaPlayerView"/>, drawn with the player's palette.</summary>
internal sealed partial class MediaButton : VisualControl
{
    private readonly MediaStage _stage;

    static MediaButton()
    {
        FocusableProperty.OverrideMetadata(typeof(MediaButton), new FrameworkPropertyMetadata(true));
        CursorProperty.OverrideMetadata(typeof(MediaButton), new FrameworkPropertyMetadata(Cursors.Hand));
    }

    internal MediaButton(MediaStage stage, MediaButtonKind kind, Action activated)
    {
        _stage = stage;
        Kind = kind;
        Activated = activated;
    }

    internal MediaButtonKind Kind { get; set; }

    internal string Icon { get; set; }

    /// <summary>The text of a Text or Action button; for an icon button, a small caption drawn in the icon (the skip seconds).</summary>
    internal string Label { get; set; }

    /// <summary>The accessible name (and tooltip).</summary>
    internal string AccessibleName { get; set; }

    /// <summary>The toggle state for automation (null: not a toggle).</summary>
    internal Func<bool?> Toggled { get; set; }

    internal Action Activated { get; }

    /// <summary>The size the stage gives the button.</summary>
    internal Size Extent { get; set; } = new(32, 32);

    internal void Activate()
    {
        if (IsEnabled)
        {
            Activated?.Invoke();
            OnClick(EventArgs.Empty);
        }
    }

    protected override Size MeasureOverride(Size constraint) => Extent;

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsEnabled)
        {
            e.Handled = true;
            BeginPress();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (EndPress(e))
        {
            e.Handled = true;
            Activate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            Activate();
        }
    }

    protected override void Paint(DrawingContext dc)
    {
        Rect r = new(0, 0, ActualWidth, ActualHeight);
        bool hot = IsMouseOver && IsEnabled;
        Color fg = _stage.ForegroundColor;
        Color focus = _stage.FocusColor;
        double side = Math.Min(r.Width, r.Height);
        Rect circle = new(r.X + ((r.Width - side) / 2), r.Y + ((r.Height - side) / 2), side, side);
        switch (Kind)
        {
            case MediaButtonKind.Filled:
            {
                Color primary = _stage.PrimaryColor;
                if (_stage.Look == MediaLook.Ios)
                {
                    // iOS: the tint glyph without a disc (Music, Podcasts).
                    if (hot || IsPressed)
                    {
                        VisualPaint.FillEllipse(dc, VisualPaint.Alpha(primary, IsPressed ? 0.18 : 0.1), circle);
                    }

                    DrawIcon(dc, circle, side * 0.62, primary);
                    break;
                }

                Color fill = IsPressed ? VisualPaint.Mix(primary, _stage.SurfaceColor, 0.82) : hot ? VisualPaint.Mix(primary, _stage.SurfaceColor, 0.9) : primary;
                Rect disc = circle;
                if (_stage.Look == MediaLook.Material)
                {
                    // Material 3: a filled icon button with a medium (16 dp) shape.
                    VisualPaint.FillRound(dc, fill, disc, side * 0.3);
                }
                else
                {
                    VisualPaint.Shadow(dc, disc, side / 2, VisualPaint.Alpha(primary, 0.35), 2, 6);
                    VisualPaint.FillEllipse(dc, fill, disc);
                }

                DrawIcon(dc, circle, side * 0.5, _stage.OnPrimaryColor);
                break;
            }

            case MediaButtonKind.Big:
            {
                Color back = Color.FromArgb((byte)(hot ? 0xB8 : 0x8C), 0x10, 0x12, 0x18);
                VisualPaint.FillEllipse(dc, back, circle);
                VisualPaint.StrokeEllipse(dc, Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), circle, 1.5);
                DrawIcon(dc, circle, side * 0.46, Colors.White);
                break;
            }

            case MediaButtonKind.Text:
            {
                Rect pill = new(r.X, r.Y + ((r.Height - Math.Min(r.Height, 28)) / 2), r.Width, Math.Min(r.Height, 28));
                if (hot || IsPressed || _stage.IsMenuOpen(this))
                {
                    VisualPaint.FillRound(dc, VisualPaint.Alpha(fg, IsPressed ? 0.2 : 0.12), pill, pill.Height / 2);
                }

                VisualPaint.StrokeRound(dc, VisualPaint.Alpha(fg, _stage.IsOverlay ? 0.55 : 0.35), pill, pill.Height / 2, 1);
                VisualPaint.Text(dc, this, Label, VisualPaint.UIFont(this, 12, FontWeights.SemiBold), pill, fg, TextAlignment.Center);
                circle = pill;
                break;
            }

            case MediaButtonKind.Action:
            {
                Color primary = _stage.PrimaryColor;
                Color fill = IsPressed ? VisualPaint.Mix(primary, Colors.Black, 0.85) : hot ? VisualPaint.Mix(primary, Colors.White, 0.9) : primary;
                VisualPaint.FillRound(dc, fill, r, _stage.Look == MediaLook.Fluent ? 4 : r.Height / 2);
                VisualPaint.Text(dc, this, Label, VisualPaint.UIFont(this, 13, FontWeights.SemiBold), r, _stage.OnPrimaryColor, TextAlignment.Center);
                circle = r;
                break;
            }

            default:
            {
                if (hot || IsPressed)
                {
                    Rect layer = circle;
                    layer.Inflate(-2, -2);
                    if (_stage.Look == MediaLook.Fluent)
                    {
                        VisualPaint.FillRound(dc, VisualPaint.Alpha(fg, IsPressed ? 0.12 : 0.08), layer, 4);
                    }
                    else
                    {
                        VisualPaint.FillEllipse(dc, VisualPaint.Alpha(fg, IsPressed ? 0.2 : 0.12), layer);
                    }
                }

                double icon = Math.Min(24, Math.Round(side * 0.62));
                if (_stage.IsTouch)
                {
                    icon = Math.Min(28, Math.Round(side * 0.58));
                }

                DrawIcon(dc, circle, icon, fg);
                if (!string.IsNullOrEmpty(Label))
                {
                    VisualPaint.Text(dc, this, Label, VisualPaint.UIFont(this, Math.Max(7, icon * 0.34), FontWeights.Bold), new Rect(circle.X, circle.Y + 1, circle.Width, circle.Height), fg, TextAlignment.Center);
                }

                break;
            }
        }

        if (ShowFocus)
        {
            Rect ring = circle;
            ring.Inflate(1, 1);
            double radius = Kind is MediaButtonKind.Text or MediaButtonKind.Action ? ring.Height / 2 : ring.Width / 2;
            if (Kind == MediaButtonKind.Action && _stage.Look == MediaLook.Fluent)
            {
                radius = 5;
            }

            VisualPaint.StrokeRound(dc, focus, ring, radius, 2);
        }
    }

    private void DrawIcon(DrawingContext dc, Rect area, double size, Color tint)
    {
        if (string.IsNullOrEmpty(Icon))
        {
            return;
        }

        Rect icon = new(Math.Round(area.X + ((area.Width - size) / 2)), Math.Round(area.Y + ((area.Height - size) / 2)), size, size);
        VisualPaint.DrawIcon(dc, Icon, icon, tint, visual: this);
    }
}

/// <summary>
/// A horizontal slider of a <see cref="MediaPlayerView"/> (the seek bar and the volume): a track with a buffered and a
/// played range and a thumb. Pressing jumps to the point and dragging follows the pointer.
/// </summary>
internal sealed partial class MediaSlider : VisualControl
{
    private readonly MediaStage _stage;
    private double _maximum = 1, _value, _buffered;

    static MediaSlider()
    {
        FocusableProperty.OverrideMetadata(typeof(MediaSlider), new FrameworkPropertyMetadata(true));
        CursorProperty.OverrideMetadata(typeof(MediaSlider), new FrameworkPropertyMetadata(Cursors.Hand));
    }

    internal MediaSlider(MediaStage stage)
    {
        _stage = stage;
    }

    internal double Maximum
    {
        get => _maximum;
        set
        {
            if (_maximum != value)
            {
                _maximum = Math.Max(0, value);
                InvalidateVisual();
            }
        }
    }

    internal double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, Math.Max(0, _maximum));
            if (_value != value)
            {
                _value = value;
                InvalidateVisual();
            }
        }
    }

    internal double Buffered
    {
        get => _buffered;
        set
        {
            if (_buffered != value)
            {
                _buffered = value;
                InvalidateVisual();
            }
        }
    }

    internal double SmallChange { get; set; } = 0.05;

    internal double LargeChange { get; set; } = 0.1;

    internal string AccessibleName { get; set; }

    internal Func<string> ValueText { get; set; }

    /// <summary>Whether the played range is white over video rather than the primary color (the volume).</summary>
    internal bool Neutral { get; set; }

    /// <summary>Whether the thumb shows only while the pointer is over the slider or it is used (over video).</summary>
    internal bool ThumbOnHover { get; set; }

    internal bool IsDragging { get; private set; }

    /// <summary>A press or a key started changing the value.</summary>
    internal Action DragStarted { get; set; }

    /// <summary>The value changes while pressed and dragged.</summary>
    internal Action<double> Changing { get; set; }

    /// <summary>The value was released (or set with a key, or by automation).</summary>
    internal Action<double> Committed { get; set; }

    internal Size Extent { get; set; } = new(100, 20);

    protected override Size MeasureOverride(Size constraint) => Extent;

    /// <summary>The radius of the thumb.</summary>
    private double ThumbRadius => _stage.Look switch
    {
        MediaLook.Ios => _stage.IsOverlay ? 7 : 8,
        MediaLook.Material => 8,
        _ => IsMouseOver || IsDragging ? 7 : 6,
    };

    private double TrackLeft => 8;

    private double TrackWidth => Math.Max(0, ActualWidth - 16);

    /// <summary>The value at a local x.</summary>
    internal double ValueAt(double x) => _maximum <= 0 ? 0 : Math.Clamp((x - TrackLeft) / Math.Max(1, TrackWidth), 0, 1) * _maximum;

    /// <summary>The local x of a value.</summary>
    internal double XOf(double value) => TrackLeft + (_maximum <= 0 ? 0 : Math.Clamp(value / _maximum, 0, 1) * TrackWidth);

    /// <summary>Sets the value as the user would (automation, tests): a press and a release at that value.</summary>
    internal void SetByUser(double value)
    {
        DragStarted?.Invoke();
        Value = value;
        Committed?.Invoke(Value);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled || _maximum <= 0)
        {
            return;
        }

        e.Handled = true;
        BeginPress();
        IsDragging = true;
        DragStarted?.Invoke();
        Value = ValueAt(e.GetPosition(this).X);
        Changing?.Invoke(Value);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsDragging && IsMouseCaptured)
        {
            Value = ValueAt(e.GetPosition(this).X);
            Changing?.Invoke(Value);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsDragging)
        {
            e.Handled = true;
            Value = ValueAt(e.GetPosition(this).X);
            EndDrag();
            EndPress(e);
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    private void EndDrag()
    {
        if (IsDragging)
        {
            IsDragging = false;
            Committed?.Invoke(Value);
            InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled || Keyboard.Modifiers != ModifierKeys.None || _maximum <= 0)
        {
            return;
        }

        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        double? target = e.Key switch
        {
            Key.Left => _value + (rtl ? SmallChange : -SmallChange),
            Key.Right => _value + (rtl ? -SmallChange : SmallChange),
            Key.Down => _value - SmallChange,
            Key.Up => _value + SmallChange,
            Key.PageDown => _value - LargeChange,
            Key.PageUp => _value + LargeChange,
            Key.Home => 0,
            Key.End => _maximum,
            _ => null,
        };
        if (target is double value)
        {
            e.Handled = true;
            SetByUser(value);
        }
    }

    protected override void Paint(DrawingContext dc)
    {
        double cy = Math.Round(ActualHeight / 2);
        bool active = IsMouseOver || IsDragging || ShowFocus;
        double thickness = _stage.Look switch
        {
            MediaLook.Material => 4,
            MediaLook.Ios => active && _stage.IsOverlay ? 6 : 4,
            _ => active ? 5 : 4,
        };
        Rect track = new(TrackLeft, cy - (thickness / 2), TrackWidth, thickness);
        Color played = _stage.PrimaryColor;
        Color rest = _stage.TrackColor;
        Color buffered = _stage.BufferedColor;
        if (_stage.Look == MediaLook.Ios && !_stage.IsOverlay)
        {
            // iOS scrubbers are gray, not tinted.
            played = _stage.ForegroundColor;
        }

        bool white = Neutral && _stage.IsOverlay;
        if (white)
        {
            played = Colors.White;
        }

        VisualPaint.FillRound(dc, rest, track, thickness / 2);
        if (_maximum > 0)
        {
            double bufferedX = XOf(Math.Max(_value, _buffered));
            if (bufferedX > track.Left)
            {
                VisualPaint.FillRound(dc, buffered, new Rect(track.Left, track.Top, bufferedX - track.Left, thickness), thickness / 2);
            }

            double x = XOf(_value);
            if (x > track.Left)
            {
                VisualPaint.FillRound(dc, played, new Rect(track.Left, track.Top, x - track.Left, thickness), thickness / 2);
            }

            bool thumb = !ThumbOnHover || active || _stage.IsTouch;
            if (thumb && IsEnabled)
            {
                double radius = ThumbRadius;
                Rect knob = new(x - radius, cy - radius, radius * 2, radius * 2);
                if (_stage.Look == MediaLook.Ios)
                {
                    VisualPaint.Shadow(dc, knob, radius, Color.FromArgb(0x50, 0, 0, 0), 1, 4);
                    VisualPaint.FillEllipse(dc, Colors.White, knob);
                }
                else
                {
                    if (IsDragging || IsPressed)
                    {
                        Rect halo = knob;
                        halo.Inflate(5, 5);
                        VisualPaint.FillEllipse(dc, VisualPaint.Alpha(played, 0.22), halo);
                    }

                    VisualPaint.FillEllipse(dc, _stage.IsOverlay && _stage.Look != MediaLook.Material ? Colors.White : played, knob);
                    if (_stage.IsOverlay && _stage.Look != MediaLook.Material && !white)
                    {
                        VisualPaint.StrokeEllipse(dc, played, knob, 2);
                    }
                }

                if (ShowFocus)
                {
                    Rect ring = knob;
                    ring.Inflate(3, 3);
                    VisualPaint.StrokeEllipse(dc, _stage.FocusColor, ring, 2);
                }
            }
        }
    }
}

/// <summary>A line of text of a <see cref="MediaPlayerView"/> (title, artist, time, error); not hit-testable.</summary>
internal sealed class MediaText : VisualControl
{
    private readonly MediaStage _stage;

    static MediaText()
    {
        FocusableProperty.OverrideMetadata(typeof(MediaText), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(MediaText), new UIPropertyMetadata(false));
    }

    internal MediaText(MediaStage stage, MediaTextRole role, double pixels, FontWeight weight)
    {
        _stage = stage;
        Role = role;
        Pixels = pixels;
        Weight = weight;
    }

    internal MediaTextRole Role { get; }

    internal double Pixels { get; set; }

    internal FontWeight Weight { get; set; }

    internal string Text { get; set; }

    internal TextAlignment Alignment { get; set; } = TextAlignment.Left;

    /// <summary>The maximum number of wrapped lines (1: a single ellipsized line).</summary>
    internal int MaxLines { get; set; } = 1;

    internal VisualFont Font => VisualPaint.UIFont(this, Pixels, Weight);

    /// <summary>The natural width of the text.</summary>
    internal double TextWidth => string.IsNullOrEmpty(Text) ? 0 : Math.Ceiling(VisualPaint.Measure(this, Text, Font).Width) + 1;

    /// <summary>The height of one line.</summary>
    internal double LineHeight => Math.Ceiling(VisualPaint.LineHeight(this, Font));

    /// <summary>The height of the text wrapped to <paramref name="width"/>.</summary>
    internal double HeightFor(double width) => MaxLines <= 1 || string.IsNullOrEmpty(Text)
        ? LineHeight
        : Math.Ceiling(VisualPaint.MeasureWrapped(this, Text, Font, width, MaxLines).Height);

    protected override Size MeasureOverride(Size constraint) => new(TextWidth, LineHeight);

    protected override void Paint(DrawingContext dc)
    {
        Color color = _stage.TextColor(Role);
        Rect bounds = new(0, 0, ActualWidth, ActualHeight);
        if (MaxLines > 1)
        {
            double height = HeightFor(ActualWidth);
            VisualPaint.Wrapped(dc, this, Text, Font, new Rect(0, Math.Max(0, (ActualHeight - height) / 2), ActualWidth, height), color, Alignment, MaxLines);
        }
        else
        {
            VisualPaint.Text(dc, this, Text, Font, bounds, color, Alignment);
        }
    }
}

/// <summary>The roles of the texts of a <see cref="MediaPlayerView"/>.</summary>
internal enum MediaTextRole
{
    Title,
    Subtitle,
    Time,
    Error,
    ErrorDetail,
}

/// <summary>The loading indicator: a spinning arc (still when animations are off).</summary>
internal sealed class MediaSpinner : VisualControl
{
    private readonly MediaStage _stage;
    private readonly DispatcherTimer _timer;
    private readonly DateTime _start = DateTime.UtcNow;

    static MediaSpinner()
    {
        FocusableProperty.OverrideMetadata(typeof(MediaSpinner), new FrameworkPropertyMetadata(false));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(MediaSpinner), new UIPropertyMetadata(false));
    }

    internal MediaSpinner(MediaStage stage)
    {
        _stage = stage;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => InvalidateVisual();
        IsVisibleChanged += (_, _) => UpdateTimer();
    }

    internal Size Extent { get; set; } = new(44, 44);

    protected override Size MeasureOverride(Size constraint) => Extent;

    private void UpdateTimer()
    {
        if (IsVisible && VisualAnimation.Enabled)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    protected override void Paint(DrawingContext dc)
    {
        double side = Math.Min(ActualWidth, ActualHeight);
        double stroke = Math.Max(3, Math.Round(side / 11));
        Rect ring = new((ActualWidth - side) / 2, (ActualHeight - side) / 2, side, side);
        ring.Inflate(-stroke / 2, -stroke / 2);
        Color color = _stage.IsOverlay ? Colors.White : _stage.PrimaryColor;
        if (_stage.IsOverlay)
        {
            Rect disc = ring;
            disc.Inflate(stroke * 2, stroke * 2);
            VisualPaint.FillEllipse(dc, Color.FromArgb(0x66, 0x10, 0x12, 0x18), disc);
        }

        dc.DrawEllipse(null, VisualPaint.Pen(VisualPaint.Alpha(color, 0.25), stroke), new Point(ring.X + (ring.Width / 2), ring.Y + (ring.Height / 2)), ring.Width / 2, ring.Height / 2);
        double angle = VisualAnimation.Enabled ? ((DateTime.UtcNow - _start).TotalMilliseconds / 1000 * 300) % 360 : 0;
        double sweep = 100;
        Point center = new(ring.X + (ring.Width / 2), ring.Y + (ring.Height / 2));
        double r = ring.Width / 2;
        Point Of(double degrees) => new(center.X + (r * Math.Cos((degrees - 90) * Math.PI / 180)), center.Y + (r * Math.Sin((degrees - 90) * Math.PI / 180)));
        var figure = new PathFigure { StartPoint = Of(angle), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(Of(angle + sweep), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry([figure]);
        geometry.Freeze();
        dc.DrawGeometry(null, VisualPaint.Pen(color, stroke, PenLineCap.Round), geometry);
    }
}

/// <summary>The layer over the video and under the controls: the scrims, the error icon and the focus ring.</summary>
internal sealed class MediaScrimLayer : FrameworkElement
{
    private readonly MediaStage _stage;

    internal MediaScrimLayer(MediaStage stage)
    {
        _stage = stage;
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc) => _stage.PaintOverlay(dc, new Rect(0, 0, ActualWidth, ActualHeight));
}
