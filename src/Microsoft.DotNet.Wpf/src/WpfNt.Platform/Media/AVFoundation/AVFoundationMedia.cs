// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace WpfNt.Platform.Media.AVFoundation;

/// <summary>
/// Media through AVFoundation (macOS, iOS, Mac Catalyst; docs/MEDIA.md): an <c>AVPlayer</c> plays the audio, an
/// <c>AVPlayerItemVideoOutput</c> hands BGRA pixel buffers to WPF NT. Everything goes through the Objective-C runtime
/// (<c>objc_msgSend</c> with exact signatures) on a thread of the player's own, so it needs no bindings and is
/// trimming- and NativeAOT-safe. The codecs are the system's.
/// </summary>
public sealed class AVFoundationMedia : IPlatformMedia
{
    /// <inheritdoc/>
    public string Name => "AVFoundation";

    /// <inheritdoc/>
    public IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client) =>
        ObjC.EnsureLoaded() is { } reason ? new UnavailableMediaPlayer(client, MediaFailure.NoBackend, reason) : new AVFoundationPlayer(client);
}

/// <summary>An <c>AVPlayer</c> with a video output, polled on a worker thread.</summary>
internal sealed unsafe class AVFoundationPlayer : IPlatformMediaPlayer
{
    private readonly IPlatformMediaPlayerClient _client;
    private readonly BlockingCollection<Action> _commands = new();
    private readonly Thread _thread;
    private readonly object _lock = new();

    // Worker thread only.
    private nint _player;
    private nint _item;
    private nint _output;
    private bool _endReported;
    private bool _needFrame;

    // Shared state.
    private volatile bool _disposed;
    private volatile bool _opened;
    private double _rate;
    private TimeSpan _position;
    private TimeSpan? _duration;
    private bool _hasVideo;
    private bool _hasAudio;
    private int _width;
    private int _height;
    private bool _local;
    private double _volume = 0.5;
    private VideoFrame? _frame;
    private long _sequence;

