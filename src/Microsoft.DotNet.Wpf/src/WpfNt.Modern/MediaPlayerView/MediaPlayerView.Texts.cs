// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

// The texts of the MediaPlayerView: null properties use the defaults registered in Common/ControlText.Media.cs.
public partial class MediaPlayerView
{
    /// <summary>Identifies the <see cref="PlayText"/> property.</summary>
    public static readonly DependencyProperty PlayTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(PlayText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="PauseText"/> property.</summary>
    public static readonly DependencyProperty PauseTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(PauseText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="ReplayText"/> property.</summary>
    public static readonly DependencyProperty ReplayTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(ReplayText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="StopText"/> property.</summary>
    public static readonly DependencyProperty StopTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(StopText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="MuteText"/> property.</summary>
    public static readonly DependencyProperty MuteTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(MuteText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="UnmuteText"/> property.</summary>
    public static readonly DependencyProperty UnmuteTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(UnmuteText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="VolumeText"/> property.</summary>
    public static readonly DependencyProperty VolumeTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(VolumeText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="SeekText"/> property.</summary>
    public static readonly DependencyProperty SeekTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(SeekText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="SeekBackText"/> property.</summary>
    public static readonly DependencyProperty SeekBackTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(SeekBackText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="SeekForwardText"/> property.</summary>
    public static readonly DependencyProperty SeekForwardTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(SeekForwardText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="SpeedText"/> property.</summary>
    public static readonly DependencyProperty SpeedTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(SpeedText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="NormalSpeedText"/> property.</summary>
    public static readonly DependencyProperty NormalSpeedTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(NormalSpeedText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="FullScreenText"/> property.</summary>
    public static readonly DependencyProperty FullScreenTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(FullScreenText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="ExitFullScreenText"/> property.</summary>
    public static readonly DependencyProperty ExitFullScreenTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(ExitFullScreenText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="RetryText"/> property.</summary>
    public static readonly DependencyProperty RetryTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(RetryText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="ErrorText"/> property.</summary>
    public static readonly DependencyProperty ErrorTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(ErrorText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="LoadingText"/> property.</summary>
    public static readonly DependencyProperty LoadingTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(LoadingText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Identifies the <see cref="TimeText"/> property.</summary>
    public static readonly DependencyProperty TimeTextProperty = VisualProps.Register<MediaPlayerView, string>(nameof(TimeText), null, VisualProps.None, (p, _, _) => p.ViewChanged());

    /// <summary>Gets or sets the text "Play" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string PlayText { get => (string)GetValue(PlayTextProperty); set => SetValue(PlayTextProperty, value); }

    /// <summary>Gets or sets the text "Pause" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string PauseText { get => (string)GetValue(PauseTextProperty); set => SetValue(PauseTextProperty, value); }

    /// <summary>Gets or sets the text "Replay" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string ReplayText { get => (string)GetValue(ReplayTextProperty); set => SetValue(ReplayTextProperty, value); }

    /// <summary>Gets or sets the text "Stop" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string StopText { get => (string)GetValue(StopTextProperty); set => SetValue(StopTextProperty, value); }

    /// <summary>Gets or sets the text "Mute" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string MuteText { get => (string)GetValue(MuteTextProperty); set => SetValue(MuteTextProperty, value); }

    /// <summary>Gets or sets the text "Unmute" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string UnmuteText { get => (string)GetValue(UnmuteTextProperty); set => SetValue(UnmuteTextProperty, value); }

    /// <summary>Gets or sets the text "Volume" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string VolumeText { get => (string)GetValue(VolumeTextProperty); set => SetValue(VolumeTextProperty, value); }

    /// <summary>Gets or sets the text "Seek" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string SeekText { get => (string)GetValue(SeekTextProperty); set => SetValue(SeekTextProperty, value); }

    /// <summary>Gets or sets the text "Back {0} seconds" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string SeekBackText { get => (string)GetValue(SeekBackTextProperty); set => SetValue(SeekBackTextProperty, value); }

    /// <summary>Gets or sets the text "Forward {0} seconds" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string SeekForwardText { get => (string)GetValue(SeekForwardTextProperty); set => SetValue(SeekForwardTextProperty, value); }

    /// <summary>Gets or sets the text "Playback speed" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string SpeedText { get => (string)GetValue(SpeedTextProperty); set => SetValue(SpeedTextProperty, value); }

    /// <summary>Gets or sets the text "Normal" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string NormalSpeedText { get => (string)GetValue(NormalSpeedTextProperty); set => SetValue(NormalSpeedTextProperty, value); }

    /// <summary>Gets or sets the text "Full screen" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string FullScreenText { get => (string)GetValue(FullScreenTextProperty); set => SetValue(FullScreenTextProperty, value); }

    /// <summary>Gets or sets the text "Exit full screen" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string ExitFullScreenText { get => (string)GetValue(ExitFullScreenTextProperty); set => SetValue(ExitFullScreenTextProperty, value); }

    /// <summary>Gets or sets the text "Retry" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string RetryText { get => (string)GetValue(RetryTextProperty); set => SetValue(RetryTextProperty, value); }

    /// <summary>Gets or sets the text "This media could not be played." (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string ErrorText { get => (string)GetValue(ErrorTextProperty); set => SetValue(ErrorTextProperty, value); }

    /// <summary>Gets or sets the text "Loading" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string LoadingText { get => (string)GetValue(LoadingTextProperty); set => SetValue(LoadingTextProperty, value); }

    /// <summary>Gets or sets the text "{0} of {1}" (null: the default text).</summary>
    [Category("Localization"), DefaultValue(null)]
    public string TimeText { get => (string)GetValue(TimeTextProperty); set => SetValue(TimeTextProperty, value); }

    /// <summary>The text <paramref name="name"/> (a property name such as "PlayText"): the property's value or the default.</summary>
    internal string Text(string name) => name switch
    {
        nameof(PlayText) => ControlText.Get("MediaPlayerViewDefaultPlayText", PlayText),
        nameof(PauseText) => ControlText.Get("MediaPlayerViewDefaultPauseText", PauseText),
        nameof(ReplayText) => ControlText.Get("MediaPlayerViewDefaultReplayText", ReplayText),
        nameof(StopText) => ControlText.Get("MediaPlayerViewDefaultStopText", StopText),
        nameof(MuteText) => ControlText.Get("MediaPlayerViewDefaultMuteText", MuteText),
        nameof(UnmuteText) => ControlText.Get("MediaPlayerViewDefaultUnmuteText", UnmuteText),
        nameof(VolumeText) => ControlText.Get("MediaPlayerViewDefaultVolumeText", VolumeText),
        nameof(SeekText) => ControlText.Get("MediaPlayerViewDefaultSeekText", SeekText),
        nameof(SeekBackText) => ControlText.Get("MediaPlayerViewDefaultSeekBackText", SeekBackText),
        nameof(SeekForwardText) => ControlText.Get("MediaPlayerViewDefaultSeekForwardText", SeekForwardText),
        nameof(SpeedText) => ControlText.Get("MediaPlayerViewDefaultSpeedText", SpeedText),
        nameof(NormalSpeedText) => ControlText.Get("MediaPlayerViewDefaultNormalSpeedText", NormalSpeedText),
        nameof(FullScreenText) => ControlText.Get("MediaPlayerViewDefaultFullScreenText", FullScreenText),
        nameof(ExitFullScreenText) => ControlText.Get("MediaPlayerViewDefaultExitFullScreenText", ExitFullScreenText),
        nameof(RetryText) => ControlText.Get("MediaPlayerViewDefaultRetryText", RetryText),
        nameof(ErrorText) => ControlText.Get("MediaPlayerViewDefaultErrorText", ErrorText),
        nameof(LoadingText) => ControlText.Get("MediaPlayerViewDefaultLoadingText", LoadingText),
        nameof(TimeText) => ControlText.Get("MediaPlayerViewDefaultTimeText", TimeText),
        _ => ControlText.Get("MediaPlayerViewDefault" + name, null),
    };
}
