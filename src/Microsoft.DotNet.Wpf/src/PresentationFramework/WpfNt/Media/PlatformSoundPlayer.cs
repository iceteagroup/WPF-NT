// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using WpfNt.Platform.Media;

namespace MS.Internal.WpfNt.Media
{
    /// <summary>
    /// What <c>SoundPlayerAction</c> plays its sound with (the members of <c>System.Media.SoundPlayer</c> it uses).
    /// On Windows it is <c>System.Media.SoundPlayer</c> (winmm). Elsewhere, where <c>SoundPlayer</c> does not work,
    /// the sound (a WAV file, as for <c>SoundPlayer</c>; other formats the media backend plays work too) is played by
    /// the platform's media backend (docs/MEDIA.md) from a temporary file.
    /// </summary>
    internal sealed class PlatformSoundPlayer : IPlatformMediaPlayerClient
    {
        private readonly System.Media.SoundPlayer _windows;
        private Stream _stream;
        private byte[] _data;
        private string _file;
        private IPlatformMediaPlayer _player;
        private volatile bool _opened;

        internal PlatformSoundPlayer(Stream stream)
        {
            if (OperatingSystem.IsWindows())
            {
                _windows = new System.Media.SoundPlayer(stream);
                _windows.LoadCompleted += (_, e) => LoadCompleted?.Invoke(this, e);
            }
            else
            {
                _stream = stream;
            }
        }

        /// <summary>Raised on the thread that called <see cref="LoadAsync"/> when the sound is loaded.</summary>
        internal event AsyncCompletedEventHandler LoadCompleted;

        internal bool IsLoadCompleted => _windows?.IsLoadCompleted ?? _data is not null;

        internal Stream Stream
        {
            get => _windows?.Stream ?? _stream;
            set
            {
                if (_windows is not null)
                {
                    _windows.Stream = value;
                    return;
                }

                _stream = value;
                _data = null;
                DeleteFile();
            }
        }

        /// <summary>Reads the sound on a worker thread, then raises <see cref="LoadCompleted"/>.</summary>
        internal void LoadAsync()
        {
            if (_windows is not null)
            {
                _windows.LoadAsync();
                return;
            }

            AsyncOperation operation = AsyncOperationManager.CreateOperation(null);
            Stream stream = _stream;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Exception error = null;
                byte[] data = null;
                try
                {
                    using var copy = new MemoryStream();
                    stream?.CopyTo(copy);
                    data = copy.ToArray();
                }
                catch (Exception e) when (e is IOException or NotSupportedException or ObjectDisposedException)
                {
                    error = e;
                }

                operation.PostOperationCompleted(_ =>
                {
                    _data = data ?? Array.Empty<byte>();
                    LoadCompleted?.Invoke(this, new AsyncCompletedEventArgs(error, false, null));
                }, null);
            });
        }

        /// <summary>Plays the sound from the start, stopping what this player was playing.</summary>
        internal void Play()
        {
            if (_windows is not null)
            {
                _windows.Play();
                return;
            }

            if (_data is null || _data.Length == 0)
            {
                return;
            }

            if (_file is null)
            {
                _file = Path.Combine(Path.GetTempPath(), "wpfnt-sound-" + Guid.NewGuid().ToString("N") + ".wav");
                File.WriteAllBytes(_file, _data);
                AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteFile();
            }

            _player?.Dispose();
            _opened = false;
            _player = PlatformMedia.Current.CreatePlayer(this);
            _player.Volume = 1;
            _player.Open(new Uri(_file));
            _player.Rate = 1;
        }

        /// <summary>Stops the sound and releases the player and its temporary file.</summary>
        internal void Dispose()
        {
            _windows?.Dispose();
            _player?.Dispose();
            _player = null;
            DeleteFile();
        }

        private void DeleteFile()
        {
            string file = _file;
            _file = null;
            if (file is not null)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        void IPlatformMediaPlayerClient.OnOpened() => _opened = true;

        void IPlatformMediaPlayerClient.OnFailed(MediaFailure failure, string message) => System.Diagnostics.Trace.WriteLine("WPF NT SoundPlayerAction: " + message);

        void IPlatformMediaPlayerClient.OnEnded()
        {
        }

        void IPlatformMediaPlayerClient.OnBufferingStarted()
        {
        }

        void IPlatformMediaPlayerClient.OnBufferingEnded()
        {
        }

        void IPlatformMediaPlayerClient.OnScriptCommand(string parameterType, string parameterValue)
        {
        }

        void IPlatformMediaPlayerClient.OnNewFrame()
        {
        }

        /// <summary>Gets whether the last <see cref="Play"/> opened its sound (tests).</summary>
        internal bool IsPlaying => _opened && _player is not null;
    }
}
