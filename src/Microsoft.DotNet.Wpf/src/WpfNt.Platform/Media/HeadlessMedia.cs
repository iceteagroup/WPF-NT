// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace WpfNt.Platform.Media;

/// <summary>
/// The headless platform's media backend: a deterministic fake player for tests (docs/MEDIA.md). It decodes nothing;
/// media are described by their URI, and frames are synthetic: the top-left quarter red, the top-right green, the
/// bottom-left blue, the bottom-right a gray whose shade tells the frame (<see cref="FrameShade"/>).
/// </summary>
/// <remarks>
/// <para>
/// URIs: <c>headless://video?duration=2&amp;width=320&amp;height=240&amp;fps=10&amp;audio=1</c> (video, with audio unless
/// <c>audio=0</c>), <c>headless://audio?duration=1</c> (audio only), <c>headless://fail?reason=notfound|format|other</c>,
/// <c>markers=0.5:caption:Hello;1:url:x</c> (script commands at times in seconds), <c>buffering=1</c> (buffering
/// events while opening). A file URI opens if the file exists (audio only for audio extensions such as <c>.wav</c>)
/// with the defaults: 2 seconds, 320 x 240, 10 frames per second. HTTP URIs buffer, then open with the defaults.
/// </para>
/// <para>
/// Time is real time, or, with <see cref="ManualClock"/>, moves only with <see cref="Advance"/>.
/// </para>
/// </remarks>
public sealed class HeadlessMedia : IPlatformMedia
{
    private static readonly string[] s_audioExtensions = [".wav", ".mp3", ".ogg", ".oga", ".opus", ".m4a", ".aac", ".flac", ".wma"];

    private readonly object _lock = new();
    private readonly List<HeadlessMediaPlayer> _players = new();
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private Timer? _timer;
    private TimeSpan _manualTime;
    private TimeSpan _offset;
    private bool _manual;

    /// <inheritdoc/>
    public string Name => "Headless";

    /// <summary>
    /// Gets or sets whether time moves only with <see cref="Advance"/> (deterministic tests). Default: real time.
    /// </summary>
    public bool ManualClock
    {
        get => _manual;
        set
        {
            lock (_lock)
            {
                if (value == _manual)
                {
                    return;
                }

                // Keep the clock continuous across the switch.
                TimeSpan now = Now;
                _manual = value;
                if (value)
                {
                    _manualTime = now;
                }
                else
                {
                    _offset = now - _stopwatch.Elapsed;
                }
            }
        }
    }

    /// <summary>Gets the media clock.</summary>
    public TimeSpan Now => _manual ? _manualTime : _stopwatch.Elapsed + _offset;

    /// <summary>Raised when a player of this backend opened media (any thread; tests).</summary>
    public event Action<Uri>? MediaOpened;

    internal void RaiseMediaOpened(Uri source) => MediaOpened?.Invoke(source);

    /// <summary>Gets the number of frames per second of media without an <c>fps</c> parameter.</summary>
    public const int DefaultFramesPerSecond = 10;

    /// <summary>The gray shade of a frame's bottom-right quarter.</summary>
    public static byte FrameShade(int frameIndex) => (byte)((frameIndex * 16) % 256);

    /// <summary>Moves the manual clock forward and updates the players (frames, end, script commands).</summary>
    public void Advance(TimeSpan time)
    {
        lock (_lock)
        {
            _manualTime += time;
        }

        Update();
    }

