// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Interop;
using MS.Internal.WpfNt.Media;
using MS.Internal.WpfNt.Rendering;
using WpfNt.Platform.Media;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// A <c>MediaPlayer</c> on the channel (<c>TYPE_MEDIAPLAYER</c>, milcore's <c>CMilSlaveVideo</c>): its current
    /// frame as a texture, and a render of the partition for every new frame.
    /// </summary>
    internal sealed class MediaPlayerResource : ServerResource
    {
        private readonly Action _onFrame;
        private MilMediaPlayer _player;
        private Partition _partition;
        private ImageTexture _texture;
        private VideoFrame _textureFrame;
        private readonly object _textureLock = new();

        internal MediaPlayerResource(Channel channel)
            : base(channel)
        {
            _onFrame = () => _partition?.RequestRender(this);
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command != MILCMD.MilCmdMediaPlayer)
            {
                return;
            }

            // The command carries a reference to the player; the resource takes it over.
            var cmd = (MediaPlayerCommand*)data;
            var player = NativeObject.FromPointer<MilMediaPlayer>(cmd->Player);
            _partition = partition;
            if (ReferenceEquals(player, _player))
            {
                player.Release();
                return;
            }

            Detach();
            _player = player;
            player.AddFrameListener(_onFrame);
        }

        /// <summary>Returns the texture of the current frame, or null (nothing decoded yet, audio only). Partition thread.</summary>
        internal ImageTexture GetTexture()
        {
            lock (_textureLock)
            {
                VideoFrame frame = _player?.CurrentFrame;
                if (frame is null)
                {
                    return null;
                }

                if (!ReferenceEquals(frame, _textureFrame))
                {
                    _textureFrame = frame;
                    _texture = ImageTexture.FromPremultipliedBytes(frame.Pixels, frame.Width, frame.Height);
                }

                return _texture;
            }
        }

        protected override void OnDeleted() => Detach();

        private void Detach()
        {
            MilMediaPlayer previous = _player;
            _player = null;
            _texture = null;
            _textureFrame = null;
            if (previous is not null)
            {
                previous.RemoveFrameListener(_onFrame);
                previous.Release();
            }
        }
    }

    /// <summary>A <c>VideoDrawing</c> (<c>TYPE_VIDEODRAWING</c>): a media player's frames stretched over a rectangle.</summary>
    internal sealed class VideoDrawingResource : DrawingResource
    {
        private DUCE.MILCMD_VIDEODRAWING _data;

        internal VideoDrawingResource(Channel channel)
            : base(channel)
        {
        }

        internal MediaPlayerResource Player => _data.hPlayer.IsNull ? null : Resolve<MediaPlayerResource>(_data.hPlayer);

        internal Rect Rect => _data.hRectAnimations.IsNull ? _data.Rect : Resolve<ValueResource>(_data.hRectAnimations)?.Rect ?? _data.Rect;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_VIDEODRAWING*)data;
        }
    }
}
