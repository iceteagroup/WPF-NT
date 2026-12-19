// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;
using global::Android.Content;
using global::Android.Media;
using global::Android.OS;
using WpfNt.Platform.Media;

namespace WpfNt.Platform.Android;

/// <summary>
/// Media on Android (docs/MEDIA.md): <c>android.media.MediaPlayer</c> plays the audio and decodes the video into a
/// <c>SurfaceTexture</c>, which OpenGL ES draws into an offscreen surface and reads back as RGBA
/// (<see cref="SurfaceTextureFrames"/>; the GPU converts whatever the decoder produces). Where OpenGL ES is not
/// available, an <c>ImageReader</c> surface (YUV 4:2:0 frames, converted to BGRA) is used instead; decoders that only
/// produce frames for the GPU (the emulator's) give no frames there. The codecs are the device's. The player's
/// callbacks run on a thread of their own (a <c>HandlerThread</c>), which also owns the OpenGL ES context; an error
/// in a callback is logged and reported as a media failure instead of ending the process.
/// </summary>
public sealed class AndroidMedia : IPlatformMedia
{
    private readonly Context _context;

    /// <summary>Initializes a new instance of the <see cref="AndroidMedia"/> class.</summary>
    public AndroidMedia(Context context) => _context = context;

    /// <inheritdoc/>
    public string Name => "Android";

    /// <inheritdoc/>
    public IPlatformMediaPlayer CreatePlayer(IPlatformMediaPlayerClient client) => new AndroidMediaPlayer(_context, client);
}