    /// <inheritdoc/>
    public IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client)
    {
        var player = new HeadlessMediaPlayer(this, client);
        lock (_lock)
        {
            _players.Add(player);
            _timer ??= new Timer(_ => Update(), null, 15, 15);
        }

        return player;
    }

    internal void Remove(HeadlessMediaPlayer player)
    {
        lock (_lock)
        {
            _players.Remove(player);
            if (_players.Count == 0)
            {
                _timer?.Dispose();
                _timer = null;
            }
        }
    }

    private void Update()
    {
        HeadlessMediaPlayer[] players;
        lock (_lock)
        {
            players = _players.ToArray();
        }

        foreach (HeadlessMediaPlayer player in players)
        {
            player.Update();
        }
    }

    internal static Description Describe(Uri uri)
    {
        var d = new Description();
        Dictionary<string, string> query = ParseQuery(uri.Query);
        if (uri.Scheme == "headless")
        {
            switch (uri.Host)
            {
                case "audio":
                    d.HasVideo = false;
                    break;
                case "fail":
                    d.Failure = (query.GetValueOrDefault("reason") ?? "other") switch
                    {
                        "notfound" => MediaFailure.NotFound,
                        "format" => MediaFailure.UnsupportedFormat,
                        "download" => MediaFailure.DownloadFailed,
                        _ => MediaFailure.Other,
                    };
                    break;
            }
        }
        else if (uri.IsFile)
        {
            if (!File.Exists(uri.LocalPath))
            {
                d.Failure = MediaFailure.NotFound;
            }
            else if (Array.IndexOf(s_audioExtensions, Path.GetExtension(uri.LocalPath).ToLowerInvariant()) >= 0)
            {
                d.HasVideo = false;
            }
        }
        else if (uri.Scheme is "http" or "https")
        {
            d.Network = true;
        }

        if (query.TryGetValue("duration", out string? duration))
        {
            d.Duration = TimeSpan.FromSeconds(double.Parse(duration, CultureInfo.InvariantCulture));
        }

        if (query.TryGetValue("width", out string? width))
        {
            d.Width = int.Parse(width, CultureInfo.InvariantCulture);
        }

        if (query.TryGetValue("height", out string? height))
        {
            d.Height = int.Parse(height, CultureInfo.InvariantCulture);
        }

        if (query.TryGetValue("fps", out string? fps))
        {
            d.FramesPerSecond = Math.Max(1, int.Parse(fps, CultureInfo.InvariantCulture));
        }

        if (query.TryGetValue("audio", out string? audio))
        {
            d.HasAudio = audio != "0";
        }

        if (query.TryGetValue("buffering", out string? buffering))
        {
            d.Network |= buffering != "0";
        }

        if (query.TryGetValue("markers", out string? markers))
        {
            foreach (string marker in markers.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = marker.Split(':', 3);
                if (parts.Length == 3)
                {
                    d.Markers.Add((TimeSpan.FromSeconds(double.Parse(parts[0], CultureInfo.InvariantCulture)), parts[1], parts[2]));
                }
            }
        }

        return d;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            string key = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
            result[key] = eq < 0 ? string.Empty : Uri.UnescapeDataString(pair[(eq + 1)..]);
        }

        return result;
    }

    internal sealed class Description
    {
        public TimeSpan Duration = TimeSpan.FromSeconds(2);
        public int Width = 320;
        public int Height = 240;
        public int FramesPerSecond = DefaultFramesPerSecond;
        public bool HasVideo = true;
        public bool HasAudio = true;
        public bool Network;
        public MediaFailure? Failure;
        public List<(TimeSpan Time, string Type, string Value)> Markers = new();
    }
}

/// <summary>A player of <see cref="HeadlessMedia"/>.</summary>
internal sealed class HeadlessMediaPlayer : IPlatformMediaPlayer
{
    private readonly HeadlessMedia _media;
    private readonly IPlatformMediaPlayerClient _client;
    private readonly object _lock = new();
    private HeadlessMedia.Description? _description;
    private int _generation;
    private bool _opened;
    private bool _ended;
    private double _rate;
    private TimeSpan _anchorPosition;
    private TimeSpan _anchorTime;
    private TimeSpan _lastMarkerCheck;
    private int _frameIndex = -1;
    private long _sequence;
    private VideoFrame? _frame;
    private bool _disposed;

    internal HeadlessMediaPlayer(HeadlessMedia media, IPlatformMediaPlayerClient client)
    {
        _media = media;
        _client = client;
    }

    public double Rate
    {
        get => _rate;
        set
        {
            lock (_lock)
            {
                Rebase();
                _rate = Math.Max(0, value);
            }
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_lock)
            {
                return CurrentPosition();
            }
        }

