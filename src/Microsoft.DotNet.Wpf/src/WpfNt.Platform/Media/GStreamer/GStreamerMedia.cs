// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using static WpfNt.Platform.Media.GStreamer.GstApi;

namespace WpfNt.Platform.Media.GStreamer;

/// <summary>
/// Media through GStreamer 1.x (Linux; docs/MEDIA.md): a <c>playbin</c> per player, with an <c>appsink</c> receiving
/// the video as BGRx frames and the default audio sink (<c>autoaudiosink</c>; <c>WPFNT_GST_AUDIO_SINK</c> names
/// another, such as <c>fakesink</c>). The codecs are the system's plugins. GStreamer is loaded only when media is
/// opened; without it, opening fails with a message naming the packages to install.
/// </summary>
public sealed class GStreamerMedia : IPlatformMedia
{
    /// <inheritdoc/>
    public string Name => "GStreamer";

    /// <summary>Gets null when GStreamer can be used, otherwise why not (loads GStreamer).</summary>
    public static string? UnavailableReason => EnsureLoaded();

    /// <inheritdoc/>
    public IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client) =>
        EnsureLoaded() is { } reason ? new UnavailableMediaPlayer(client, MediaFailure.NoBackend, reason) : new GStreamerMediaPlayer(client);
}

/// <summary>A <c>playbin</c> pipeline.</summary>
internal sealed unsafe class GStreamerMediaPlayer : IPlatformMediaPlayer
{
    private static nint s_callbacks;

    private readonly IPlatformMediaPlayerClient _client;
    private readonly object _lock = new();
    private readonly object _frameLock = new();
    private volatile bool _acceptFrames;
    private readonly nint _playbin;
    private readonly nint _appsink;
    private readonly nint _panorama;
    private readonly nint _bus;
    private readonly Thread _busThread;
    private GCHandle _self;
    private volatile bool _disposed;
    private bool _audioFallback;

    /// <summary>Set when the default audio output failed once: later players play without sound from the start.</summary>
    private static volatile bool s_noAudioOutput;

    // State (under _lock).
    private Uri? _source;
    private bool _opening;
    private bool _opened;
    private bool _buffering;
    private double _rate;
    private double _pipelineRate = 1;
    private TimeSpan? _pendingSeek;
    private TimeSpan _lastPosition;
    private TimeSpan? _duration;
    private bool _hasAudio;
    private bool _hasVideo;
    private int _bufferingPercent = 100;
    private bool _local;
    private double _volume = 0.5;
    private double _balance;

    private VideoFrame? _frame;
    private long _sequence;
    private int _width;
    private int _height;

    internal GStreamerMediaPlayer(IPlatformMediaPlayerClient client)
    {
        _client = client;
        _playbin = Make("playbin", null);
        if (_playbin == 0)
        {
            throw new InvalidOperationException("WPF NT: GStreamer's playbin element is missing (install gstreamer1.0-plugins-base).");
        }

        _self = GCHandle.Alloc(this, GCHandleType.Weak);

        // Video: BGRx frames with square pixels, to an appsink that keeps the latest frame.
        _appsink = Make("appsink", null);
        if (_appsink != 0)
        {
            fixed (byte* caps = Utf8("video/x-raw,format=BGRx,pixel-aspect-ratio=1/1"))
            {
                nint c = gst_caps_from_string(caps);
                gst_app_sink_set_caps(_appsink, c);
                gst_mini_object_unref(c);
            }

            gst_app_sink_set_max_buffers(_appsink, 2);
            gst_app_sink_set_drop(_appsink, 1);
            gst_app_sink_set_callbacks(_appsink, Callbacks(), GCHandle.ToIntPtr(_self), 0);
            SetObject(_playbin, "video-sink", _appsink);
        }

        // Audio: the default sink (or the one asked for), with a panorama filter for the balance.
        if (Environment.GetEnvironmentVariable("WPFNT_GST_AUDIO_SINK") is { Length: > 0 } sinkName && Make(sinkName, null) is var audioSink and not 0)
        {
            SetObject(_playbin, "audio-sink", audioSink);
            _audioFallback = true;
        }
        else if (s_noAudioOutput)
        {
            UseSilentAudioSink();
        }

        _panorama = Make("audiopanorama", null);
        if (_panorama != 0)
        {
            SetObject(_playbin, "audio-filter", _panorama);
        }

        SetDouble(_playbin, "volume", _volume);

        _bus = gst_element_get_bus(_playbin);
        _busThread = new Thread(BusLoop) { IsBackground = true, Name = "WPF NT GStreamer bus" };
        _busThread.Start();
    }

