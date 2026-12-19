// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace WpfNt.Platform.Media.MediaFoundation;

/// <summary>
/// Media through Media Foundation's Media Engine (Windows; docs/MEDIA.md): <c>IMFMediaEngine</c> in frame-server mode
/// plays the audio itself and hands each video frame to a WIC bitmap (<c>TransferVideoFrame</c>), which becomes the
/// frame WPF NT draws. The codecs are Windows'. All COM calls go through hand-written vtables on a thread of the
/// player's own (multithreaded apartment), so it is trimming- and NativeAOT-safe.
/// </summary>
public sealed class MediaFoundationMedia : IPlatformMedia
{
    /// <inheritdoc/>
    public string Name => "MediaFoundation";

    /// <inheritdoc/>
    public IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client) =>
        OperatingSystem.IsWindows()
            ? new MediaFoundationPlayer(client)
            : new UnavailableMediaPlayer(client, MediaFailure.NoBackend, "WPF NT: Media Foundation exists only on Windows.");
}

/// <summary>An <c>IMFMediaEngine</c> on a worker thread.</summary>
internal sealed unsafe partial class MediaFoundationPlayer : IPlatformMediaPlayer
{
    // Media Engine events (MF_MEDIA_ENGINE_EVENT).
    private const uint EventError = 5;
    private const uint EventLoadedMetadata = 10;
    private const uint EventLoadedData = 11;
    private const uint EventSeeked = 17;
    private const uint EventEnded = 19;
    private const uint EventDurationChange = 21;
    private const uint EventFormatChange = 1000;
    private const uint EventBufferingStarted = 1005;
    private const uint EventBufferingEnded = 1006;
    private const uint EventFirstFrameReady = 1009;

    private static readonly Guid s_clsidMediaEngineClassFactory = new("B44392DA-499B-446b-A4CB-005FEAD0E6D5");
    private static readonly Guid s_iidMediaEngineClassFactory = new("4D645ACE-26AA-4688-9BE1-DF3516990B93");
    private static readonly Guid s_iidMediaEngine = new("98a1b0bb-03eb-4935-ae7c-93c1fa0e1c93");
    private static readonly Guid s_iidMediaEngineEx = new("83015ead-b1e6-40d0-a98a-37145ffe1ad1");
    private static readonly Guid s_iidMediaEngineNotify = new("fee7c112-e776-42b5-9bbf-0048524e2bd5");
    private static readonly Guid s_iidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid s_attributeCallback = new("c60381b8-83a4-41f8-a3d0-de05076849a9");      // MF_MEDIA_ENGINE_CALLBACK
    private static readonly Guid s_attributeOutputFormat = new("5066893c-8cf9-42bc-8b8a-472212e52726");  // MF_MEDIA_ENGINE_VIDEO_OUTPUT_FORMAT
    private static readonly Guid s_clsidWicFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid s_iidWicFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid s_wicFormatBgra = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");

    private static nint s_notifyVtable;

    private readonly IPlatformMediaPlayerClient _client;
    private readonly BlockingCollection<Action> _commands = new();
    private readonly Thread _thread;
    private readonly object _lock = new();
    private GCHandle _self;

    // Engine thread only.
    private nint _engine;
    private nint _engineEx;
    private nint _notify;
    private nint _wicFactory;
    private nint _wicBitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;
    private string? _startupError;
    private int _generation;

    // Shared state.
    private volatile bool _disposed;
    private volatile bool _opened;
    private volatile bool _playing;
    private double _rate;
    private TimeSpan _position;
    private TimeSpan? _duration;
    private bool _hasVideo;
    private bool _hasAudio;
    private int _width;
    private int _height;
    private bool _buffering;
    private bool _local;
    private double _volume = 0.5;
    private double _balance;
    private VideoFrame? _frame;
    private long _sequence;

