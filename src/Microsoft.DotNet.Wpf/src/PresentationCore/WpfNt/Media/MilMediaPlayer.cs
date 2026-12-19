// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media;
using MS.Internal.WpfNt.Interop;
using WpfNt.Platform.Media;

namespace MS.Internal.WpfNt.Media
{
    /// <summary>
    /// milcore's media player (<c>CMILAV</c>, the object behind <c>SafeMediaHandle</c>): the <c>MILMedia*</c> calls of
    /// <c>MediaPlayerState</c> go to a player of the platform's media backend (<see cref="PlatformMedia"/>), its
    /// notifications go back through the event proxy as milcore's <c>AVEvent</c> packets, and its frames go to the
    /// composition (<see cref="Composition.Resources.MediaPlayerResource"/>).
    /// </summary>
    internal sealed class MilMediaPlayer : NativeObject, IPlatformMediaPlayerClient
    {
        // Media Player's error codes, which PresentationCore turns into exceptions (HRESULT.ConvertHRToException).
        private const int NotFoundError = unchecked((int)0xC00D1197);         // NS_E_WMP_CANNOT_FIND_FILE
        private const int UnsupportedFormatError = unchecked((int)0xC00D1199); // NS_E_WMP_UNSUPPORTED_FORMAT
        private const int DownloadFailedError = unchecked((int)0xC00D0FEA);    // NS_E_WMP_URLDOWNLOADFAILED
        private const int NoBackendError = unchecked((int)0x80004001);         // E_NOTIMPL

        private readonly object _lock = new();
        private readonly List<Action> _frameListeners = new();
        private MediaEventProxy _proxy;
        private IPlatformMediaPlayer _player;
        private double _volume = 0.5;
        private double _balance;
        private double _rate;
        private bool _scrubbing;
        private bool _needUIFrame;
        private bool _shutdown;
        private bool _opened;
        private bool _ended;
        private bool _keepsDisplayAwake;
        private TimeSpan _pendingPosition;

        internal MilMediaPlayer(MediaEventProxy proxy)
        {
            _proxy = proxy;
            proxy?.AddRef();
        }

        /// <summary>Gets the current video frame, or null. Any thread.</summary>
        internal VideoFrame CurrentFrame => _player?.CurrentFrame;

        internal TimeSpan Position => _player?.Position ?? _pendingPosition;

        internal TimeSpan Length => _player?.Duration ?? TimeSpan.Zero;

        internal bool IsBuffering => _player?.IsBuffering ?? false;

        internal bool CanPause => _player?.CanPause ?? true;

        internal double DownloadProgress => _player?.DownloadProgress ?? 0;

        internal double BufferingProgress => _player?.BufferingProgress ?? 0;

        internal bool HasVideo => _player?.HasVideo ?? false;

        internal bool HasAudio => _player?.HasAudio ?? false;

        internal int NaturalWidth => _player?.NaturalWidth ?? 0;

        internal int NaturalHeight => _player?.NaturalHeight ?? 0;

        /// <summary>Registers a callback for new frames (composition thread resources). Any thread.</summary>
        internal void AddFrameListener(Action listener)
        {
            lock (_lock)
            {
                _frameListeners.Add(listener);
            }
        }

        internal void RemoveFrameListener(Action listener)
        {
            lock (_lock)
            {
                _frameListeners.Remove(listener);
            }
        }

        internal int Open(string source)
        {
            if (_shutdown)
            {
                return HResult.Fail;
            }

            if (source is null)
            {
                return Close();
            }

            Uri uri = ToUri(source);
            if (uri is null)
            {
                Raise(AVEvent.AVMediaFailed, NotFoundError, $"WPF NT: '{source}' is not a file path or an absolute URI.");
                return HResult.Ok;
            }

            if (_player is null)
            {
                IPlatformMedia media = PlatformMedia.Current;
                _player = media.CreatePlayer(this);
                _player.Volume = _volume;
                _player.Balance = _balance;
                _player.IsScrubbingEnabled = _scrubbing;
            }

            _opened = _ended = false;
            UpdateDisplayAwake();
            _player.Open(uri);
            _player.Rate = _rate;
            return HResult.Ok;
        }