    public double Rate
    {
        get => _rate;
        set
        {
            lock (_lock)
            {
                _rate = Math.Max(0, value);
                ApplyRateLocked();
            }
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_lock)
            {
                if (_pendingSeek is { } pending)
                {
                    return pending;
                }

                if (_opened)
                {
                    long position;
                    if (gst_element_query_position(_playbin, FormatTime, &position) != 0 && position >= 0)
                    {
                        _lastPosition = TimeSpan.FromTicks(position / 100);
                    }
                }

                return _duration is { } d && _lastPosition > d ? d : _lastPosition;
            }
        }

        set
        {
            lock (_lock)
            {
                TimeSpan position = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                _lastPosition = position;
                if (!_opened)
                {
                    _pendingSeek = position;
                    return;
                }

                Seek(position);
            }
        }
    }

    public TimeSpan? Duration => _duration;

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            SetDouble(_playbin, "volume", _volume);
        }
    }

    public double Balance
    {
        get => _balance;
        set
        {
            _balance = Math.Clamp(value, -1, 1);
            if (_panorama != 0)
            {
                SetFloat(_panorama, "panorama", (float)_balance);
            }
        }
    }

    public bool IsScrubbingEnabled { get; set; }

    public bool HasAudio => _hasAudio;

    public bool HasVideo => _hasVideo;

    public int NaturalWidth => _hasVideo ? _width : 0;

    public int NaturalHeight => _hasVideo ? _height : 0;

    public bool IsBuffering => _buffering;

    public double BufferingProgress => _bufferingPercent / 100.0;

    public double DownloadProgress => _local || _opened ? 1 : _bufferingPercent / 100.0;

    public bool CanPause => true;

    public VideoFrame? CurrentFrame => Volatile.Read(ref _frame);

    public void Open(Uri source)
    {
        if (source.IsFile && !System.IO.File.Exists(source.LocalPath))
        {
            Close();
            ThreadPool.QueueUserWorkItem(_ => _client.OnFailed(MediaFailure.NotFound, $"WPF NT (GStreamer): '{source.LocalPath}' was not found."));
            return;
        }

        lock (_lock)
        {
            gst_element_set_state(_playbin, StateNull);

            // Drop the messages of what was open (an error of the previous attempt must not fail this one).
            gst_bus_set_flushing(_bus, 1);
            gst_bus_set_flushing(_bus, 0);
            ResetLocked();
            _source = source;
            _acceptFrames = true;
            _local = source.IsFile;
            _opening = true;
            SetString(_playbin, "uri", source.AbsoluteUri);

            // Preroll: the first frame and the stream information, then MediaOpened (ASYNC_DONE).
            gst_element_set_state(_playbin, StatePaused);
        }
    }

    public void Close()
    {
        lock (_lock)
        {
            gst_element_set_state(_playbin, StateNull);
            ResetLocked();
        }
    }

    private void ResetLocked()
    {
        _source = null;
        _opening = false;
        _opened = false;
        _buffering = false;
        _bufferingPercent = 100;
        _pendingSeek = null;
        _lastPosition = TimeSpan.Zero;
        _duration = null;
        _hasAudio = false;
        _hasVideo = false;
        _pipelineRate = 1;
        lock (_frameLock)
        {
            _acceptFrames = false;
            _width = 0;
            _height = 0;
            Volatile.Write(ref _frame, null);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_lock)
        {
            gst_element_set_state(_playbin, StateNull);
        }

        _busThread.Join(1000);
        gst_object_unref(_bus);
        gst_object_unref(_playbin);
        _self.Free();
    }

    private void Seek(TimeSpan position)
    {
        _pendingSeek = null;
        long ns = position.Ticks * 100;
        double rate = _rate > 0 ? _rate : _pipelineRate;
        gst_element_seek(_playbin, rate, FormatTime, SeekFlagFlush | SeekFlagAccurate, SeekTypeSet, ns, SeekTypeNone, -1);
        _pipelineRate = rate;
    }

    private void ApplyRateLocked()
    {
        if (!_opened)
        {
            return;
        }

        if (_rate > 0 && Math.Abs(_rate - _pipelineRate) > 1e-9)
        {
            // A rate change is a seek from the current position.
            long position = 0;
            gst_element_query_position(_playbin, FormatTime, &position);
            gst_element_seek(_playbin, _rate, FormatTime, SeekFlagFlush | SeekFlagAccurate, SeekTypeSet, Math.Max(0, position), SeekTypeNone, -1);
            _pipelineRate = _rate;
        }

        // While buffering, the pipeline stays paused; BufferingEnded restores the state.
        gst_element_set_state(_playbin, _rate > 0 && !_buffering ? StatePlaying : StatePaused);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Bus
    // -----------------------------------------------------------------------------------------------------------------

    private void BusLoop()
    {
        const int Mask = MessageEos | MessageError | MessageBuffering | MessageDurationChanged | MessageAsyncDone;
        while (!_disposed)
        {
            nint message = gst_bus_timed_pop_filtered(_bus, 100_000_000UL, Mask);
            if (message == 0)
            {
                continue;
            }

            try
            {
                Handle(message);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.WriteLine("WPF NT GStreamer: " + e);
            }
            finally
            {
                gst_mini_object_unref(message);
            }
        }
    }

    private void Handle(nint message)
    {
        int type = *(int*)(message + MessageTypeOffset);
        switch (type)
        {
            case MessageAsyncDone:
            {
                bool opened = false;
                lock (_lock)
                {
                    if (_opening && !_opened)
                    {
                        _opening = false;
                        _opened = true;
                        opened = true;
                        long duration;
                        if (gst_element_query_duration(_playbin, FormatTime, &duration) != 0 && duration > 0)
                        {
                            _duration = TimeSpan.FromTicks(duration / 100);
                        }

                        _hasVideo = GetInt(_playbin, "n-video") > 0;
                        _hasAudio = GetInt(_playbin, "n-audio") > 0;
                        if (_pendingSeek is { } seek && seek > TimeSpan.Zero)
                        {
                            Seek(seek);
                        }

                        _pendingSeek = null;
                        ApplyRateLocked();
                    }
                }

                if (opened)
                {
                    _client.OnOpened();
                }

                break;
            }

            case MessageDurationChanged:
            {
                lock (_lock)
                {
                    long duration;
                    if (_opened && gst_element_query_duration(_playbin, FormatTime, &duration) != 0 && duration > 0)
                    {
                        _duration = TimeSpan.FromTicks(duration / 100);
                    }
                }

                break;
            }

            case MessageEos:
                lock (_lock)
                {
                    if (_duration is { } d)
                    {
                        _lastPosition = d;
                    }
                }

                _client.OnEnded();
                break;

            case MessageError:
            {
                nint error = 0, debug = 0;
                gst_message_parse_error(message, &error, &debug);
                uint domain = error == 0 ? 0 : *(uint*)error;
                int code = error == 0 ? 0 : *(int*)(error + 4);
                string text = ErrorMessage(error) ?? "unknown error";
                if (error != 0)
                {
                    g_error_free(error);
                }

                if (debug != 0)
                {
                    g_free(debug);
                }

                MediaFailure failure = MediaFailure.Other;
                bool local, wasOpening;
                Uri? source;
                lock (_lock)
                {
                    local = _local;
                    wasOpening = _opening;
                    source = _source;
                    _opening = false;
                }

                if (domain == gst_resource_error_quark())
                {
                    // GST_RESOURCE_ERROR_NOT_FOUND (3), OPEN_READ (5), READ (9)
                    failure = code is 3 or 5 or 9 ? (local ? MediaFailure.NotFound : MediaFailure.DownloadFailed) : MediaFailure.Other;
                }
                else if (domain == gst_stream_error_quark())
                {
                    // TYPE_NOT_FOUND (4), WRONG_TYPE (5), CODEC_NOT_FOUND (6), DECODE (7), DEMUX (9), FORMAT (11)
                    failure = code is 4 or 5 or 6 or 7 or 9 or 11 ? MediaFailure.UnsupportedFormat : MediaFailure.Other;
                }

                if (failure == MediaFailure.Other && wasOpening && source is not null && !_audioFallback)
                {
                    // Usually the audio output: autoaudiosink fails without a sound server or device. Play without
                    // sound rather than not at all (as Windows does without an audio device).
                    if (UseSilentAudioSink())
                    {
                        System.Diagnostics.Trace.WriteLine("WPF NT GStreamer: " + text + " Playing without audio output.");
                        s_noAudioOutput = true;
                        Open(source);
                        break;
                    }
                }

                _client.OnFailed(failure, "WPF NT (GStreamer): " + text);
                break;
            }

            case MessageBuffering:
            {
                int percent = 100;
                gst_message_parse_buffering(message, &percent);
                bool started = false, ended = false;
                lock (_lock)
                {
                    _bufferingPercent = percent;
                    if (percent < 100 && !_buffering && !_local)
                    {
                        _buffering = started = true;
                        if (_opened)
                        {
                            gst_element_set_state(_playbin, StatePaused);
                        }
                    }
                    else if (percent >= 100 && _buffering)
                    {
                        _buffering = false;
                        ended = true;
                        ApplyRateLocked();
                    }
                }

                if (started)
                {
                    _client.OnBufferingStarted();
                }

                if (ended)
                {
                    _client.OnBufferingEnded();
                }

                break;
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Frames (GStreamer's streaming threads)
    // -----------------------------------------------------------------------------------------------------------------

    private static nint Callbacks()
    {
        if (s_callbacks == 0)
        {
            // GstAppSinkCallbacks: eos, new_preroll, new_sample, new_event, propose_allocation, padding (copied by
            // the appsink; zeroed generously for newer versions).
            nint callbacks = (nint)NativeMemory.AllocZeroed(16, (nuint)sizeof(nint));
            ((nint*)callbacks)[1] = (nint)(delegate* unmanaged<nint, nint, int>)&OnNewPreroll;
            ((nint*)callbacks)[2] = (nint)(delegate* unmanaged<nint, nint, int>)&OnNewSample;
            s_callbacks = callbacks;
        }

        return s_callbacks;
    }

    [UnmanagedCallersOnly]
    private static int OnNewPreroll(nint appsink, nint userData) => Deliver(appsink, userData, preroll: true);

    [UnmanagedCallersOnly]
    private static int OnNewSample(nint appsink, nint userData) => Deliver(appsink, userData, preroll: false);

    private static int Deliver(nint appsink, nint userData, bool preroll)
    {
        nint sample = preroll ? gst_app_sink_pull_preroll(appsink) : gst_app_sink_pull_sample(appsink);
        if (sample == 0)
        {
            return 0;
        }

        try
        {
            if (GCHandle.FromIntPtr(userData).Target is GStreamerMediaPlayer player && !player._disposed)
            {
                player.OnSample(sample);
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("WPF NT GStreamer frame: " + e);
        }
        finally
        {
            gst_mini_object_unref(sample);
        }

        return 0; // GST_FLOW_OK
    }

    [SkipLocalsInit]
    private void OnSample(nint sample)
    {
        nint caps = gst_sample_get_caps(sample);
        nint buffer = gst_sample_get_buffer(sample);
        if (caps == 0 || buffer == 0)
        {
            return;
        }

        nint structure = gst_caps_get_structure(caps, 0);
        int width = 0, height = 0;
        fixed (byte* w = "width"u8)
        fixed (byte* h = "height"u8)
        {
            if (gst_structure_get_int(structure, w, &width) == 0 || gst_structure_get_int(structure, h, &height) == 0 || width <= 0 || height <= 0)
            {
                return;
            }
        }

        // GstMapInfo: memory, flags, data (16), size (24), maxsize, user_data[4], reserved[4].
        byte* map = stackalloc byte[128];
        new Span<byte>(map, 128).Clear();
        if (gst_buffer_map(buffer, (nint)map, 1 /* GST_MAP_READ */) == 0)
        {
            return;
        }

        byte[] pixels;
        try
        {
            byte* data = *(byte**)(map + 16);
            long size = *(long*)(map + 24);
            int rowBytes = width * 4;
            int stride = (int)(size / height);
            if (stride < rowBytes)
            {
                return;
            }

            pixels = GC.AllocateUninitializedArray<byte>(rowBytes * height);
            fixed (byte* target = pixels)
            {
                for (int y = 0; y < height; y++)
                {
                    uint* src = (uint*)(data + ((long)y * stride));
                    uint* dst = (uint*)(target + ((long)y * rowBytes));
                    for (int x = 0; x < width; x++)
                    {
                        dst[x] = src[x] | 0xFF000000u; // BGRx: opaque
                    }
                }
            }
        }
        finally
        {
            gst_buffer_unmap(buffer, (nint)map);
        }

        ulong pts = *(ulong*)(buffer + BufferPtsOffset);
        TimeSpan time = pts == ulong.MaxValue ? TimeSpan.Zero : TimeSpan.FromTicks((long)(pts / 100));
        // Not under _lock: the UI and bus threads hold it while they change the pipeline's state or seek, which wait for
        // this streaming thread.
        lock (_frameLock)
        {
            if (!_acceptFrames)
            {
                return;
            }

            _width = width;
            _height = height;
            Volatile.Write(ref _frame, new VideoFrame(pixels, width, height, time, ++_sequence));
        }

        _client.OnNewFrame();
    }

    /// <summary>Plays the audio into a <c>fakesink</c> (synchronized to the clock) instead of the default output.</summary>
    private bool UseSilentAudioSink()
    {
        _audioFallback = true;
        nint sink = Make("fakesink", null);
        if (sink == 0)
        {
            return false;
        }

        SetBoolean(sink, "sync", true);
        SetObject(_playbin, "audio-sink", sink);
        return true;
    }

    private static nint Make(string factory, string? name)
    {
        fixed (byte* f = Utf8(factory))
        {
            return gst_element_factory_make(f, null);
        }
    }
}
