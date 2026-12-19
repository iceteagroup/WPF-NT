// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a media player and do with it (docs/MCP.md, "Actions", "Reading data"):
// explicit implementations, no new public members. One row: the source and the playback state (times as the player
// shows them; seconds among the values). play, pause, stop, seek, set_volume, mute and set_speed do what the player's
// buttons and keys do; click_button is a real click on one of its buttons (its controls shown first).
public partial class MediaPlayerView : IAutomationActions, IAutomationData
{
    private static readonly string[] s_mediaButtons = ["play", "stop", "back", "forward", "mute", "speed", "full_screen", "big_play", "retry"];

    private static readonly AutomationActionTable s_mediaActions = new(
        AutomationActionTable.Action<MediaPlayerView>("play", "Starts or resumes playback (from the start after the end).", [], (m, _) =>
        {
            m.AutomationSource();
            m.Play();
            return m.AutomationState();
        }),
        AutomationActionTable.Action<MediaPlayerView>("pause", "Pauses playback.", [], (m, _) =>
        {
            m.AutomationSource();
            m.Pause();
            return m.AutomationState();
        }),
        AutomationActionTable.Action<MediaPlayerView>("stop", "Stops playback and goes back to the start.", [], (m, _) =>
        {
            m.AutomationSource();
            m.Stop();
            return m.AutomationState();
        }),
        AutomationActionTable.Action<MediaPlayerView>("seek", "Seeks to a position (clamped to the media), or by an offset.",
            [PlatformAutomation.Parameter("position", typeof(string), "The position: seconds, or m:ss / h:mm:ss.", required: false),
             PlatformAutomation.Parameter("by", typeof(double), "Or an offset in seconds (negative: back).", required: false)], (m, a) =>
            {
                m.AutomationSource();
                if (DrawnControlAutomation.OptionalNumber(a, "by") is double by)
                {
                    m.SeekBy(TimeSpan.FromSeconds(by));
                }
                else
                {
                    m.Seek(DrawnControlAutomation.Time(a, "position"));
                }

                return m.AutomationState();
            }),
        AutomationActionTable.Action<MediaPlayerView>("set_volume", "Sets the volume, 0 to 1 (unmutes when it goes up), as the volume slider does.",
            [PlatformAutomation.Parameter("volume", typeof(double), "The volume, 0 to 1 (or a percentage above 1).")], (m, a) =>
            {
                double volume = DrawnControlAutomation.Number(a, "volume");
                volume = Math.Clamp(volume > 1 ? volume / 100 : volume, 0, 1);
                m.ChangeVolume(volume - m.Volume);
                return m.AutomationState();
            }),
        AutomationActionTable.Action<MediaPlayerView>("mute", "Mutes or unmutes, as the mute button does.",
            [PlatformAutomation.Parameter("muted", typeof(bool), "Whether to mute (default: true).", required: false)], (m, a) =>
            {
                m.IsMuted = PlatformAutomation.Bool(a, "muted", true);
                m.ShowControls();
                return m.AutomationState();
            }),
        AutomationActionTable.Action<MediaPlayerView>("set_speed", "Sets the playback speed (one of 0.5, 1, 1.25, 1.5, 2), as the speed menu does.",
            [PlatformAutomation.Parameter("speed", typeof(double), "The speed ratio.")], (m, a) =>
            {
                double speed = DrawnControlAutomation.Number(a, "speed");
                double chosen = PlaybackSpeeds.OrderBy(s => Math.Abs(s - speed)).First();
                if (Math.Abs(chosen - speed) > 1e-6)
                {
                    throw new AutomationException($"the player has no speed {speed} ({string.Join(", ", PlaybackSpeeds)})");
                }

                m.SpeedRatio = chosen;
                m.ShowControls();
                return m.AutomationState();
            }),
        AutomationActionTable.Action<MediaPlayerView>("click_button", "A real click on one of the player's buttons (its controls shown first): " + string.Join(", ", s_mediaButtons) + ".",
            [PlatformAutomation.Parameter("button", typeof(string), "The button: " + string.Join(", ", s_mediaButtons) + ".")], (m, a) =>
            {
                string name = PlatformAutomation.RequiredText(a, "button").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
                MediaStage stage = m.Stage;
                MediaButton button = name switch
                {
                    "play" or "pause" or "play_pause" => stage.PlayButton,
                    "stop" => stage.StopButton,
                    "back" or "skip_back" or "rewind" => stage.BackButton,
                    "forward" or "skip_forward" => stage.ForwardButton,
                    "mute" or "unmute" => stage.MuteButton,
                    "speed" => stage.SpeedButton,
                    "full_screen" or "fullscreen" => stage.FullScreenButton,
                    "big_play" => stage.BigPlay,
                    "retry" => stage.Retry,
                    _ => throw new AutomationException($"the player has no button '{name}' ({string.Join(", ", s_mediaButtons)})"),
                };
                m.ShowControls();
                m.UpdateLayout();
                if (!button.IsVisible || button.ActualWidth <= 0)
                {
                    throw new AutomationException($"the {name} button is not shown now (state {m.State}{(m.IsAudioLayout ? ", audio layout" : "")})");
                }

                return DrawnControlAutomation.With(PlatformAutomation.Click(button, twice: false), ("state", m.State.ToString()));
            }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_mediaActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_mediaActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        var details = new Dictionary<string, object>
        {
            ["kind"] = "media",
            ["title"] = Title,
            ["subtitle"] = Subtitle,
            ["mode"] = Mode.ToString(),
            ["audio_layout"] = IsAudioLayout,
            ["has_video"] = HasVideo,
            ["full_screen"] = IsFullScreen,
            ["controls_visible"] = AreControlsVisible,
            ["buffered"] = BufferedFraction,
            ["error"] = ErrorMessage,
            ["speeds"] = PlaybackSpeeds.ToArray(),
            ["buttons"] = s_mediaButtons,
        };

        MediaPlayerView[] one = [this];
        return DrawnControlAutomation.Page(one, offset, limit, options, ["Source", "State", "Position", "Duration", "Playing", "Volume", "Muted", "Speed"],
            m => [m.Source?.OriginalString, m.State.ToString(), FormatTime(m.Position, m.Duration), FormatTime(m.Duration, m.Duration), m.IsPlaying, m.Volume, m.IsMuted, FormatSpeed(m.SpeedRatio)],
            m => [m.Source?.OriginalString, m.State.ToString(), m.Position.TotalSeconds, m.Duration.TotalSeconds, m.IsPlaying, m.Volume, m.IsMuted, m.SpeedRatio], details);
    }

    private void AutomationSource()
    {
        if (Source is null)
        {
            throw new AutomationException("the player has no Source");
        }

        if (State == MediaPlayerViewState.Failed)
        {
            throw new AutomationException("the media failed to open: " + ErrorMessage + " (click_button retry)");
        }
    }

    private Dictionary<string, object> AutomationState()
        => DrawnControlAutomation.Result(("state", State.ToString()), ("playing", IsPlaying), ("position", FormatTime(Position, Duration)), ("volume", Volume), ("muted", IsMuted), ("speed", SpeedRatio));
}
