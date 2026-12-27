// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;
using IPlatformWindow = global::WpfNt.Platform.Windowing.IPlatformWindow;
using PixelSize = global::WpfNt.Platform.Windowing.PixelSize;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The composition target of a platform window (WPF NT's <c>HwndTarget</c>, and one for applications): it creates the window render target
    /// in the composition engine with the window's surface in place of the HWND, and keeps its size and DPI in sync.
    /// </summary>
    internal sealed class PlatformWindowTarget : System.Windows.Interop.HwndTarget
    {
        private readonly PlatformSurfaceReference _surface;
        private DUCE.MultiChannelResource _compositionTarget; // a mutable struct: never readonly
        private readonly MatrixTransform _worldTransform;
        private int _width;
        private int _height;
        private double _scale;
        private Color _background = Colors.White;

        static PlatformWindowTarget()
        {
            // Rendering is idle when the media context of the asking thread has nothing left to render or present and
            // the composition thread has rendered everything committed.
            global::WpfNt.Platform.Windowing.RenderStatus.IdleProbe = static () =>
                (MediaContext.CurrentMediaContext is not { } context || context.IsRenderIdle)
                && MS.Internal.WpfNt.Composition.CompositionEngine.IsIdle;
            global::WpfNt.Platform.Windowing.RenderStatus.PresentedFramesProbe = static () => MediaContext.CurrentMediaContext?.PresentedFrames ?? 0;

            // Title bars a backend draws itself (Wayland's client-side decorations) get their text from WPF.
            global::WpfNt.Platform.Windowing.DecorationText.Renderer = RenderDecorationText;
        }

        // A line of text in premultiplied BGRA pixels on a transparent background (WpfNt.Platform.Windowing.DecorationText).
        private static (byte[] Pixels, int Width, int Height)? RenderDecorationText(string text, string fontFamily, double pixelSize, bool bold, global::WpfNt.Platform.Rgb color)
        {
            var typeface = new Typeface(new FontFamily(string.IsNullOrEmpty(fontFamily) ? "Segoe UI" : fontFamily), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            brush.Freeze();
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, pixelSize, brush, 1.0);
            int width = Math.Clamp((int)Math.Ceiling(formatted.WidthIncludingTrailingWhitespace) + 2, 1, 4096);
            int height = Math.Clamp((int)Math.Ceiling(formatted.Height) + 2, 1, 512);
            var visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.DrawText(formatted, new Point(1, 1));
            }

            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            byte[] pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return (pixels, width, height);
        }

        internal PlatformWindowTarget(IPlatformWindow window)
            : base(platformWindow: true)
        {
            Window = window;
            _surface = new PlatformSurfaceReference(window.Surface);
            _width = window.ClientSize.Width;
            _height = window.ClientSize.Height;
            _scale = window.Scale;
            _worldTransform = new MatrixTransform(new Matrix(_scale, 0, 0, _scale, 0, 0));
            MediaContext.RegisterICompositionTarget(Dispatcher, this);
        }

        internal IPlatformWindow Window { get; }

        internal double Scale => _scale;

        public override Matrix TransformToDevice
        {
            get
            {
                VerifyAPIReadOnly();
                return new Matrix(_scale, 0, 0, _scale, 0, 0);
            }
        }

        public override Matrix TransformFromDevice
        {
            get
            {
                VerifyAPIReadOnly();
                return new Matrix(1 / _scale, 0, 0, 1 / _scale, 0, 0);
            }
        }

        /// <summary>Sets the root visual; the tree gets the window's DPI (its monitor's, per-monitor aware as HwndTarget).</summary>
        public override Visual RootVisual
        {
            set
            {
                base.RootVisual = value;
                if (value is not null)
                {
                    PropagateDpi(invalidateMeasure: false);
                }
            }
        }

        // The window's scale as the DPI of every visual of its tree (HwndTarget.PropagateDpiChangeToRootVisual).
        private void PropagateDpi(bool invalidateMeasure)
        {
            if (RootVisual is not { } root)
            {
                return;
            }

            DpiScale oldDpi = VisualTreeHelper.GetDpi(root);
            DpiFlags flags = DpiUtil.UpdateDpiScalesAndGetIndex(_scale * DpiUtil.DefaultPixelsPerInch, _scale * DpiUtil.DefaultPixelsPerInch);
            var newDpi = new DpiScale(UIElement.DpiScaleXValues[flags.Index], UIElement.DpiScaleYValues[flags.Index]);
            if (oldDpi.Equals(newDpi) && !invalidateMeasure)
            {
                return;
            }

            UpdateDpi(root, new DpiRecursiveChangeArgs(flags, oldDpi, newDpi), invalidateMeasure);
        }

        private static void UpdateDpi(DependencyObject d, DpiRecursiveChangeArgs args, bool invalidateMeasure)
        {
            int count = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < count; i++)
            {
                if (VisualTreeHelper.GetChild(d, i) is { } child)
                {
                    UpdateDpi(child, args, invalidateMeasure);
                }
            }

            if (d is Visual visual)
            {
                visual.SetDpiScaleVisualFlags(args);
                if (invalidateMeasure)
                {
                    (d as UIElement)?.InvalidateMeasure();
                }
            }
        }

        /// <summary>
        /// Gets or sets whether the platform window shows the root visual's opacity itself (<c>IPlatformWindow.SetOpacity</c>):
        /// the renderer then draws the root without it.
        /// </summary>
        internal bool OpacityByWindow
        {
            get => _surface.OpacityByWindow;
            set
            {
                if (_surface.OpacityByWindow != value)
                {
                    _surface.OpacityByWindow = value;
                    MediaContext.From(Dispatcher).PostRender();
                }
            }
        }

        /// <summary>Gets or sets the color the window is cleared with before the tree is drawn (<c>HwndTarget.BackgroundColor</c>).</summary>
        internal Color PlatformBackgroundColor
        {
            get => _background;
            set
            {
                _background = value;
                MediaContext mediaContext = MediaContext.From(Dispatcher);
                DUCE.ChannelSet channels = mediaContext.GetChannels();
                if (_compositionTarget.IsOnChannel(channels.Channel))
                {
                    DUCE.CompositionTarget.SetClearColor(_compositionTarget.GetHandle(channels.Channel), _background, channels.Channel);
                    mediaContext.PostRender();
                }
            }
        }

        /// <summary>Called when the window's client area changed size or scale.</summary>
        internal void OnResized(PixelSize size, double scale)
        {
            _width = size.Width;
            _height = size.Height;
            if (scale != _scale)
            {
                _scale = scale;
                _worldTransform.Matrix = new Matrix(_scale, 0, 0, _scale, 0, 0);

                // As HwndTarget.OnDpiChanged: the tree gets the new DPI (text and images are rendered for it, layout
                // runs again, DpiChanged is raised).
                PropagateDpi(invalidateMeasure: true);
            }

            MediaContext mediaContext = MediaContext.From(Dispatcher);
            DUCE.ChannelSet channels = mediaContext.GetChannels();
            if (_compositionTarget.IsOnChannel(channels.Channel))
            {
                SendWindowSettings(channels.Channel);
                StateChangedCallback(new object[] { HostStateFlags.ClipBounds, null, new Rect(0, 0, _width, _height) });
            }

            mediaContext.PostRender();
        }

        /// <summary>
        /// Renders the window's content now (layout, render data, a frame of the current size) and waits until the
        /// composition thread presented it, as HwndTarget renders synchronously while Win32 resizes a window: a live
        /// resize shows one frame per size step, of that size. Nothing when a render pass is running on this thread.
        /// </summary>
        internal void RenderNow()
        {
            if (IsDisposed || !_renderingEnabled || _renderingNow)
            {
                return;
            }

            MediaContext mediaContext = MediaContext.From(Dispatcher);
            if (mediaContext.IsRendering)
            {
                return;
            }

            _renderingNow = true;
            try
            {
                mediaContext.Resize(this);
                mediaContext.CompleteRender();
            }
            finally
            {
                _renderingNow = false;
            }
        }

        private bool _renderingNow;

        /// <summary>
        /// Stops (false) or resumes (true) rendering into the window, as <c>HwndTarget</c> does for a hidden or minimized
        /// window; resuming renders the whole window again.
        /// </summary>
        internal void SetRenderingEnabled(bool enabled)
        {
            if (_renderingEnabled == enabled || IsDisposed)
            {
                return;
            }

            _renderingEnabled = enabled;
            MediaContext mediaContext = MediaContext.From(Dispatcher);
            DUCE.ChannelSet channels = mediaContext.GetChannels();
            if (_compositionTarget.IsOnChannel(channels.Channel))
            {
                SendWindowSettings(channels.Channel);
                if (enabled)
                {
                    StateChangedCallback(new object[] { HostStateFlags.ClipBounds, null, new Rect(0, 0, _width, _height) });
                }
            }

            mediaContext.PostRender();
        }

        private bool _renderingEnabled = true;

        internal override void CreateUCEResources(DUCE.Channel channel, DUCE.Channel outOfBandChannel)
        {
            base.CreateUCEResources(channel, outOfBandChannel);

            bool created = _compositionTarget.CreateOrAddRefOnChannel(this, outOfBandChannel, DUCE.ResourceType.TYPE_HWNDRENDERTARGET);
            System.Diagnostics.Debug.Assert(created);
            _compositionTarget.DuplicateHandle(outOfBandChannel, channel);
            outOfBandChannel.CloseBatch();
            outOfBandChannel.Commit();

            // The command's own reference, which the composition thread takes over: this target may be disposed before it
            // reads the command.
            _surface.AddRef();
            DUCE.CompositionTarget.HwndInitialize(
                _compositionTarget.GetHandle(channel),
                _surface.Pointer,
                _width,
                _height,
                true,
                0,
                new DpiScale(_scale, _scale),
                channel);

            DUCE.ResourceHandle worldTransform = ((DUCE.IResource)_worldTransform).AddRefOnChannel(channel);
            DUCE.CompositionNode.SetTransform(_contentRoot.GetHandle(channel), worldTransform, channel);
            DUCE.CompositionTarget.SetClearColor(_compositionTarget.GetHandle(channel), _background, channel);

            StateChangedCallback(new object[]
            {
                HostStateFlags.WorldTransform | HostStateFlags.ClipBounds,
                _worldTransform.Matrix,
                new Rect(0, 0, _width, _height),
            });

            DUCE.CompositionTarget.SetRoot(_compositionTarget.GetHandle(channel), _contentRoot.GetHandle(channel), channel);
            SendWindowSettings(channel);
        }

        internal override void ReleaseUCEResources(DUCE.Channel channel, DUCE.Channel outOfBandChannel)
        {
            if (_compositionTarget.IsOnChannel(channel))
            {
                DUCE.CompositionTarget.SetRoot(_compositionTarget.GetHandle(channel), DUCE.ResourceHandle.Null, channel);
                _compositionTarget.ReleaseOnChannel(channel);
            }

            if (_compositionTarget.IsOnChannel(outOfBandChannel))
            {
                _compositionTarget.ReleaseOnChannel(outOfBandChannel);

                // The target is deleted when both handles are: sent now, as the creation was (CreateUCEResources), not
                // with the out-of-band channel's next commit (the next window created). Until then the target of a
                // closed popup stayed in the partition without a root, drawing a whole frame with every frame of the
                // other windows.
                outOfBandChannel.CloseBatch();
                outOfBandChannel.Commit();
            }

            if (!((DUCE.IResource)_worldTransform).GetHandle(channel).IsNull)
            {
                ((DUCE.IResource)_worldTransform).ReleaseOnChannel(channel);
            }

            base.ReleaseUCEResources(channel, outOfBandChannel);
        }

        public override void Dispose()
        {
            bool disposing = !IsDisposed;
            try
            {
                VerifyAccess();
                if (!IsDisposed)
                {
                    MediaContext.UnregisterICompositionTarget(Dispatcher, this);
                }
            }
            finally
            {
                base.Dispose();
                if (disposing && IsDisposed)
                {
                    // The reference of the constructor: with it the surface's handle keeps the closed window in memory.
                    _surface.Release();
                }
            }
        }

        private void SendWindowSettings(DUCE.Channel channel)
        {
            var rect = new MS.Win32.NativeMethods.RECT(0, 0, _width, _height);
            DUCE.CompositionTarget.UpdateWindowSettings(
                _compositionTarget.GetHandle(channel),
                rect,
                Colors.Transparent,
                1.0f,
                MILWindowLayerType.NotLayered,
                MILTransparencyFlags.Opaque,
                false,
                false,
                _renderingEnabled,
                0,
                channel);
        }
    }
}
