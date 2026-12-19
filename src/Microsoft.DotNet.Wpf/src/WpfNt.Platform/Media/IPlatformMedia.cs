// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Media;

/// <summary>
/// Audio and video playback (docs/MEDIA.md): what WPF's <c>MediaPlayer</c>, <c>MediaElement</c> and
/// <c>VideoDrawing</c> use instead of milcore's Windows Media Player pipeline. The decoders are the system's (Media
/// Foundation, GStreamer, AVFoundation, Android's MediaPlayer); WPF NT draws the decoded frames itself.
/// </summary>
public interface IPlatformMedia
{
    /// <summary>Gets the name of the backend, such as "GStreamer".</summary>
    string Name { get; }

    /// <summary>Creates a player. Its notifications go to <paramref name="client"/>, on any thread.</summary>
    IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client);
}

/// <summary>
/// One media pipeline. Called on the WPF thread that owns the <c>MediaPlayer</c>; implementations decode on threads
/// of their own and report through <see cref="IPlatformMediaPlayerClient"/>.
/// </summary>
/// <remarks>
/// A player starts paused: <see cref="Open"/> loads the media and prerolls it (the first video frame becomes
/// <see cref="CurrentFrame"/>), then reports <see cref="IPlatformMediaPlayerClient.OnOpened"/>. Playback runs while
/// <see cref="Rate"/> is above zero.
/// </remarks>
public interface IPlatformMediaPlayer : IDisposable
{
    /// <summary>
    /// Opens media: an absolute URI (<c>file</c>, <c>http</c>, <c>https</c>, or a scheme the backend knows). Replaces
    /// what was open. Failures are reported through <see cref="IPlatformMediaPlayerClient.OnFailed"/>.
    /// </summary>
    void Open(Uri source);

    /// <summary>Closes the media (the player can open other media afterwards).</summary>
    void Close();

    /// <summary>Gets or sets the playback rate: 0 pauses, 1 is normal speed.</summary>
    double Rate { get; set; }

    /// <summary>Gets or sets the position (setting it seeks).</summary>
    TimeSpan Position { get; set; }

    /// <summary>Gets the duration, or null when unknown (not opened, or a live stream).</summary>
    TimeSpan? Duration { get; }

    /// <summary>Gets or sets the volume, from 0 to 1 (linear).</summary>
    double Volume { get; set; }

    /// <summary>Gets or sets the balance, from -1 (left) to 1 (right).</summary>
    double Balance { get; set; }

    /// <summary>
    /// Gets or sets whether seeking while paused updates the frame (WPF's <c>ScrubbingEnabled</c>). Backends that
    /// always show the frame of a seek may ignore it.
    /// </summary>
    bool IsScrubbingEnabled { get; set; }

    /// <summary>Gets whether the media has audio.</summary>
    bool HasAudio { get; }

    /// <summary>Gets whether the media has video.</summary>
    bool HasVideo { get; }

    /// <summary>Gets the video's width in pixels (square pixels), or 0.</summary>
    int NaturalWidth { get; }

    /// <summary>Gets the video's height in pixels, or 0.</summary>
    int NaturalHeight { get; }

    /// <summary>Gets whether the player is buffering (network media).</summary>
    bool IsBuffering { get; }

    /// <summary>Gets the buffering progress, from 0 to 1.</summary>
    double BufferingProgress { get; }

    /// <summary>Gets the download progress, from 0 to 1 (1 for local files).</summary>
    double DownloadProgress { get; }

    /// <summary>Gets whether the media can be paused (false for some live streams).</summary>
    bool CanPause { get; }

    /// <summary>Gets the current video frame, or null (audio only, or nothing decoded yet). Any thread.</summary>
    VideoFrame? CurrentFrame { get; }
}

/// <summary>Receives a player's notifications, on any thread.</summary>
public interface IPlatformMediaPlayerClient
{
    /// <summary>The media is open and prerolled: duration, size and streams are known.</summary>
    void OnOpened();

    /// <summary>Opening or playing failed.</summary>
    void OnFailed(MediaFailure failure, string message);

    /// <summary>Playback reached the end.</summary>
    void OnEnded();

    /// <summary>Buffering started (network media).</summary>
    void OnBufferingStarted();

    /// <summary>Buffering ended.</summary>
    void OnBufferingEnded();

    /// <summary>A script command embedded in the media (markers, captions), where the backend reports them.</summary>
    void OnScriptCommand(string parameterType, string parameterValue);

    /// <summary>A new video frame is available (<see cref="IPlatformMediaPlayer.CurrentFrame"/>).</summary>
    void OnNewFrame();
}

/// <summary>Why media failed.</summary>
public enum MediaFailure
{
    /// <summary>Another error.</summary>
    Other,

    /// <summary>The file or URL was not found.</summary>
    NotFound,

    /// <summary>The format or a codec is not supported by the system's decoders.</summary>
    UnsupportedFormat,

    /// <summary>A download failed.</summary>
    DownloadFailed,

    /// <summary>The system has no media framework WPF NT can use (for example GStreamer is not installed).</summary>
    NoBackend,
}

/// <summary>
/// A decoded video frame: 32-bit BGRA pixels (opaque, so premultiplied as well), rows of <see cref="Width"/> pixels
/// without padding. Frames are immutable once published.
/// </summary>
public sealed class VideoFrame
{
    /// <summary>Initializes a new instance of the <see cref="VideoFrame"/> class.</summary>
    public VideoFrame(byte[] pixels, int width, int height, TimeSpan time, long sequence)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0 || pixels.Length < (long)width * height * 4)
        {
            throw new ArgumentException("The pixels do not cover the frame.", nameof(pixels));
        }

        Pixels = pixels;
        Width = width;
        Height = height;
        Time = time;
        Sequence = sequence;
    }

    /// <summary>Gets the BGRA pixels.</summary>
    public byte[] Pixels { get; }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the frame's presentation time.</summary>
    public TimeSpan Time { get; }

    /// <summary>Gets a number that grows with each frame a player publishes.</summary>
    public long Sequence { get; }
}
