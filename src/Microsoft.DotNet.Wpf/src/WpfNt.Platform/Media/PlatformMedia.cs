// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;

namespace WpfNt.Platform.Media;

/// <summary>
/// Selects the media backend WPF's <c>MediaPlayer</c> uses (docs/MEDIA.md): the one set with <see cref="Use"/>; the
/// one named by the <c>WPFNT_MEDIA</c> environment variable (<c>MediaFoundation</c>, <c>GStreamer</c>,
/// <c>AVFoundation</c>, <c>Headless</c>, <c>None</c>); the platform's (<see cref="IPlatform.Media"/>); the operating
/// system's default (<see cref="SystemDefault"/>).
/// </summary>
public static class PlatformMedia
{
    private static IPlatformMedia? s_override;
    private static IPlatformMedia? s_systemDefault;

    /// <summary>Gets the media backend for new players.</summary>
    public static IPlatformMedia Current
    {
        get
        {
            if (Volatile.Read(ref s_override) is { } media)
            {
                return media;
            }

            string? requested = Environment.GetEnvironmentVariable("WPFNT_MEDIA");
            if (!string.IsNullOrEmpty(requested) && Create(requested) is { } named)
            {
                return named;
            }

            return PlatformServices.Current.Media ?? SystemDefault;
        }
    }

    /// <summary>Sets the media backend for new players (null restores the default selection).</summary>
    public static void Use(IPlatformMedia? media) => Volatile.Write(ref s_override, media);

    private static readonly object s_awakeLock = new();
    private static int s_awakeRequests;

    /// <summary>Gets how many players keep the display awake now (<see cref="KeepDisplayAwake"/>).</summary>
    public static int DisplayAwakeRequests => Volatile.Read(ref s_awakeRequests);

    /// <summary>
    /// A player started (<paramref name="awake"/> true) or stopped playing video: while any plays, the platform keeps
    /// the display awake (<see cref="Windowing.IWindowingPlatform.SetKeepDisplayAwake"/>). Each true is matched by one
    /// false. Any thread.
    /// </summary>
    public static void KeepDisplayAwake(bool awake)
    {
        // Under the lock, so the platform sees the transitions in order (it only records the state and returns).
        lock (s_awakeLock)
        {
            int before = s_awakeRequests;
            s_awakeRequests = Math.Max(0, before + (awake ? 1 : -1));
            if ((before == 0) == (s_awakeRequests == 0))
            {
                return;
            }

            try
            {
                PlatformServices.Current.Windowing?.SetKeepDisplayAwake(s_awakeRequests > 0);
            }
            catch (Exception e) when (e is PlatformNotSupportedException or InvalidOperationException)
            {
                // No platform yet (or none can run): nothing to keep awake.
            }
        }
    }

    /// <summary>
    /// Gets the operating system's backend: Media Foundation on Windows, AVFoundation on macOS, iOS and Mac Catalyst,
    /// GStreamer elsewhere (Linux, FreeBSD). Each reports a clear failure when its framework is missing.
    /// </summary>
    public static IPlatformMedia SystemDefault
    {
        get
        {
            IPlatformMedia? media = Volatile.Read(ref s_systemDefault);
            if (media is null)
            {
                IPlatformMedia created = OperatingSystem.IsWindows() ? new MediaFoundation.MediaFoundationMedia()
                    : OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsTvOS() ? new AVFoundation.AVFoundationMedia()
                    : OperatingSystem.IsAndroid() ? new UnavailableMedia("Android", "WPF NT: media on Android needs the Android platform backend (WpfNt.Platform.Android).")
                    : OperatingSystem.IsBrowser() || OperatingSystem.IsWasi() ? new UnavailableMedia("None", "WPF NT: this platform has no media backend.")
                    : new GStreamer.GStreamerMedia();
                media = Interlocked.CompareExchange(ref s_systemDefault, created, null) ?? created;
            }

            return media;
        }
    }

    private static IPlatformMedia? Create(string name) => name.ToLowerInvariant() switch
    {
        "mediafoundation" or "mf" => new MediaFoundation.MediaFoundationMedia(),
        "gstreamer" or "gst" => new GStreamer.GStreamerMedia(),
        "avfoundation" => new AVFoundation.AVFoundationMedia(),
        "headless" or "fake" => new HeadlessMedia(),
        "none" => new UnavailableMedia("None", "WPF NT: media playback is turned off (WPFNT_MEDIA=None)."),
        "system" => SystemDefault,
        _ => null,
    };
}

/// <summary>A media backend that cannot play anything: every open fails with its message.</summary>
public sealed class UnavailableMedia : IPlatformMedia
{
    private readonly string _message;

    /// <summary>Initializes a new instance of the <see cref="UnavailableMedia"/> class.</summary>
    public UnavailableMedia(string name, string message)
    {
        Name = name;
        _message = message;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client) => new UnavailableMediaPlayer(client, MediaFailure.NoBackend, _message);
}

/// <summary>A player that reports a failure when it opens media.</summary>
public sealed class UnavailableMediaPlayer : IPlatformMediaPlayer
{
    private readonly IPlatformMediaPlayerClient _client;
    private readonly MediaFailure _failure;
    private readonly string _message;

    /// <summary>Initializes a new instance of the <see cref="UnavailableMediaPlayer"/> class.</summary>
    public UnavailableMediaPlayer(IPlatformMediaPlayerClient client, MediaFailure failure, string message)
    {
        _client = client;
        _failure = failure;
        _message = message;
    }

    /// <inheritdoc/>
    public double Rate { get; set; }

    /// <inheritdoc/>
    public TimeSpan Position { get; set; }

    /// <inheritdoc/>
    public TimeSpan? Duration => null;

    /// <inheritdoc/>
    public double Volume { get; set; }

    /// <inheritdoc/>
    public double Balance { get; set; }

    /// <inheritdoc/>
    public bool IsScrubbingEnabled { get; set; }

    /// <inheritdoc/>
    public bool HasAudio => false;

    /// <inheritdoc/>
    public bool HasVideo => false;

    /// <inheritdoc/>
    public int NaturalWidth => 0;

    /// <inheritdoc/>
    public int NaturalHeight => 0;

    /// <inheritdoc/>
    public bool IsBuffering => false;

    /// <inheritdoc/>
    public double BufferingProgress => 0;

    /// <inheritdoc/>
    public double DownloadProgress => 0;

    /// <inheritdoc/>
    public bool CanPause => false;

    /// <inheritdoc/>
    public VideoFrame? CurrentFrame => null;

    /// <inheritdoc/>
    public void Open(Uri source) => ThreadPool.QueueUserWorkItem(_ => _client.OnFailed(_failure, _message));

    /// <inheritdoc/>
    public void Close()
    {
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }
}