    internal AVFoundationPlayer(IPlatformMediaPlayerClient client)
    {
        _client = client;
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "WPF NT AVFoundation" };
        _thread.Start();
    }

    public double Rate
    {
        get => _rate;
        set
        {
            double rate = Math.Max(0, value);
            _rate = rate;
            Post(() =>
            {
                _endReported = false;
                ApplyRate();
            });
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
                if (_player != 0)
                {
                    ObjC.CMTime time = ObjC.CMTimeMakeWithSeconds(position.TotalSeconds, 600);
                    ObjC.CMTime zero = default;
                    zero.Timescale = 1;
                    zero.Flags = 1;
                    ObjC.MsgSend(_player, ObjC.Sel("seekToTime:toleranceBefore:toleranceAfter:"), time, zero, zero);
                    _endReported = false;
                    _needFrame = true;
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
            float volume = (float)Math.Clamp(value, 0, 1);
            _volume = volume;
            Post(() =>
            {
                if (_player != 0)
                {
                    ObjC.MsgSendFloat(_player, ObjC.Sel("setVolume:"), volume);
                }
            });
        }
    }

    /// <summary>Gets or sets the balance (AVPlayer has no balance: kept, not applied).</summary>
    public double Balance { get; set; }

    public bool IsScrubbingEnabled { get; set; }

    public bool HasAudio => _opened && _hasAudio;

    public bool HasVideo => _opened && _hasVideo;

    public int NaturalWidth => HasVideo ? _width : 0;

    public int NaturalHeight => HasVideo ? _height : 0;

    public bool IsBuffering => false;

    public double BufferingProgress => 1;

    public double DownloadProgress => _local || _opened ? 1 : 0;

    public bool CanPause => true;

    public VideoFrame? CurrentFrame => Volatile.Read(ref _frame);

    public void Open(Uri source)
    {
        if (source.IsFile && !System.IO.File.Exists(source.LocalPath))
        {
            Close();
            ThreadPool.QueueUserWorkItem(_ => _client.OnFailed(MediaFailure.NotFound, $"WPF NT (AVFoundation): '{source.LocalPath}' was not found."));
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

        Post(() =>
        {
            Unload();
            nint url = source.IsFile
                ? ObjC.MsgSend(ObjC.Class("NSURL"), ObjC.Sel("fileURLWithPath:"), ObjC.String(source.LocalPath))
                : ObjC.MsgSend(ObjC.Class("NSURL"), ObjC.Sel("URLWithString:"), ObjC.String(source.AbsoluteUri));
            _item = ObjC.Retain(ObjC.MsgSend(ObjC.Class("AVPlayerItem"), ObjC.Sel("playerItemWithURL:"), url));

            // BGRA pixel buffers.
            nint format = ObjC.MsgSendInt(ObjC.Class("NSNumber"), ObjC.Sel("numberWithInt:"), 0x42475241 /* 'BGRA' */);
            nint attributes = ObjC.MsgSend(ObjC.Class("NSDictionary"), ObjC.Sel("dictionaryWithObject:forKey:"), format, ObjC.PixelFormatTypeKey);
            _output = ObjC.MsgSend(ObjC.MsgSend(ObjC.Class("AVPlayerItemVideoOutput"), ObjC.Sel("alloc")), ObjC.Sel("initWithPixelBufferAttributes:"), attributes);
            ObjC.MsgSend(_item, ObjC.Sel("addOutput:"), _output);

            _player = ObjC.MsgSend(ObjC.MsgSend(ObjC.Class("AVPlayer"), ObjC.Sel("alloc")), ObjC.Sel("initWithPlayerItem:"), _item);
            ObjC.MsgSendFloat(_player, ObjC.Sel("setVolume:"), (float)_volume);
            _endReported = false;
            _needFrame = true;
        });
    }

    public void Close()
    {
        _opened = false;
        Volatile.Write(ref _frame, null);
        Post(Unload);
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
    }

    private void Post(Action command)
    {
        try
        {
            _commands.Add(command);
        }
        catch (InvalidOperationException)
        {
            // Disposed.
        }
    }

    private void Unload()
    {
        if (_player != 0)
        {
            ObjC.MsgSendFloat(_player, ObjC.Sel("setRate:"), 0);
            ObjC.Release(_player);
        }

        ObjC.Release(_output);
        ObjC.Release(_item);
        _player = _item = _output = 0;
    }

    private void ApplyRate()
    {
        if (_player != 0 && _opened)
        {
            ObjC.MsgSendFloat(_player, ObjC.Sel("setRate:"), (float)_rate);
        }
    }

    private void ThreadMain()
    {
        try
        {
            while (!_commands.IsCompleted)
            {
                nint pool = ObjC.objc_autoreleasePoolPush();
                try
                {
                    if (_commands.TryTake(out Action? command, _rate > 0 || !_opened ? 10 : 40))
                    {
                        command();
                    }

                    if (_item != 0)
                    {
                        Poll();
                    }
                }
                finally
                {
                    ObjC.objc_autoreleasePoolPop(pool);
                }
            }
        }
        catch (Exception e)
        {
            // The player cannot go on (a missing symbol or selector): MediaFailed says why.
            System.Diagnostics.Trace.WriteLine("WPF NT AVFoundation: " + e);
            _client.OnFailed(MediaFailure.Other, $"WPF NT (AVFoundation): {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            Unload();
        }
    }

    private void Poll()
    {
        long status = ObjC.MsgSend(_item, ObjC.Sel("status")); // AVPlayerItemStatus: 0 unknown, 1 ready, 2 failed
        if (status == 2)
        {
            nint error = ObjC.MsgSend(_item, ObjC.Sel("error"));
            long code = error == 0 ? 0 : ObjC.MsgSend(error, ObjC.Sel("code"));
            string message = error == 0 ? "unknown error" : ObjC.ToManagedString(ObjC.MsgSend(error, ObjC.Sel("localizedDescription")));
            MediaFailure failure = code switch
            {
                -1100 or 260 or 4 => _local ? MediaFailure.NotFound : MediaFailure.DownloadFailed, // file not found (NSURL / Cocoa)
                -11828 or -11829 or -11833 or -11821 => MediaFailure.UnsupportedFormat, // AVError: cannot open, unsupported
                _ when !_local && code <= -1000 && code > -1200 => MediaFailure.DownloadFailed, // NSURLError
                _ => MediaFailure.Other,
            };
            Unload();
            _client.OnFailed(failure, $"WPF NT (AVFoundation): {message} ({code}).");
            return;
        }

        if (status != 1)
        {
            return;
        }

        ObjC.CMTime now = ObjC.MsgSendTime(_item, ObjC.Sel("currentTime"));
        double seconds = ObjC.CMTimeGetSeconds(now);
        if (!double.IsNaN(seconds))
        {
            lock (_lock)
            {
                _position = TimeSpan.FromSeconds(Math.Max(0, seconds));
            }
        }

        if (!_opened)
        {
            double duration = ObjC.CMTimeGetSeconds(ObjC.MsgSendTime(_item, ObjC.Sel("duration")));
            nint asset = ObjC.MsgSend(_item, ObjC.Sel("asset"));
            bool hasVideo = ObjC.MsgSend(ObjC.MsgSend(asset, ObjC.Sel("tracksWithMediaType:"), ObjC.MediaTypeVideo), ObjC.Sel("count")) > 0;
            bool hasAudio = ObjC.MsgSend(ObjC.MsgSend(asset, ObjC.Sel("tracksWithMediaType:"), ObjC.MediaTypeAudio), ObjC.Sel("count")) > 0;
            ObjC.CGSize size = ObjC.MsgSendSize(_item, ObjC.Sel("presentationSize"));
            lock (_lock)
            {
                _duration = double.IsNaN(duration) || double.IsInfinity(duration) ? null : TimeSpan.FromSeconds(duration);
                _hasVideo = hasVideo && size.Width > 0;
                _hasAudio = hasAudio;
                _width = (int)Math.Round(size.Width);
                _height = (int)Math.Round(size.Height);
            }

            if (_hasVideo)
            {
                CopyFrame(now, force: true);
            }

            _opened = true;
            ApplyRate();
            _client.OnOpened();
            return;
        }

        if (_hasVideo)
        {
            CopyFrame(now, force: _needFrame);
        }

        // AVPlayer pauses at the end of the item (rate 0).
        if (!_endReported && _rate > 0 && _duration is { } d && seconds >= d.TotalSeconds - 0.02 && ObjC.MsgSendFloatResult(_player, ObjC.Sel("rate")) == 0)
        {
            _endReported = true;
            _client.OnEnded();
        }
    }

    private void CopyFrame(ObjC.CMTime time, bool force)
    {
        if (_output == 0 || (!force && !ObjC.MsgSendBoolTime(_output, ObjC.Sel("hasNewPixelBufferForItemTime:"), time)))
        {
            return;
        }

        nint buffer = ObjC.MsgSendCopyBuffer(_output, ObjC.Sel("copyPixelBufferForItemTime:itemTimeForDisplay:"), time, null);
        if (buffer == 0)
        {
            return;
        }

        _needFrame = false;
        try
        {
            ObjC.CVPixelBufferLockBaseAddress(buffer, 1);
            try
            {
                int width = (int)ObjC.CVPixelBufferGetWidth(buffer);
                int height = (int)ObjC.CVPixelBufferGetHeight(buffer);
                int stride = (int)ObjC.CVPixelBufferGetBytesPerRow(buffer);
                byte* data = (byte*)ObjC.CVPixelBufferGetBaseAddress(buffer);
                if (width <= 0 || height <= 0 || data == null)
                {
                    return;
                }

                byte[] pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
                fixed (byte* target = pixels)
                {
                    for (int y = 0; y < height; y++)
                    {
                        uint* src = (uint*)(data + ((long)y * stride));
                        uint* dst = (uint*)(target + ((long)y * width * 4));
                        for (int x = 0; x < width; x++)
                        {
                            dst[x] = src[x] | 0xFF000000u;
                        }
                    }
                }

                Volatile.Write(ref _frame, new VideoFrame(pixels, width, height, TimeSpan.FromSeconds(Math.Max(0, ObjC.CMTimeGetSeconds(time))), Interlocked.Increment(ref _sequence)));
            }
            finally
            {
                ObjC.CVPixelBufferUnlockBaseAddress(buffer, 1);
            }
        }
        finally
        {
            ObjC.CFRelease(buffer);
        }

        _client.OnNewFrame();
    }
}

/// <summary>The Objective-C runtime, AVFoundation, CoreMedia and CoreVideo functions the backend calls.</summary>
#pragma warning disable IDE1006 // the native functions keep their C names
internal static unsafe class ObjC
{
    private static readonly object s_lock = new();
    private static bool s_loaded;
    private static string? s_error;
    private static nint s_msgSend;
    private static nint s_msgSendStret;

    internal static delegate* unmanaged<byte*, nint> objc_getClass;
    internal static delegate* unmanaged<byte*, nint> sel_registerName;
    internal static delegate* unmanaged<nint> objc_autoreleasePoolPush;
    internal static delegate* unmanaged<nint, void> objc_autoreleasePoolPop;
    internal static delegate* unmanaged<nint, nint> objc_retain;
    internal static delegate* unmanaged<nint, void> objc_release;
    internal static delegate* unmanaged<CMTime, double> CMTimeGetSeconds;
    internal static delegate* unmanaged<double, int, CMTime> CMTimeMakeWithSeconds;
    internal static delegate* unmanaged<nint, ulong, int> CVPixelBufferLockBaseAddress;
    internal static delegate* unmanaged<nint, ulong, int> CVPixelBufferUnlockBaseAddress;
    internal static delegate* unmanaged<nint, nint> CVPixelBufferGetBaseAddress;
    internal static delegate* unmanaged<nint, nuint> CVPixelBufferGetBytesPerRow;
    internal static delegate* unmanaged<nint, nuint> CVPixelBufferGetWidth;
    internal static delegate* unmanaged<nint, nuint> CVPixelBufferGetHeight;
    internal static delegate* unmanaged<nint, void> CFRelease;

    internal static nint PixelFormatTypeKey;
    internal static nint MediaTypeVideo;
    internal static nint MediaTypeAudio;

    internal static string? EnsureLoaded()
    {
        lock (s_lock)
        {
            if (!s_loaded)
            {
                s_loaded = true;
                s_error = Load();
            }

            return s_error;
        }
    }

    private static string? Load()
    {
        if (!(OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsTvOS()))
        {
            return "WPF NT: AVFoundation exists only on Apple platforms.";
        }

        if (!NativeLibrary.TryLoad("/usr/lib/libobjc.A.dylib", out nint objc)
            || !NativeLibrary.TryLoad("/System/Library/Frameworks/AVFoundation.framework/AVFoundation", out nint avf)
            || !NativeLibrary.TryLoad("/System/Library/Frameworks/CoreMedia.framework/CoreMedia", out nint coreMedia)
            || !NativeLibrary.TryLoad("/System/Library/Frameworks/CoreVideo.framework/CoreVideo", out nint coreVideo)
            || !NativeLibrary.TryLoad("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", out nint coreFoundation))
        {
            return "WPF NT: AVFoundation could not be loaded.";
        }

        NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _);
        try
        {
            s_msgSend = Get(objc, "objc_msgSend");
            s_msgSendStret = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? Get(objc, "objc_msgSend_stret") : s_msgSend;
            objc_getClass = (delegate* unmanaged<byte*, nint>)Get(objc, "objc_getClass");
            sel_registerName = (delegate* unmanaged<byte*, nint>)Get(objc, "sel_registerName");
            objc_autoreleasePoolPush = (delegate* unmanaged<nint>)Get(objc, "objc_autoreleasePoolPush");
            objc_autoreleasePoolPop = (delegate* unmanaged<nint, void>)Get(objc, "objc_autoreleasePoolPop");
            objc_retain = (delegate* unmanaged<nint, nint>)Get(objc, "objc_retain");
            objc_release = (delegate* unmanaged<nint, void>)Get(objc, "objc_release");
            CMTimeGetSeconds = (delegate* unmanaged<CMTime, double>)Get(coreMedia, "CMTimeGetSeconds");
            CMTimeMakeWithSeconds = (delegate* unmanaged<double, int, CMTime>)Get(coreMedia, "CMTimeMakeWithSeconds");
            CVPixelBufferLockBaseAddress = (delegate* unmanaged<nint, ulong, int>)Get(coreVideo, "CVPixelBufferLockBaseAddress");
            CVPixelBufferUnlockBaseAddress = (delegate* unmanaged<nint, ulong, int>)Get(coreVideo, "CVPixelBufferUnlockBaseAddress");
            CVPixelBufferGetBaseAddress = (delegate* unmanaged<nint, nint>)Get(coreVideo, "CVPixelBufferGetBaseAddress");
            CVPixelBufferGetBytesPerRow = (delegate* unmanaged<nint, nuint>)Get(coreVideo, "CVPixelBufferGetBytesPerRow");
            CVPixelBufferGetWidth = (delegate* unmanaged<nint, nuint>)Get(coreVideo, "CVPixelBufferGetWidth");
            CVPixelBufferGetHeight = (delegate* unmanaged<nint, nuint>)Get(coreVideo, "CVPixelBufferGetHeight");
            CFRelease = (delegate* unmanaged<nint, void>)Get(coreFoundation, "CFRelease");

            // Global constants are pointers to the objects.
            PixelFormatTypeKey = *(nint*)Get(coreVideo, "kCVPixelBufferPixelFormatTypeKey");
            MediaTypeVideo = *(nint*)Get(avf, "AVMediaTypeVideo");
            MediaTypeAudio = *(nint*)Get(avf, "AVMediaTypeAudio");
        }
        catch (EntryPointNotFoundException e)
        {
            return "WPF NT: AVFoundation is missing " + e.Message + ".";
        }

        return Class("AVPlayer") == 0 ? "WPF NT: AVFoundation's AVPlayer class was not found." : null;
    }

    private static nint Get(nint library, string name) =>
        NativeLibrary.TryGetExport(library, name, out nint address) ? address : throw new EntryPointNotFoundException(name);

    internal static nint Class(string name)
    {
        fixed (byte* n = Utf8(name))
        {
            return objc_getClass(n);
        }
    }

    internal static nint Sel(string name)
    {
        fixed (byte* n = Utf8(name))
        {
            return sel_registerName(n);
        }
    }

    internal static nint Retain(nint obj) => obj == 0 ? 0 : objc_retain(obj);

    internal static void Release(nint obj)
    {
        if (obj != 0)
        {
            objc_release(obj);
        }
    }

    /// <summary>An autoreleased <c>NSString</c>.</summary>
    internal static nint String(string value)
    {
        fixed (byte* s = Utf8(value))
        {
            return ((delegate* unmanaged<nint, nint, byte*, nint>)s_msgSend)(Class("NSString"), Sel("stringWithUTF8String:"), s);
        }
    }

    internal static string ToManagedString(nint nsString) =>
        nsString == 0 ? string.Empty : Marshal.PtrToStringUTF8(MsgSend(nsString, Sel("UTF8String"))) ?? string.Empty;

    internal static nint MsgSend(nint obj, nint sel) => ((delegate* unmanaged<nint, nint, nint>)s_msgSend)(obj, sel);

    internal static nint MsgSend(nint obj, nint sel, nint a) => ((delegate* unmanaged<nint, nint, nint, nint>)s_msgSend)(obj, sel, a);

    internal static nint MsgSend(nint obj, nint sel, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, nint>)s_msgSend)(obj, sel, a, b);

    internal static nint MsgSend(nint obj, nint sel, CMTime a, CMTime b, CMTime c) => ((delegate* unmanaged<nint, nint, CMTime, CMTime, CMTime, nint>)s_msgSend)(obj, sel, a, b, c);

    internal static nint MsgSendInt(nint obj, nint sel, int a) => ((delegate* unmanaged<nint, nint, int, nint>)s_msgSend)(obj, sel, a);

    internal static void MsgSendFloat(nint obj, nint sel, float a) => ((delegate* unmanaged<nint, nint, float, void>)s_msgSend)(obj, sel, a);

    internal static float MsgSendFloatResult(nint obj, nint sel) => ((delegate* unmanaged<nint, nint, float>)s_msgSend)(obj, sel);

    internal static CMTime MsgSendTime(nint obj, nint sel) => ((delegate* unmanaged<nint, nint, CMTime>)s_msgSendStret)(obj, sel);

    internal static CGSize MsgSendSize(nint obj, nint sel) => ((delegate* unmanaged<nint, nint, CGSize>)s_msgSend)(obj, sel);

    internal static bool MsgSendBoolTime(nint obj, nint sel, CMTime a) => ((delegate* unmanaged<nint, nint, CMTime, byte>)s_msgSend)(obj, sel, a) != 0;

    internal static nint MsgSendCopyBuffer(nint obj, nint sel, CMTime a, CMTime* display) => ((delegate* unmanaged<nint, nint, CMTime, CMTime*, nint>)s_msgSend)(obj, sel, a, display);

    private static byte[] Utf8(string value)
    {
        byte[] bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(value) + 1];
        System.Text.Encoding.UTF8.GetBytes(value, 0, value.Length, bytes, 0);
        return bytes;
    }

    /// <summary>CoreMedia's <c>CMTime</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CMTime
    {
        public long Value;
        public int Timescale;
        public uint Flags;
        public long Epoch;
    }

    /// <summary>CoreGraphics' <c>CGSize</c> (64-bit).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CGSize
    {
        public double Width;
        public double Height;
    }
}