        set
        {
            Action? notify;
            lock (_lock)
            {
                TimeSpan duration = _description?.Duration ?? TimeSpan.MaxValue;
                _anchorPosition = value < TimeSpan.Zero ? TimeSpan.Zero : value > duration ? duration : value;
                _anchorTime = _media.Now;
                _lastMarkerCheck = _anchorPosition;
                _ended = false;
                notify = _opened && (_rate > 0 || IsScrubbingEnabled) ? PublishFrame(_anchorPosition, force: true) : null;
            }

            notify?.Invoke();
        }
    }

    public TimeSpan? Duration => _opened ? _description?.Duration : null;

    public double Volume { get; set; } = 0.5;

    public double Balance { get; set; }

    public bool IsScrubbingEnabled { get; set; }

    public bool HasAudio => _opened && _description!.HasAudio;

    public bool HasVideo => _opened && _description!.HasVideo;

    public int NaturalWidth => HasVideo ? _description!.Width : 0;

    public int NaturalHeight => HasVideo ? _description!.Height : 0;

    public bool IsBuffering { get; private set; }

    public double BufferingProgress { get; private set; }

    public double DownloadProgress { get; private set; }

    public bool CanPause => true;

    public VideoFrame? CurrentFrame => Volatile.Read(ref _frame);

    public void Open(Uri source)
    {
        int generation;
        lock (_lock)
        {
            generation = ++_generation;
            _opened = false;
            _ended = false;
            _description = null;
            _frame = null;
            _frameIndex = -1;
            _anchorPosition = TimeSpan.Zero;
            _anchorTime = _media.Now;
            _lastMarkerCheck = TimeSpan.Zero;
            IsBuffering = false;
            BufferingProgress = 0;
            DownloadProgress = 0;
        }

        // Opening is asynchronous, as with real media.
        ThreadPool.QueueUserWorkItem(_ => FinishOpen(source, generation));
    }

    private void FinishOpen(Uri source, int generation)
    {
        HeadlessMedia.Description description = HeadlessMedia.Describe(source);
        if (description.Failure is { } failure)
        {
            if (generation == _generation)
            {
                _client.OnFailed(failure, failure switch
                {
                    MediaFailure.NotFound => $"WPF NT (headless media): '{source}' was not found.",
                    MediaFailure.UnsupportedFormat => $"WPF NT (headless media): the format of '{source}' is not supported.",
                    _ => $"WPF NT (headless media): '{source}' failed.",
                });
            }

            return;
        }

        if (description.Network)
        {
            lock (_lock)
            {
                IsBuffering = true;
            }

            _client.OnBufferingStarted();
            lock (_lock)
            {
                IsBuffering = false;
                BufferingProgress = 1;
            }

            _client.OnBufferingEnded();
        }

        lock (_lock)
        {
            if (generation != _generation || _disposed)
            {
                return;
            }

            _description = description;
            _opened = true;
            DownloadProgress = 1;
            BufferingProgress = 1;
            _anchorTime = _media.Now;
            PublishFrame(_anchorPosition, force: true);
        }

        _client.OnOpened();
        _media.RaiseMediaOpened(source);
    }

    public void Close()
    {
        lock (_lock)
        {
            _generation++;
            _opened = false;
            _description = null;
            _frame = null;
            _frameIndex = -1;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _generation++;
        }

        _media.Remove(this);
    }

    /// <summary>Moves playback to the clock (frames, end, script commands). Any thread.</summary>
    internal void Update()
    {
        var notifications = new List<Action>();
        lock (_lock)
        {
            if (!_opened || _rate <= 0 || _ended)
            {
                return;
            }

            TimeSpan position = CurrentPosition();
            if (PublishFrame(position, force: false) is { } frame)
            {
                notifications.Add(frame);
            }

            foreach ((TimeSpan time, string type, string value) in _description!.Markers)
            {
                if (time > _lastMarkerCheck && time <= position)
                {
                    notifications.Add(() => _client.OnScriptCommand(type, value));
                }
            }

            _lastMarkerCheck = position;
            if (position >= _description.Duration)
            {
                _ended = true;
                notifications.Add(_client.OnEnded);
            }
        }

        foreach (Action notify in notifications)
        {
            notify();
        }
    }

    private TimeSpan CurrentPosition()
    {
        TimeSpan position = _anchorPosition + ((_media.Now - _anchorTime) * _rate);
        TimeSpan duration = _description?.Duration ?? TimeSpan.MaxValue;
        return position > duration ? duration : position;
    }

    private void Rebase()
    {
        _anchorPosition = CurrentPosition();
        _anchorTime = _media.Now;
    }

    /// <summary>Publishes the frame of a position if it changed; returns the notification to send outside the lock.</summary>
    private Action? PublishFrame(TimeSpan position, bool force)
    {
        HeadlessMedia.Description? d = _description;
        if (d is null || !d.HasVideo)
        {
            return null;
        }

        int last = Math.Max(0, (int)Math.Ceiling(d.Duration.TotalSeconds * d.FramesPerSecond) - 1);
        int index = Math.Min(last, (int)Math.Floor(position.TotalSeconds * d.FramesPerSecond));
        if (index == _frameIndex && !force)
        {
            return null;
        }

        if (index != _frameIndex || _frame is null)
        {
            _frameIndex = index;
            Volatile.Write(ref _frame, CreateFrame(d.Width, d.Height, index, TimeSpan.FromSeconds((double)index / d.FramesPerSecond), ++_sequence));
        }

        return _client.OnNewFrame;
    }

    private static VideoFrame CreateFrame(int width, int height, int index, TimeSpan time, long sequence)
    {
        byte[] pixels = new byte[width * height * 4];
        byte shade = HeadlessMedia.FrameShade(index);
        int halfX = width / 2, halfY = height / 2;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = ((y * width) + x) * 4;
                (byte b, byte g, byte r) = (x < halfX, y < halfY) switch
                {
                    (true, true) => ((byte)0, (byte)0, (byte)255),
                    (false, true) => ((byte)0, (byte)255, (byte)0),
                    (true, false) => ((byte)255, (byte)0, (byte)0),
                    _ => (shade, shade, shade),
                };
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = 255;
            }
        }

        return new VideoFrame(pixels, width, height, time, sequence);
    }
}