        internal int Close()
        {
            _player?.Close();
            _pendingPosition = TimeSpan.Zero;
            _opened = false;
            UpdateDisplayAwake();
            return HResult.Ok;
        }

        internal int Stop()
        {
            SetRate(0);
            return SetPosition(TimeSpan.Zero);
        }

        internal int SetPosition(TimeSpan position)
        {
            _pendingPosition = position;
            if (_player is not null)
            {
                _player.Position = position;
            }

            _ended = false;
            UpdateDisplayAwake();
            return HResult.Ok;
        }

        internal int SetRate(double rate)
        {
            if (double.IsNaN(rate) || rate < 0)
            {
                return HResult.InvalidArgument;
            }

            _rate = rate;
            if (_player is not null)
            {
                _player.Rate = rate;
            }

            UpdateDisplayAwake();
            return HResult.Ok;
        }

        internal int SetVolume(double volume)
        {
            _volume = Math.Clamp(volume, 0, 1);
            if (_player is not null)
            {
                _player.Volume = _volume;
            }

            return HResult.Ok;
        }

        internal int SetBalance(double balance)
        {
            _balance = Math.Clamp(balance, -1, 1);
            if (_player is not null)
            {
                _player.Balance = _balance;
            }

            return HResult.Ok;
        }

        internal int SetScrubbingEnabled(bool enabled)
        {
            _scrubbing = enabled;
            if (_player is not null)
            {
                _player.IsScrubbingEnabled = enabled;
            }

            return HResult.Ok;
        }

        /// <summary>The UI thread wants a <c>NewFrame</c> event for the next frame (it re-sends the player on its channel).</summary>
        internal void NeedUIFrameUpdate() => _needUIFrame = true;

        internal void Shutdown()
        {
            IPlatformMediaPlayer player;
            MediaEventProxy proxy;
            lock (_lock)
            {
                if (_shutdown)
                {
                    return;
                }

                _shutdown = true;
                player = _player;
                proxy = _proxy;
                _proxy = null;
                _frameListeners.Clear();
            }

            UpdateDisplayAwake();
            try
            {
                player?.Dispose();
            }
            finally
            {
                proxy?.Release();
            }
        }

        protected override void OnFinalRelease() => Shutdown();

        // -------------------------------------------------------------------------------------------------------------
        // Backend notifications (any thread)
        // -------------------------------------------------------------------------------------------------------------

        void IPlatformMediaPlayerClient.OnOpened()
        {
            _opened = true;
            UpdateDisplayAwake();
            Raise(AVEvent.AVMediaOpened);
            Raise(AVEvent.AVMediaPrerolled);
        }

        void IPlatformMediaPlayerClient.OnFailed(MediaFailure failure, string message)
        {
            int hr = failure switch
            {
                MediaFailure.NotFound => NotFoundError,
                MediaFailure.UnsupportedFormat => UnsupportedFormatError,
                MediaFailure.DownloadFailed => DownloadFailedError,
                MediaFailure.NoBackend => NoBackendError,
                _ => HResult.Fail,
            };
            _opened = false;
            UpdateDisplayAwake();
            Raise(AVEvent.AVMediaFailed, hr, message);
        }

        void IPlatformMediaPlayerClient.OnEnded()
        {
            _ended = true;
            UpdateDisplayAwake();
            Raise(AVEvent.AVMediaEnded);
        }

        /// <summary>
        /// While video plays (open, not at its end, a rate above zero) the display is kept awake, as Windows Media
        /// Player keeps it (<see cref="PlatformMedia.KeepDisplayAwake"/>; on Wayland an idle inhibitor). Any thread.
        /// </summary>
        private void UpdateDisplayAwake()
        {
            lock (_lock)
            {
                bool playing = !_shutdown && _opened && !_ended && _rate > 0 && (_player?.HasVideo ?? false);
                if (playing != _keepsDisplayAwake)
                {
                    _keepsDisplayAwake = playing;
                    PlatformMedia.KeepDisplayAwake(playing);
                }
            }
        }

        void IPlatformMediaPlayerClient.OnBufferingStarted() => Raise(AVEvent.AVMediaBufferingStarted);

        void IPlatformMediaPlayerClient.OnBufferingEnded() => Raise(AVEvent.AVMediaBufferingEnded);