    internal MediaFoundationPlayer(IPlatformMediaPlayerClient client)
    {
        _client = client;
        _self = GCHandle.Alloc(this, GCHandleType.Weak);
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "WPF NT Media Foundation" };
        _thread.Start();
    }

    public double Rate
    {
        get => _rate;
        set
        {
            double rate = Math.Max(0, value);
            _rate = rate;
            _playing = rate > 0;
            Post(() => ApplyRate(rate));
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_lock)
            {
                return _position;
            }
        }

        set
        {
            TimeSpan position = value < TimeSpan.Zero ? TimeSpan.Zero : value;
            lock (_lock)
            {
                _position = position;
            }

            Post(() =>
            {
                if (_engine != 0)
                {
                    ((delegate* unmanaged<nint, double, int>)Slot(_engine, 17))(_engine, position.TotalSeconds); // SetCurrentTime
                }
            });
        }
    }

    public TimeSpan? Duration => _opened ? _duration : null;

    public double Volume
    {
        get => _volume;
        set
        {
            double volume = Math.Clamp(value, 0, 1);
            _volume = volume;
            Post(() =>
            {
                if (_engine != 0)
                {
                    ((delegate* unmanaged<nint, double, int>)Slot(_engine, 37))(_engine, volume); // SetVolume
                }
            });
        }
    }

    public double Balance
    {
        get => _balance;
        set
        {
            double balance = Math.Clamp(value, -1, 1);
            _balance = balance;
            Post(() =>
            {
                if (_engineEx != 0)
                {
                    ((delegate* unmanaged<nint, double, int>)Slot(_engineEx, 49))(_engineEx, balance); // IMFMediaEngineEx::SetBalance
                }
            });
        }
    }

    public bool IsScrubbingEnabled { get; set; }

    public bool HasAudio => _opened && _hasAudio;

    public bool HasVideo => _opened && _hasVideo;

    public int NaturalWidth => HasVideo ? _width : 0;

    public int NaturalHeight => HasVideo ? _height : 0;

    public bool IsBuffering => _buffering;

    public double BufferingProgress => _buffering ? 0 : 1;

    public double DownloadProgress => _local || _opened ? 1 : 0;

    public bool CanPause => true;

    public VideoFrame? CurrentFrame => Volatile.Read(ref _frame);

    public void Open(Uri source)
    {
        if (source.IsFile && !System.IO.File.Exists(source.LocalPath))
        {
            Close();
            ThreadPool.QueueUserWorkItem(_ => _client.OnFailed(MediaFailure.NotFound, $"WPF NT (Media Foundation): '{source.LocalPath}' was not found."));
            return;
        }

        _opened = false;
        _local = source.IsFile;
        Volatile.Write(ref _frame, null);
        lock (_lock)
        {
            _position = TimeSpan.Zero;
            _duration = null;
        }

        string url = source.IsFile ? source.LocalPath : source.AbsoluteUri;
        Post(() =>
        {
            _generation++;
            if (_engine == 0)
            {
                _client.OnFailed(MediaFailure.NoBackend, _startupError ?? "WPF NT: Media Foundation is not available.");
                return;
            }

            nint bstr = SysAllocString(url);
            int hr = ((delegate* unmanaged<nint, nint, int>)Slot(_engine, 6))(_engine, bstr); // SetSource
            SysFreeString(bstr);
            if (hr < 0)
            {
                _client.OnFailed(MediaFailure.UnsupportedFormat, $"WPF NT (Media Foundation): '{url}' could not be opened (0x{hr:X8}).");
            }
        });
    }

    public void Close()
    {
        _opened = false;
        _playing = false;
        Volatile.Write(ref _frame, null);
        Post(() =>
        {
            _generation++;
            if (_engine != 0)
            {
                ((delegate* unmanaged<nint, int>)Slot(_engine, 33))(_engine); // Pause
                ((delegate* unmanaged<nint, nint, int>)Slot(_engine, 6))(_engine, 0); // SetSource(NULL): unloads
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _commands.CompleteAdding();
        _thread.Join(2000);
        _self.Free();
    }

    private void Post(Action command)
    {
        if (!_commands.IsAddingCompleted)
        {
            try
            {
                _commands.Add(command);
            }
            catch (InvalidOperationException)
            {
                // Disposed meanwhile.
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Engine thread
    // -----------------------------------------------------------------------------------------------------------------

    private void ThreadMain()
    {
        CoInitializeEx(0, 0 /* COINIT_MULTITHREADED */);
        try
        {
            _startupError = CreateEngine();
            while (!_commands.IsCompleted)
            {
                if (_commands.TryTake(out Action? command, _playing && _hasVideo ? 8 : 50))
                {
                    command();
                }

                if (_engine != 0 && _opened)
                {
                    UpdatePosition();
                    if (_hasVideo)
                    {
                        long pts;
                        if (((delegate* unmanaged<nint, long*, int>)Slot(_engine, 44))(_engine, &pts) == 0) // OnVideoStreamTick: S_OK = new frame
                        {
                            TransferFrame(pts);
                        }
                    }
                }
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("WPF NT Media Foundation: " + e);
        }
        finally
        {
            if (_engine != 0)
            {
                ((delegate* unmanaged<nint, int>)Slot(_engine, 42))(_engine); // Shutdown
                Release(_engine);
            }

            Release(_engineEx);
            Release(_wicBitmap);
            Release(_wicFactory);
            Release(_notify);
            _engine = _engineEx = _wicBitmap = _wicFactory = _notify = 0;
        }
    }

    private string? CreateEngine()
    {
        int hr = MFStartup(0x00020070 /* MF_VERSION */, 0);
        if (hr < 0)
        {
            return $"WPF NT: Media Foundation is not available (MFStartup 0x{hr:X8}). On Windows Server, install the Media Foundation feature.";
        }

        Guid clsid = s_clsidMediaEngineClassFactory, iid = s_iidMediaEngineClassFactory;
        nint factory;
        hr = CoCreateInstance(&clsid, 0, 1 /* CLSCTX_INPROC_SERVER */, &iid, &factory);
        if (hr < 0)
        {
            return $"WPF NT: the Media Foundation media engine is not available (0x{hr:X8}). On Windows Server, install the Media Foundation feature; on N editions, the Media Feature Pack.";
        }

        nint attributes;
        hr = MFCreateAttributes(&attributes, 2);
        if (hr < 0)
        {
            Release(factory);
            return $"WPF NT: MFCreateAttributes failed (0x{hr:X8}).";
        }

        _notify = CreateNotify();
        Guid key = s_attributeCallback;
        ((delegate* unmanaged<nint, Guid*, nint, int>)Slot(attributes, 27))(attributes, &key, _notify); // SetUnknown
        key = s_attributeOutputFormat;
        ((delegate* unmanaged<nint, Guid*, uint, int>)Slot(attributes, 21))(attributes, &key, 87 /* DXGI_FORMAT_B8G8R8A8_UNORM */); // SetUINT32

        nint engine;
        hr = ((delegate* unmanaged<nint, uint, nint, nint*, int>)Slot(factory, 3))(factory, 0, attributes, &engine); // CreateInstance
        Release(attributes);
        Release(factory);
        if (hr < 0)
        {
            return $"WPF NT: the Media Foundation media engine could not be created (0x{hr:X8}).";
        }

        _engine = engine;
        Guid exIid = s_iidMediaEngineEx;
        nint ex;
        if (((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(engine, 0))(engine, &exIid, &ex) >= 0)
        {
            _engineEx = ex;
        }

        ((delegate* unmanaged<nint, double, int>)Slot(engine, 37))(engine, _volume); // SetVolume

        clsid = s_clsidWicFactory;
        iid = s_iidWicFactory;
        nint wic;
        if (CoCreateInstance(&clsid, 0, 1, &iid, &wic) >= 0)
        {
            _wicFactory = wic;
        }

        return null;
    }

    private void ApplyRate(double rate)
    {
        if (_engine == 0)
        {
            return;
        }

        if (rate > 0)
        {
            ((delegate* unmanaged<nint, double, int>)Slot(_engine, 24))(_engine, rate); // SetPlaybackRate
            ((delegate* unmanaged<nint, double, int>)Slot(_engine, 22))(_engine, rate); // SetDefaultPlaybackRate
            ((delegate* unmanaged<nint, int>)Slot(_engine, 32))(_engine); // Play
        }
        else
        {
            ((delegate* unmanaged<nint, int>)Slot(_engine, 33))(_engine); // Pause
        }
    }

    private void UpdatePosition()
    {
        double seconds = ((delegate* unmanaged<nint, double>)Slot(_engine, 16))(_engine); // GetCurrentTime
        if (!double.IsNaN(seconds) && seconds >= 0)
        {
            lock (_lock)
            {
                _position = TimeSpan.FromSeconds(seconds);
            }
        }
    }

    private void UpdateMetadata()
    {
        double duration = ((delegate* unmanaged<nint, double>)Slot(_engine, 19))(_engine); // GetDuration
        uint cx = 0, cy = 0;
        bool hasVideo = ((delegate* unmanaged<nint, int>)Slot(_engine, 38))(_engine) != 0; // HasVideo
        bool hasAudio = ((delegate* unmanaged<nint, int>)Slot(_engine, 39))(_engine) != 0; // HasAudio
        if (hasVideo)
        {
            ((delegate* unmanaged<nint, uint*, uint*, int>)Slot(_engine, 40))(_engine, &cx, &cy); // GetNativeVideoSize
        }

        lock (_lock)
        {
            _duration = double.IsNaN(duration) || double.IsInfinity(duration) ? null : TimeSpan.FromSeconds(duration);
            _hasVideo = hasVideo && cx > 0 && cy > 0;
            _hasAudio = hasAudio;
            _width = (int)cx;
            _height = (int)cy;
        }
    }

    /// <summary>Copies the engine's current frame into a WIC bitmap and publishes it.</summary>
    private void TransferFrame(long pts)
    {
        int width = _width, height = _height;
        if (_wicFactory == 0 || width <= 0 || height <= 0)
        {
            return;
        }

        if (_wicBitmap == 0 || _bitmapWidth != width || _bitmapHeight != height)
        {
            Release(_wicBitmap);
            _wicBitmap = 0;
            Guid format = s_wicFormatBgra;
            nint bitmap;
            if (((delegate* unmanaged<nint, uint, uint, Guid*, int, nint*, int>)Slot(_wicFactory, 17))(_wicFactory, (uint)width, (uint)height, &format, 2 /* WICBitmapCacheOnLoad */, &bitmap) < 0)
            {
                return;
            }

            (_wicBitmap, _bitmapWidth, _bitmapHeight) = (bitmap, width, height);
        }

        var target = new Rect32 { Right = width, Bottom = height };
        var border = 0xFF000000u;
        if (((delegate* unmanaged<nint, nint, nint, Rect32*, uint*, int>)Slot(_engine, 43))(_engine, _wicBitmap, 0, &target, &border) < 0) // TransferVideoFrame
        {
            return;
        }

        byte[] pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        fixed (byte* p = pixels)
        {
            var rect = new Rect32 { Right = width, Bottom = height };
            if (((delegate* unmanaged<nint, Rect32*, uint, uint, byte*, int>)Slot(_wicBitmap, 7))(_wicBitmap, &rect, (uint)(width * 4), (uint)pixels.Length, p) < 0) // CopyPixels
            {
                return;
            }

            uint* px = (uint*)p;
            for (int i = 0; i < width * height; i++)
            {
                px[i] |= 0xFF000000u;
            }
        }

        TimeSpan time = TimeSpan.FromTicks(Math.Max(0, pts));
        Volatile.Write(ref _frame, new VideoFrame(pixels, width, height, time, Interlocked.Increment(ref _sequence)));
        _client.OnNewFrame();
    }

    private void OnEngineEvent(uint ev, nuint param1, uint param2)
    {
        int generation = _generation;
        switch (ev)
        {
            case EventLoadedMetadata:
            case EventDurationChange:
            case EventFormatChange:
                UpdateMetadata();
                break;

            case EventLoadedData:
                if (!_opened)
                {
                    UpdateMetadata();
                    if (_hasVideo)
                    {
                        TransferFrame(0);
                    }

                    _opened = true;
                    ApplyRate(_rate);
                    _client.OnOpened();
                }

                break;

            case EventFirstFrameReady:
            case EventSeeked:
                UpdatePosition();
                if (_opened && _hasVideo)
                {
                    TransferFrame((long)(_position.Ticks));
                }

                break;

            case EventEnded:
                UpdatePosition();
                _client.OnEnded();
                break;

            case EventBufferingStarted:
                _buffering = true;
                _client.OnBufferingStarted();
                break;

            case EventBufferingEnded:
                _buffering = false;
                _client.OnBufferingEnded();
                break;

            case EventError:
            {
                // param1: MF_MEDIA_ENGINE_ERR (1 aborted, 2 network, 3 decode, 4 source not supported, 5 encrypted);
                // param2: the HRESULT.
                int hr = (int)param2;
                MediaFailure failure = hr is unchecked((int)0x80070002) or unchecked((int)0x80070003)
                    ? (_local ? MediaFailure.NotFound : MediaFailure.DownloadFailed)
                    : param1 switch
                    {
                        2 => _local ? MediaFailure.NotFound : MediaFailure.DownloadFailed,
                        3 or 4 => MediaFailure.UnsupportedFormat,
                        _ => MediaFailure.Other,
                    };
                string what = param1 switch
                {
                    2 => "network or file error",
                    3 => "decoding error",
                    4 => "the source or its format is not supported",
                    5 => "encrypted media",
                    _ => "error",
                };
                if (generation == _generation)
                {
                    _client.OnFailed(failure, $"WPF NT (Media Foundation): {what} (0x{hr:X8}).");
                }

                break;
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // IMFMediaEngineNotify (a COM object made by hand: vtable pointer, reference count, handle to the player)
    // -----------------------------------------------------------------------------------------------------------------

    private nint CreateNotify()
    {
        if (s_notifyVtable == 0)
        {
            nint* vtable = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
            vtable[0] = (nint)(delegate* unmanaged<nint, Guid*, nint*, int>)&NotifyQueryInterface;
            vtable[1] = (nint)(delegate* unmanaged<nint, uint>)&NotifyAddRef;
            vtable[2] = (nint)(delegate* unmanaged<nint, uint>)&NotifyRelease;
            vtable[3] = (nint)(delegate* unmanaged<nint, uint, nuint, uint, int>)&NotifyEvent;
            s_notifyVtable = (nint)vtable;
        }

        var obj = (NotifyObject*)NativeMemory.AllocZeroed((nuint)sizeof(NotifyObject));
        obj->Vtable = s_notifyVtable;
        obj->RefCount = 1;
        obj->Player = GCHandle.ToIntPtr(_self);
        return (nint)obj;
    }

    [UnmanagedCallersOnly]
    private static int NotifyQueryInterface(nint self, Guid* iid, nint* result)
    {
        if (*iid == s_iidUnknown || *iid == s_iidMediaEngineNotify)
        {
            Interlocked.Increment(ref ((NotifyObject*)self)->RefCount);
            *result = self;
            return 0;
        }

        *result = 0;
        return unchecked((int)0x80004002); // E_NOINTERFACE
    }

    [UnmanagedCallersOnly]
    private static uint NotifyAddRef(nint self) => (uint)Interlocked.Increment(ref ((NotifyObject*)self)->RefCount);

    [UnmanagedCallersOnly]
    private static uint NotifyRelease(nint self)
    {
        int count = Interlocked.Decrement(ref ((NotifyObject*)self)->RefCount);
        if (count == 0)
        {
            NativeMemory.Free((void*)self);
        }

        return (uint)Math.Max(0, count);
    }

    [UnmanagedCallersOnly]
    private static int NotifyEvent(nint self, uint ev, nuint param1, uint param2)
    {
        // Media Foundation's threads: the event is handled on the player's thread.
        try
        {
            if (GCHandle.FromIntPtr(((NotifyObject*)self)->Player).Target is MediaFoundationPlayer player && !player._disposed)
            {
                player.Post(() => player.OnEngineEvent(ev, param1, param2));
            }
        }
        catch (InvalidOperationException)
        {
            // The handle was freed (player disposed).
        }

        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyObject
    {
        public nint Vtable;
        public int RefCount;
        public nint Player;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // COM helpers and imports
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>A vtable slot of a COM object.</summary>
    private static nint Slot(nint obj, int slot) => (*(nint**)obj)[slot];

    private static void Release(nint obj)
    {
        if (obj != 0)
        {
            ((delegate* unmanaged<nint, uint>)Slot(obj, 2))(obj);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);

    [LibraryImport("oleaut32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SysAllocString(string value);

    [LibraryImport("oleaut32.dll")]
    private static partial void SysFreeString(nint value);

    [LibraryImport("mfplat.dll")]
    private static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateAttributes(nint* attributes, uint initialSize);
}
