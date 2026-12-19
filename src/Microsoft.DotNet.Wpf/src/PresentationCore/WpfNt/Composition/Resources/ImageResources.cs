// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Imaging;
using MS.Internal.WpfNt.Interop;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>Base of the image sources the renderer draws (bitmaps, WriteableBitmaps, drawing images).</summary>
    internal abstract class ImageSourceResource : ServerResource
    {
        protected ImageSourceResource(Channel channel)
            : base(channel)
        {
        }

        /// <summary>Gets the size in device-independent units (pixels at the image's DPI), or empty.</summary>
        internal abstract Size Size { get; }
    }

    /// <summary>Base of the bitmap image sources: a managed bitmap source turned into a texture on demand.</summary>
    internal abstract class BitmapImageResource : ImageSourceResource
    {
        private WicBitmap _textureBitmap;
        private int _textureVersion;
        private ImageTexture _texture;

        protected BitmapImageResource(Channel channel)
            : base(channel)
        {
        }

        /// <summary>Gets the bitmap to draw, or null.</summary>
        protected abstract WicBitmapSource Bitmap { get; }

        internal override Size Size
        {
            get
            {
                WicBitmapSource bitmap = Bitmap;
                if (bitmap is null)
                {
                    return Size.Empty;
                }

                return new Size(bitmap.Width * 96.0 / Dpi(bitmap.DpiX), bitmap.Height * 96.0 / Dpi(bitmap.DpiY));
            }
        }

        /// <summary>Returns the texture (cached until the pixels change), or null.</summary>
        internal ImageTexture GetTexture()
        {
            WicBitmapSource source = Bitmap;
            if (source is null)
            {
                return null;
            }

            // Bands of a frame are drawn on several threads (RenderWalker.Bands): one realizes the texture.
            lock (source)
            {
                WicBitmap bitmap = source.Realize();
                if (_texture is null || !ReferenceEquals(bitmap, _textureBitmap) || bitmap.Version != _textureVersion)
                {
                    _textureVersion = bitmap.Version;
                    _textureBitmap = bitmap;
                    _texture = ImageTexture.FromBitmap(bitmap);
                }

                return _texture;
            }
        }

        /// <summary>
        /// Returns the texture for a draw covering <paramref name="deviceWidth"/> x <paramref name="deviceHeight"/>
        /// device pixels: for an SVG image, the document rendered at that size (vector quality at any scale and DPI);
        /// otherwise the bitmap's texture.
        /// </summary>
        internal ImageTexture GetTexture(double deviceWidth, double deviceHeight) =>
            Bitmap is WicSvgFrame svg ? GetSvgTexture(svg, deviceWidth, deviceHeight) : GetTexture();

        private static ImageTexture GetSvgTexture(WicSvgFrame svg, double deviceWidth, double deviceHeight)
        {
            lock (svg)
            {
                return svg.GetTexture(deviceWidth, deviceHeight);
            }
        }

        protected void InvalidateTexture() => _texture = null;

        private static double Dpi(double dpi) => dpi > 0 && !double.IsNaN(dpi) ? dpi : 96;
    }

    /// <summary>A <c>BitmapSource</c> on the channel (<c>TYPE_BITMAPSOURCE</c>).</summary>
    internal sealed class BitmapSourceResource : BitmapImageResource
    {
        private WicBitmapSource _source;

        internal BitmapSourceResource(Channel channel)
            : base(channel)
        {
        }

        protected override WicBitmapSource Bitmap => _source;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (command)
            {
                case MILCMD.MilCmdBitmapSource:
                {
                    // The command carries a reference to the source; the resource takes it over.
                    var cmd = (BitmapSourceCommand*)data;
                    WicBitmapSource previous = Interlocked.Exchange(ref _source, NativeObject.FromPointer<WicBitmapSource>(cmd->Source));
                    previous?.Release();
                    InvalidateTexture();
                    break;
                }

                case MILCMD.MilCmdBitmapInvalidate:
                    InvalidateTexture();
                    break;
            }
        }

        protected override void OnDeleted() => Interlocked.Exchange(ref _source, null)?.Release();
    }

    /// <summary>A <c>WriteableBitmap</c> on the channel (<c>TYPE_DOUBLEBUFFEREDBITMAP</c>).</summary>
    internal sealed class DoubleBufferedBitmapResource : BitmapImageResource
    {
        private SwDoubleBufferedBitmap _bitmap;
        private bool _useBackBuffer;

        internal DoubleBufferedBitmapResource(Channel channel)
            : base(channel)
        {
        }

        protected override WicBitmapSource Bitmap => _bitmap is null ? null : _useBackBuffer ? _bitmap.BackBuffer : _bitmap.FrontBuffer;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (command)
            {
                case MILCMD.MilCmdDoubleBufferedBitmap:
                {
                    // PresentationCore added a reference for the command; the resource takes it over.
                    var cmd = (DUCE.MILCMD_DOUBLEBUFFEREDBITMAP*)data;
                    var bitmap = NativeObject.FromPointer<SwDoubleBufferedBitmap>(checked((IntPtr)(long)cmd->SwDoubleBufferedBitmap));
                    Interlocked.Exchange(ref _bitmap, bitmap)?.Release();
                    _useBackBuffer = cmd->UseBackBuffer != 0;
                    InvalidateTexture();
                    break;
                }

                case MILCMD.MilCmdDoubleBufferedBitmapCopyForward:
                {
                    var cmd = (DUCE.MILCMD_DOUBLEBUFFEREDBITMAP_COPYFORWARD*)data;
                    _bitmap?.CopyForward();
                    SignalCopyCompleted(checked((IntPtr)(long)cmd->CopyCompletedEvent));
                    break;
                }
            }
        }

        /// <summary>Signals and closes the event WriteableBitmap waits on (a GCHandle outside Windows, a kernel handle on Windows).</summary>
        private static void SignalCopyCompleted(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            if (!OperatingSystem.IsWindows())
            {
                GCHandle gcHandle = GCHandle.FromIntPtr(handle);
                (gcHandle.Target as EventWaitHandle)?.Set();
                gcHandle.Free();
                return;
            }

            using var waitHandle = new EventWaitHandle(false, EventResetMode.ManualReset);
            waitHandle.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(handle, ownsHandle: true);
            waitHandle.Set();
        }

        protected override void OnDeleted() => Interlocked.Exchange(ref _bitmap, null)?.Release();
    }

    /// <summary>A <c>DrawingImage</c> on the channel: a drawing used as an image (its bounds are its size).</summary>
    internal sealed class DrawingImageResource : ImageSourceResource
    {
        private DUCE.ResourceHandle _drawing;

        internal DrawingImageResource(Channel channel)
            : base(channel)
        {
        }

        internal DrawingResource Drawing => _drawing.IsNull ? null : Resolve<DrawingResource>(_drawing);

        internal override Size Size
        {
            get
            {
                Rect bounds = ContentBounds;
                return bounds.IsEmpty ? Size.Empty : bounds.Size;
            }
        }

        /// <summary>Gets the bounds of the drawing.</summary>
        internal Rect ContentBounds => Drawing is { } drawing ? BoundsCalculator.Drawing(drawing, Matrix.Identity) : Rect.Empty;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdDrawingImage)
            {
                _drawing = ((DUCE.MILCMD_DRAWINGIMAGE*)data)->hDrawing;
            }
        }
    }

    /// <summary>An <c>ImageDrawing</c>: an image source drawn into a rectangle.</summary>
    internal sealed class ImageDrawingResource : DrawingResource
    {
        private DUCE.MILCMD_IMAGEDRAWING _data;

        internal ImageDrawingResource(Channel channel)
            : base(channel)
        {
        }

        internal ImageSourceResource ImageSource => _data.hImageSource.IsNull ? null : Resolve<ImageSourceResource>(_data.hImageSource);

        internal Rect Rect => _data.hRectAnimations.IsNull ? _data.Rect : Resolve<ValueResource>(_data.hRectAnimations)?.Rect ?? _data.Rect;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_IMAGEDRAWING*)data;
        }
    }
}
