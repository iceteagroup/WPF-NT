// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Modern;

// Default texts of the media controls (MediaPlayerView).
internal static partial class ControlText
{
    private static readonly bool s_media = Register(
        ("MediaPlayerViewDefaultAccessibleText", "Media player"),
        ("MediaPlayerViewDefaultPlayText", "Play"),
        ("MediaPlayerViewDefaultPauseText", "Pause"),
        ("MediaPlayerViewDefaultReplayText", "Replay"),
        ("MediaPlayerViewDefaultStopText", "Stop"),
        ("MediaPlayerViewDefaultMuteText", "Mute"),
        ("MediaPlayerViewDefaultUnmuteText", "Unmute"),
        ("MediaPlayerViewDefaultVolumeText", "Volume"),
        ("MediaPlayerViewDefaultSeekText", "Seek"),
        ("MediaPlayerViewDefaultSeekBackText", "Back {0} seconds"),
        ("MediaPlayerViewDefaultSeekForwardText", "Forward {0} seconds"),
        ("MediaPlayerViewDefaultSpeedText", "Playback speed"),
        ("MediaPlayerViewDefaultNormalSpeedText", "Normal"),
        ("MediaPlayerViewDefaultFullScreenText", "Full screen"),
        ("MediaPlayerViewDefaultExitFullScreenText", "Exit full screen"),
        ("MediaPlayerViewDefaultRetryText", "Retry"),
        ("MediaPlayerViewDefaultErrorText", "This media could not be played."),
        ("MediaPlayerViewDefaultLoadingText", "Loading"),
        ("MediaPlayerViewDefaultTimeText", "{0} of {1}"));
}