/// <summary>An <c>android.media.MediaPlayer</c> with an <c>ImageReader</c> for the frames.</summary>
internal sealed class AndroidMediaPlayer : Java.Lang.Object, IPlatformMediaPlayer,
    MediaPlayer.IOnPreparedListener, MediaPlayer.IOnCompletionListener, MediaPlayer.IOnErrorListener,
    MediaPlayer.IOnInfoListener, MediaPlayer.IOnBufferingUpdateListener, MediaPlayer.IOnSeekCompleteListener,
    ImageReader.IOnImageAvailableListener
{
    private const int MediaInfoBufferingStart = 701;
    private const int MediaInfoBufferingEnd = 702;

    private readonly Context _context;
    private readonly IPlatformMediaPlayerClient _client;
    private readonly HandlerThread _thread;
    private readonly Handler _handler;
    private readonly object _lock = new();
    private MediaPlayer? _player;
    private ImageReader? _reader;
    private SurfaceTextureFrames? _textureFrames;
    private bool _opened;
    private bool _local;
    private double _rate;
    private TimeSpan _pendingSeek;
    private TimeSpan? _duration;
    private bool _hasVideo;
    private bool _hasAudio;
    private int _width;
    private int _height;
    private bool _buffering;
    private int _bufferingPercent;
    private double _volume = 0.5;
    private double _balance;
    private VideoFrame? _frame;
    private long _sequence;
    private bool _disposed;

    internal AndroidMediaPlayer(Context context, IPlatformMediaPlayerClient client)
    {
        _context = context;
        _client = client;
        _thread = new HandlerThread("WPF NT media");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
    }

    public double Rate
    {
        get => _rate;
        set
        {
            _rate = Math.Max(0, value);
            Run(ApplyRate);
        }
    }

    public TimeSpan Position
    {
        get
        {
            lock (_lock)
            {
                if (_player is not null && _opened)
                {
                    try
                    {
                        return TimeSpan.FromMilliseconds(_player.CurrentPosition);
                    }
                    catch (Java.Lang.IllegalStateException)
                    {
                    }
                }

                return _pendingSeek;
            }
        }

        set
        {
            TimeSpan position = value < TimeSpan.Zero ? TimeSpan.Zero : value;
            lock (_lock)
            {
                _pendingSeek = position;
            }

            Run(() =>
            {
                if (_player is not null && _opened)
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                    {
                        _player.SeekTo((long)position.TotalMilliseconds, MediaPlayerSeekMode.Closest);
                    }
                    else
                    {
                        _player.SeekTo((int)position.TotalMilliseconds);
                    }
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
            _volume = Math.Clamp(value, 0, 1);
            Run(ApplyVolume);
        }
    }

    public double Balance
    {
        get => _balance;
        set
        {
            _balance = Math.Clamp(value, -1, 1);
            Run(ApplyVolume);
        }
    }

    public bool IsScrubbingEnabled { get; set; }

    public bool HasAudio => _opened && _hasAudio;

    public bool HasVideo => _opened && _hasVideo;

    public int NaturalWidth => HasVideo ? _width : 0;

    public int NaturalHeight => HasVideo ? _height : 0;

    public bool IsBuffering => _buffering;

    public double BufferingProgress => _buffering ? _bufferingPercent / 100.0 : 1;

    public double DownloadProgress => _local ? 1 : _bufferingPercent / 100.0;

    public bool CanPause => true;

    public VideoFrame? CurrentFrame => Volatile.Read(ref _frame);

    public void Open(Uri source)
    {
        _opened = false;
        _local = source.IsFile;
        Volatile.Write(ref _frame, null);
        lock (_lock)
        {
            _pendingSeek = TimeSpan.Zero;
        }

        Run(() =>
        {
            Unload();
            var player = new MediaPlayer();
            player.SetOnPreparedListener(this);
            player.SetOnCompletionListener(this);
            player.SetOnErrorListener(this);
            player.SetOnInfoListener(this);
            player.SetOnBufferingUpdateListener(this);
            player.SetOnSeekCompleteListener(this);
            try
            {
                if (source.IsFile)
                {
                    player.SetDataSource(source.LocalPath);
                }
                else
                {
                    player.SetDataSource(_context, global::Android.Net.Uri.Parse(source.AbsoluteUri)!);
                }

                _player = player;
                player.PrepareAsync();
            }
            catch (Exception e) when (e is Java.IO.IOException or Java.Lang.IllegalArgumentException or Java.Lang.SecurityException or Java.Lang.IllegalStateException)
            {
                player.Release();
                bool notFound = e is Java.IO.FileNotFoundException || (source.IsFile && !System.IO.File.Exists(source.LocalPath));
                _client.OnFailed(notFound ? MediaFailure.NotFound : MediaFailure.UnsupportedFormat, "WPF NT (Android media): " + e.Message);
            }
        });
    }

    public void Close()
    {
        _opened = false;
        Volatile.Write(ref _frame, null);
        Run(Unload);
    }

    void IDisposable.Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Run(() =>
        {
            Unload();
            _thread.QuitSafely();
        });
    }

    private void Run(Action action) => _handler.Post(action);

    private void Unload()
    {
        _opened = false;
        _player?.Release();
        _player = null;
        _reader?.Close();
        _reader = null;
        _textureFrames?.Dispose();
        _textureFrames = null;
    }

    private void ApplyRate()
    {
        if (_player is null || !_opened)
        {
            return;
        }

        if (_rate > 0)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.M && Math.Abs(_rate - 1) > 1e-6)
            {
                // A speed above zero also starts playback.
                _player.PlaybackParams = _player.PlaybackParams.SetSpeed((float)_rate);
            }

            _player.Start();
        }
        else if (_player.IsPlaying)
        {
            _player.Pause();
        }
    }

    private void ApplyVolume()
    {
        // The balance as left and right volumes.
        float left = (float)(_volume * Math.Min(1, 1 - _balance));
        float right = (float)(_volume * Math.Min(1, 1 + _balance));
        _player?.SetVolume(left, right);
    }

    // A callback's error ends the process when it reaches Java: it is logged and the media fails instead.
    private void Guard(MediaPlayer? mp, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            global::Android.Util.Log.Error("WpfNt", $"media: {e}");
            if (mp is not null && mp == _player)
            {
                Unload();
                _client.OnFailed(MediaFailure.Other, "WPF NT (Android media): " + e.Message);
            }
        }
    }

    void MediaPlayer.IOnPreparedListener.OnPrepared(MediaPlayer? mp) => Guard(mp, () => OnPrepared(mp));

    private void OnPrepared(MediaPlayer? mp)
    {
        if (mp is null || mp != _player)
        {
            return;
        }

        bool hasVideo = false, hasAudio = false;
        foreach (MediaPlayer.TrackInfo? track in mp.GetTrackInfo() ?? [])
        {
            hasVideo |= track?.TrackType == MediaTrackType.Video;
            hasAudio |= track?.TrackType == MediaTrackType.Audio;
        }

        _width = mp.VideoWidth;
        _height = mp.VideoHeight;
        _hasVideo = hasVideo && _width > 0 && _height > 0;
        _hasAudio = hasAudio;
        int duration = mp.Duration;
        _duration = duration > 0 ? TimeSpan.FromMilliseconds(duration) : null;
        if (_hasVideo)
        {
            // OpenGL ES reads back any decoder's frames; the YUV image reader is the fallback.
            _textureFrames = SurfaceTextureFrames.TryCreate(_width, _height, _handler, OnTextureFrame);
            if (_textureFrames is not null)
            {
                mp.SetSurface(_textureFrames.Surface);
            }
            else
            {
                _reader = ImageReader.NewInstance(_width, _height, global::Android.Graphics.ImageFormatType.Yuv420888, 3);
                _reader.SetOnImageAvailableListener(this, _handler);
                mp.SetSurface(_reader.Surface);
            }
        }

        ApplyVolume();
        _opened = true;
        TimeSpan seek;
        lock (_lock)
        {
            seek = _pendingSeek;
        }

        // The first frame: a seek decodes it without playing.
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            mp.SeekTo((long)seek.TotalMilliseconds, MediaPlayerSeekMode.Closest);
        }
        else
        {
            mp.SeekTo((int)seek.TotalMilliseconds);
        }

        ApplyRate();
        _client.OnOpened();
    }

    void MediaPlayer.IOnCompletionListener.OnCompletion(MediaPlayer? mp) => Guard(mp, () =>
    {
        if (mp == _player)
        {
            _client.OnEnded();
        }
    });

    bool MediaPlayer.IOnErrorListener.OnError(MediaPlayer? mp, MediaError what, int extra)
    {
        if (mp != _player)
        {
            return true;
        }

        // extra: MEDIA_ERROR_IO (-1004), MALFORMED (-1007), UNSUPPORTED (-1010), TIMED_OUT (-110)
        MediaFailure failure = extra switch
        {
            -1004 => _local ? MediaFailure.NotFound : MediaFailure.DownloadFailed,
            -1007 or -1010 => MediaFailure.UnsupportedFormat,
            -110 => MediaFailure.DownloadFailed,
            _ => MediaFailure.Other,
        };
        Unload();
        _client.OnFailed(failure, $"WPF NT (Android media): error {(int)what}, {extra}.");
        return true;
    }

    bool MediaPlayer.IOnInfoListener.OnInfo(MediaPlayer? mp, MediaInfo what, int extra)
    {
        if ((int)what == MediaInfoBufferingStart && !_buffering)
        {
            _buffering = true;
            _client.OnBufferingStarted();
        }
        else if ((int)what == MediaInfoBufferingEnd && _buffering)
        {
            _buffering = false;
            _client.OnBufferingEnded();
        }

        return true;
    }

    void MediaPlayer.IOnBufferingUpdateListener.OnBufferingUpdate(MediaPlayer? mp, int percent) => _bufferingPercent = percent;

    void MediaPlayer.IOnSeekCompleteListener.OnSeekComplete(MediaPlayer? mp)
    {
    }

    // A frame read back by OpenGL ES (media thread).
    private void OnTextureFrame(byte[] pixels, int width, int height, long timestampNanoseconds)
    {
        Volatile.Write(ref _frame, new VideoFrame(pixels, width, height, TimeSpan.FromTicks(timestampNanoseconds / 100), Interlocked.Increment(ref _sequence)));
        _client.OnNewFrame();
    }

    void ImageReader.IOnImageAvailableListener.OnImageAvailable(ImageReader? reader)
    {
        global::Android.Media.Image? image;
        try
        {
            image = reader?.AcquireLatestImage();
        }
        catch (Java.Lang.UnsupportedOperationException e)
        {
            // The decoder's buffers are not YUV 4:2:0 for the CPU (a format only the GPU reads): no frames, the media
            // still plays (its audio, its end).
            global::Android.Util.Log.Warn("WpfNt", $"media: the decoder's frames cannot be read as YUV: {e.Message}");
            reader?.SetOnImageAvailableListener(null, null);
            return;
        }
        catch (Java.Lang.IllegalStateException)
        {
            return;
        }

        try
        {
            OnImage(image);
        }
        catch (Exception e)
        {
            global::Android.Util.Log.Error("WpfNt", $"media: {e}");
        }
        finally
        {
            image?.Close();
        }
    }

    private void OnImage(global::Android.Media.Image? image)
    {
        if (image is null)
        {
            return;
        }

        int width = image.Width, height = image.Height;
        global::Android.Media.Image.Plane[]? planes = image.GetPlanes();
        if (planes is null || planes.Length < 3 || width <= 0 || height <= 0)
        {
            return;
        }

        byte[] pixels = YuvToBgra(planes, width, height);
        Volatile.Write(ref _frame, new VideoFrame(pixels, width, height, TimeSpan.FromTicks(image.Timestamp / 100), Interlocked.Increment(ref _sequence)));
        _client.OnNewFrame();
    }

    /// <summary>YUV 4:2:0 (any plane layout) to BGRA, BT.601 limited range.</summary>
    private static unsafe byte[] YuvToBgra(global::Android.Media.Image.Plane[] planes, int width, int height)
    {
        byte* y = (byte*)planes[0].Buffer!.GetDirectBufferAddress();
        byte* u = (byte*)planes[1].Buffer!.GetDirectBufferAddress();
        byte* v = (byte*)planes[2].Buffer!.GetDirectBufferAddress();
        int yStride = planes[0].RowStride, uvStride = planes[1].RowStride, uvPixel = planes[1].PixelStride;
        byte[] pixels = new byte[width * height * 4];
        fixed (byte* target = pixels)
        {
            for (int row = 0; row < height; row++)
            {
                byte* yRow = y + (row * yStride);
                byte* uRow = u + ((row / 2) * uvStride);
                byte* vRow = v + ((row / 2) * uvStride);
                uint* dst = (uint*)(target + (row * width * 4));
                for (int x = 0; x < width; x++)
                {
                    int c = yRow[x] - 16, d = uRow[(x / 2) * uvPixel] - 128, e = vRow[(x / 2) * uvPixel] - 128;
                    int r = Clamp(((298 * c) + (409 * e) + 128) >> 8);
                    int g = Clamp(((298 * c) - (100 * d) - (208 * e) + 128) >> 8);
                    int b = Clamp(((298 * c) + (516 * d) + 128) >> 8);
                    dst[x] = 0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b;
                }
            }
        }

        return pixels;
    }

    private static int Clamp(int value) => value < 0 ? 0 : value > 255 ? 255 : value;
}