        void IPlatformMediaPlayerClient.OnScriptCommand(string parameterType, string parameterValue) =>
            Raise(AVEvent.AVMediaScriptCommand, 0, parameterType ?? string.Empty, parameterValue ?? string.Empty);

        void IPlatformMediaPlayerClient.OnNewFrame()
        {
            Action[] listeners;
            lock (_lock)
            {
                listeners = _frameListeners.Count == 0 ? Array.Empty<Action>() : _frameListeners.ToArray();
            }

            foreach (Action listener in listeners)
            {
                listener();
            }

            if (_needUIFrame)
            {
                _needUIFrame = false;
                Raise(AVEvent.AVMediaNewFrame);
            }
        }

        /// <summary>
        /// Sends an event packet to <c>MediaEventsHelper</c>: the event, an HRESULT, two string lengths and the strings
        /// (UTF-16). A failure carries its message as the first string (<see cref="ExceptionForFailure"/>).
        /// </summary>
        private void Raise(AVEvent avEvent, int hr = 0, string first = null, string second = null)
        {
            MediaEventProxy proxy = _proxy;
            if (proxy is null || _shutdown)
            {
                return;
            }

            first ??= string.Empty;
            second ??= string.Empty;
            byte[] buffer = new byte[16 + ((first.Length + second.Length) * 2)];
            BitConverter.TryWriteBytes(buffer.AsSpan(0), (uint)avEvent);
            BitConverter.TryWriteBytes(buffer.AsSpan(4), hr);
            BitConverter.TryWriteBytes(buffer.AsSpan(8), (uint)first.Length);
            BitConverter.TryWriteBytes(buffer.AsSpan(12), (uint)second.Length);
            Encoding.Unicode.GetBytes(first, 0, first.Length, buffer, 16);
            Encoding.Unicode.GetBytes(second, 0, second.Length, buffer, 16 + (first.Length * 2));
            proxy.Raise(buffer);
        }

        /// <summary>
        /// The exception of a <c>MediaFailed</c> event (called by <c>MediaEventsHelper</c>): the exception
        /// PresentationCore makes of the HRESULT, with the backend's message when the packet carries one.
        /// </summary>
        internal static Exception ExceptionForFailure(int hr, byte[] buffer, int count)
        {
            string message = null;
            if (buffer is not null && count >= 16)
            {
                int length = BitConverter.ToInt32(buffer, 8);
                if (length > 0 && 16 + (length * 2) <= count)
                {
                    message = Encoding.Unicode.GetString(buffer, 16, length * 2);
                }
            }

            Exception exception = HRESULT.ConvertHRToException(hr);
            if (string.IsNullOrEmpty(message))
            {
                return exception;
            }

            return hr switch
            {
                NotFoundError or DownloadFailedError => new FileNotFoundException(message, exception),
                UnsupportedFormatError => new FileFormatException(null, message, exception),
                NoBackendError => new NotSupportedException(message, exception),
                _ => new InvalidOperationException(message, exception),
            };
        }

        /// <summary>
        /// What <c>MediaPlayerState</c> opens (a local path for local files, otherwise the URI's string) as an
        /// absolute URI.
        /// </summary>
        internal static Uri ToUri(string source)
        {
            if (Path.IsPathFullyQualified(source))
            {
                return new Uri(Path.GetFullPath(source));
            }

            return Uri.TryCreate(source, UriKind.Absolute, out Uri uri) ? uri : null;
        }
    }

    /// <summary>milcore's event proxy: the managed callbacks (<see cref="EventProxyDescriptor"/>) a media player reports to.</summary>
    internal sealed class MediaEventProxy : NativeObject
    {
        private EventProxyDescriptor _descriptor;

        internal MediaEventProxy(EventProxyDescriptor descriptor)
        {
            _descriptor = descriptor;
        }

        /// <summary>Delivers an event packet (any thread; <c>MediaEventsHelper</c> posts to its dispatcher).</summary>
        internal void Raise(byte[] packet)
        {
            EventProxyDescriptor.RaiseEvent raise = _descriptor.pfnRaiseEvent;
            raise?.Invoke(ref _descriptor, packet, (uint)packet.Length);
        }

        protected override void OnFinalRelease() => _descriptor.pfnDispose?.Invoke(ref _descriptor);
    }
}
