// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Interop;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>Base of the composition targets: a root visual rendered into a surface.</summary>
    internal abstract class RenderTargetResource : ServerResource
    {
        protected RenderTargetResource(Channel channel)
            : base(channel)
        {
        }

        internal VisualResource Root { get; private protected set; }

        internal MilColorF ClearColor { get; private protected set; }

        /// <summary>Renders the tree into the target's surface.</summary>
        internal abstract void Render();

        /// <summary>
        /// Renders after the partition applied commands: <paramref name="changed"/> are the resources they changed (not
        /// counting resources created meanwhile); <paramref name="redrawAll"/> asks for a whole redraw. Targets that
        /// keep their pixels redraw only what changed (dirty regions).
        /// </summary>
        internal virtual void Render(System.Collections.Generic.IReadOnlyCollection<ServerResource> changed, bool redrawAll) => Render();

        /// <summary>Handles the commands common to all targets.</summary>
        protected unsafe bool ProcessTargetCommand(MILCMD command, byte* data)
        {
            switch (command)
            {
                case MILCMD.MilCmdTargetSetRoot:
                    Root = Resolve<VisualResource>(((DUCE.MILCMD_TARGET_SETROOT*)data)->hRoot);
                    return true;
                case MILCMD.MilCmdTargetSetClearColor:
                    ClearColor = ((DUCE.MILCMD_TARGET_SETCLEARCOLOR*)data)->clearColor;
                    return true;
                case MILCMD.MilCmdTargetInvalidate:
                case MILCMD.MilCmdTargetSetFlags:
                case MILCMD.MilCmdTargetUpdateWindowSettings:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// A target drawing into a render target object PresentationCore created through the factory (a
    /// <c>RenderTargetBitmap</c>, or a print target).
    /// </summary>
    internal sealed class GenericRenderTargetResource : RenderTargetResource
    {
        private Partition _partition;
        private BitmapRenderTarget _target;

        internal GenericRenderTargetResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdGenericTargetCreate)
            {
                var cmd = (DUCE.MILCMD_GENERICTARGET_CREATE*)data;
                _target = NativeObject.FromPointer<BitmapRenderTarget>((IntPtr)(long)cmd->pRenderTarget);
                _target.AddRef();
                _partition = partition;
                partition.AddTarget(this);
                return;
            }

            ProcessTargetCommand(command, data);
        }

        internal override void Render()
        {
            if (_target is null || Root is null)
            {
                return;
            }

            RenderSurface surface = _target.Surface;
            var walker = new RenderWalker(surface) { Glass = new GlassScene(Root, surface.Width, surface.Height, 0) };
            walker.RenderVisual(Root, Matrix.Identity, 1.0);
        }

        protected override void OnDeleted()
        {
            _partition?.RemoveTarget(this);
            _target?.Release();
            _target = null;
        }
    }
}

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// The native-pointer form of a platform window surface: what an HWND was in <c>MILCMD_HWNDTARGET_CREATE</c>
    /// (docs/PLAN.md, section 4.2).
    /// </summary>
    internal sealed class PlatformSurfaceReference : NativeObject
    {
        internal PlatformSurfaceReference(global::WpfNt.Platform.Windowing.IPlatformSurface surface) => Surface = surface;

        internal global::WpfNt.Platform.Windowing.IPlatformSurface Surface { get; }

        /// <summary>Gets or sets whether the platform window applies the root visual's opacity (the walk ignores it).</summary>
        internal bool OpacityByWindow
        {
            get => System.Threading.Volatile.Read(ref _opacityByWindow);
            set => System.Threading.Volatile.Write(ref _opacityByWindow, value);
        }

        private bool _opacityByWindow;
    }

    /// <summary>
    /// A window's composition target (milcore's <c>CSlaveHWndRenderTarget</c>): renders the tree into a back buffer the
    /// size of the client area and presents it to the platform surface.
    /// </summary>
    internal sealed class WindowRenderTargetResource : RenderTargetResource
    {
        private Partition _partition;
        private PlatformSurfaceReference _surface;
        private byte[] _pixels;
        private RenderSurface _renderSurface;

        /// <summary>The back buffer's bytes of the current frame (<see cref="_pixels"/> may be larger, <see cref="BackBuffer"/>).</summary>
        private Span<byte> Frame
        {
            get
            {
                // Brings them back when the GPU has them.
                _ = _renderSurface.Texels;
                return _pixels.AsSpan(0, _renderSurface.Stride * _renderSurface.Height);
            }
        }

        /// <summary>The back buffer as SDM's bitmap, while SDM's GPU package is on and may keep the frame there, else null.</summary>
        private System.Drawing.Bitmap _bitmap;

        /// <summary>Whether the last frame was shown from the GPU: the window has no older one in memory to change a part of.</summary>
        private bool _shownFromGpu;

        /// <summary>
        /// Whether the next frame is shown even if nothing in it changed: the window asked for one (it was exposed), as it
        /// has none in memory after one from the GPU.
        /// </summary>
        private bool _presentNext;

        /// <summary>
        /// Makes the surface over the back buffer. While SDM's GPU package is on and the window can show frames from the
        /// GPU, the frame may stay there (<see cref="RenderSurface.Open(System.Drawing.Rectangle)"/>).
        /// </summary>
        private unsafe void CreateSurface()
        {
            _bitmap?.Dispose();
            _bitmap = null;
            if (Acceleration.IsOn && _surface.Surface is global::WpfNt.Platform.Windowing.IPlatformGpuSurface)
            {
                _bitmap = new System.Drawing.Bitmap(_width, _height, _width * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, 0));

                // A window shows it: the pixels need not be in memory after a drawing.
                System.Drawing.Imaging.WindowPresenter.CanPresent(_bitmap);
                _renderSurface = new RenderSurface(_pixels, _bitmap, _width * 4);
                return;
            }

            _renderSurface = new RenderSurface(_pixels, _width, _height, _width * 4);
        }

        /// <summary>
        /// A back buffer of at least <paramref name="bytes"/> bytes for a new size: the one there is while it is large
        /// enough and not more than twice too large, else a new one with an eighth more room. A resize drag changes the
        /// size with every step: a new buffer per frame was 8 MB at 1920x1080 (15 MB at 2560x1440) allocated and
        /// cleared by the composition thread per step, and collections of the large object heap.
        /// </summary>
        private byte[] BackBuffer(int bytes)
        {
            if (_pixels is { } kept && kept.Length >= bytes && kept.Length / 2 <= bytes)
            {
                return kept;
            }

            int capacity = _pixels is null ? bytes : (int)Math.Min(Array.MaxLength, bytes + ((long)bytes / 8));
            return GC.AllocateArray<byte>(capacity, pinned: true);
        }
        private int _width;
        private int _height;
        private bool _enabled = true;

        internal WindowRenderTargetResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (command)
            {
                case MILCMD.MilCmdHwndTargetCreate:
                {
                    var cmd = (DUCE.MILCMD_HWNDTARGET_CREATE*)data;
                    // With the reference that PlatformWindowTarget took for the command.
                    _surface = NativeObject.FromPointer<PlatformSurfaceReference>((IntPtr)(long)cmd->hwnd);
                    s_bySurface.AddOrUpdate(_surface.Surface, this);
                    _width = (int)cmd->width;
                    _height = (int)cmd->height;
                    ClearColor = cmd->clearColor;
                    _partition = partition;
                    partition.AddTarget(this);
                    break;
                }

                case MILCMD.MilCmdTargetUpdateWindowSettings:
                {
                    var cmd = (DUCE.MILCMD_TARGET_UPDATEWINDOWSETTINGS*)data;
                    _width = Math.Max(0, cmd->windowRect.right - cmd->windowRect.left);
                    _height = Math.Max(0, cmd->windowRect.bottom - cmd->windowRect.top);
                    _enabled = cmd->renderingEnabled != 0;
                    _presentNext = true;
                    break;
                }

                default:
                    ProcessTargetCommand(command, data);
                    break;
            }
        }

        internal override void Render() => Render(System.Array.Empty<ServerResource>(), redrawAll: true);

        /// <summary>Whether windows redraw only what changed (<c>WPFNT_DIRTY_REGIONS=0</c> turns it off).</summary>
        private static readonly bool s_dirtyRegions = Environment.GetEnvironmentVariable("WPFNT_DIRTY_REGIONS") != "0";

        /// <summary>Whether every partial frame is checked against a whole redraw (<c>WPFNT_DIRTY_REGIONS_VERIFY=1</c>, tests).</summary>
        internal static bool VerifyDirtyRegions { get; set; } = Environment.GetEnvironmentVariable("WPFNT_DIRTY_REGIONS_VERIFY") == "1";

        /// <summary>Gets the number of partial frames that differed from a whole redraw (verification mode).</summary>
        internal static int VerifyFailures { get; private set; }

        private VisualResource _lastRoot;
        private MilColorF _lastClear;

        /// <summary>
        /// Renders the window: the whole client area the first time, after a resize or when asked, otherwise only the
        /// areas whose content changed (milcore's dirty regions, <c>CDirtyRegion2</c>): the visuals the changed resources
        /// reach (<see cref="DirtyRegions"/>) are redrawn where they were and where they are, the rest of the back
        /// buffer is kept.
        /// </summary>
        internal override void Render(System.Collections.Generic.IReadOnlyCollection<ServerResource> changed, bool redrawAll)
        {
            // A copy of the frame (TryCopyFrame) waits for the frame being drawn; nobody else takes the lock.
            lock (_frameLock)
            {
                RenderFrame(changed, redrawAll);
            }
        }

        // The back buffer of each window surface, for pictures of what the windows show (the MCP agent, docs/MCP.md).
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<global::WpfNt.Platform.Windowing.IPlatformSurface, WindowRenderTargetResource> s_bySurface = new();

        private readonly object _frameLock = new();

        /// <summary>
        /// Copies the frame last rendered and presented to <paramref name="surface"/>: premultiplied BGRA, 4 bytes per
        /// pixel, rows without padding. False when the surface has no target or nothing was rendered yet. Any thread.
        /// </summary>
        internal static bool TryCopyFrame(global::WpfNt.Platform.Windowing.IPlatformSurface surface, out byte[] pixels, out int width, out int height)
        {
            pixels = null;
            width = height = 0;
            if (surface is null || !s_bySurface.TryGetValue(surface, out WindowRenderTargetResource target))
            {
                return false;
            }

            lock (target._frameLock)
            {
                RenderSurface frame = target._renderSurface;
                if (frame is null || target._pixels is null || target._redrawNext || frame.Width <= 0 || frame.Height <= 0)
                {
                    return false;
                }

                width = frame.Width;
                height = frame.Height;
                _ = target.Frame;
                pixels = new byte[width * height * 4];
                for (int y = 0; y < height; y++)
                {
                    Buffer.BlockCopy(target._pixels, y * frame.Stride, pixels, y * width * 4, width * 4);
                }

                return true;
            }
        }

        private void RenderFrame(System.Collections.Generic.IReadOnlyCollection<ServerResource> changed, bool redrawAll)
        {
            if (_surface is null || !_enabled || _width <= 0 || _height <= 0)
            {
                // The changes of the frames not rendered are not tracked: the next frame is drawn whole.
                _redrawNext = true;
                _skipped = true;
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.WindowNotRendered, "window not rendered");
                return;
            }

            bool resized = _renderSurface is null || _renderSurface.Width != _width || _renderSurface.Height != _height;
            if (Root is null && _lastRoot is null && !resized && !_redrawNext && !redrawAll && ClearColor.Equals(_lastClear))
            {
                // A target without content (a closed popup's, until its deletion arrives) shows its clear color: drawn
                // once, not again with every frame of the other windows.
                return;
            }

            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            int stride = _width * 4;
            global::WpfNt.Platform.Diagnostics.FullFrameReason? reason = WholeFrameReason(redrawAll, resized);
            bool full = reason is not null;
            if (resized)
            {
                _pixels = BackBuffer(stride * _height);
                CreateSurface();
            }
            else if (_bitmap is null == Acceleration.IsOn && _surface.Surface is global::WpfNt.Platform.Windowing.IPlatformGpuSurface)
            {
                // The package was turned on or off: the same pixels, back in memory.
                _ = Frame;
                CreateSurface();
            }

            _skipped = false;

            // Until this frame is complete, a failure leaves the back buffer undefined.
            _redrawNext = true;
            _lastRoot = Root;
            _lastClear = ClearColor;
            uint clear = ColorConversion.ToPremultipliedBgra(ClearColor, 1.0);
            _renderSurface.Clip = null;
            var walker = new RenderWalker(_renderSurface) { Multisample3D = true, TrackUses = true, IgnoreAlphaOf = WindowVisual, Caches = _regions.Caches, Glass = new GlassScene(Root, _width, _height, clear) { IsWindow = true } };
            System.Collections.Generic.List<System.Drawing.Rectangle> damage = null;
            bool scrolls = false;
            if (Root is not null)
            {
                // The damage pass also records where every visual is now, for the next frame. The GPU draws what a scroll
                // uncovers, and moves the rest: a scroll layer in memory would only cost copies.
                _regions.NoLayer = _renderSurface.OnGpu;
                _regions.Collect(walker, Root, full ? null : changed, _width, _height);
                damage = _regions.Rectangles;
                scrolls = _regions.Scrolls;
            }

            if (!full && Root is not null)
            {
                PrepareRectangles(damage);
            }

            long damaged = System.Diagnostics.Stopwatch.GetTimestamp();
            long area = (long)_width * _height;
            long redrawn = 0, layerPixels = 0;
            if (full || Root is null || DirtyRegions.Area(_toDraw) * 2 > area)
            {
                full = true;
                if (scrolls || _regions.ScrollRejected)
                {
                    global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordScrollCandidate(shifted: false);
                }

                scrolls = false;
                reason ??= Root is null ? global::WpfNt.Platform.Diagnostics.FullFrameReason.NoRoot : global::WpfNt.Platform.Diagnostics.FullFrameReason.Large;
                global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordFullFrame(reason.Value);
                var whole = new System.Drawing.Rectangle(0, 0, _width, _height);
                if (_renderSurface.Open(whole))
                {
                    // One walk: the GPU works while it goes on.
                    _renderSurface.Clear(whole, clear);
                    if (Root is not null)
                    {
                        walker.RenderVisual(Root, Matrix.Identity, 1.0);
                    }
                }
                else if (Root is null || !RenderBands(walker, clear))
                {
                    System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Frame).Fill(clear);
                    if (Root is not null)
                    {
                        walker.RenderVisual(Root, Matrix.Identity, 1.0);
                    }
                }
                else if (VerifyDirtyRegions)
                {
                    // Verification mode: the bands drawn on several threads must equal one walk over the frame.
                    Verify(clear);
                }

                redrawn = area;
            }
            else
            {
                bool gpu = false;
                if (_toDraw.Count > 0)
                {
                    System.Drawing.Rectangle all = _toDraw[0];
                    foreach (System.Drawing.Rectangle rect in _toDraw)
                    {
                        all = System.Drawing.Rectangle.Union(all, rect);
                    }

                    gpu = _renderSurface.Open(all);
                }

                Span<uint> pixels = _renderSurface.OnGpu ? default : System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Frame);
                if (scrolls || _regions.ScrollRejected)
                {
                    global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordScrollCandidate(scrolls);
                }

                if (scrolls)
                {
                    // Scrolling: the pixels that stay visible move; what the move uncovered is in the damage, or copied
                    // from the scroll layer that holds it (what is drawn over it is in the damage).
                    if (!_renderSurface.TryMove(_regions.ScrollSource, _regions.ScrollX, _regions.ScrollY))
                    {
                        pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Frame);
                        Shift(pixels, _regions.ScrollSource, _regions.ScrollX, _regions.ScrollY);
                    }

                    ScrolledFrames++;
                    if (_regions.LayerCopies.Count > 0)
                    {
                        pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Frame);
                        long copied = 0;
                        foreach (System.Drawing.Rectangle copy in _regions.LayerCopies)
                        {
                            _regions.Layer.CopyTo(pixels, _width, copy);
                            copied += (long)copy.Width * copy.Height;
                        }

                        LayerFrames++;
                        layerPixels = copied;
                        global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordScrollLayerCopy(copied);
                    }
                }

                _drawn.Clear();
                bool precomputed = false;
                foreach (System.Drawing.Rectangle dirty in _toDraw)
                {
                    if (!gpu && BandCount(dirty.Width, dirty.Height, 48) is int count && count >= 2)
                    {
                        // A large rectangle (a strip a scroll uncovers, a view fading in): its rows in bands on several
                        // threads, each drawn as a rectangle of its own (rows are rasterized independently; each band is
                        // drawn from further left where its rows need it).
                        if (!precomputed)
                        {
                            walker.PrecomputeBounds(Root);
                            precomputed = true;
                        }

                        EnsureBandSurfaces(count);
                        var bands = new System.Drawing.Rectangle[count];
                        RenderSurface[] surfaces = _bandSurfaces;
                        VisualResource root = Root, windowVisual = WindowVisual;
                        BitmapCacheStore caches = _regions.Caches;

                        // A band is drawn from further left when its rows need it: the area reaches the left side.
                        using var shared = new SharedDrawings(System.Drawing.Rectangle.FromLTRB(0, dirty.Top, dirty.Right, dirty.Bottom));
                        System.Threading.Tasks.Parallel.For(0, count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = count }, i =>
                        {
                            int top = dirty.Top + (int)((long)dirty.Height * i / count), bottom = dirty.Top + (int)((long)dirty.Height * (i + 1) / count);
                            var bandWalker = new RenderWalker(surfaces[i], walker) { Multisample3D = true, TrackUses = true, IgnoreAlphaOf = windowVisual, Caches = caches, Shared = shared, Glass = walker.Glass };
                            bands[i] = DrawRectangle(surfaces[i], bandWalker, root, System.Drawing.Rectangle.FromLTRB(dirty.Left, top, dirty.Right, bottom), clear);
                        });

                        foreach (System.Drawing.Rectangle band in bands)
                        {
                            _drawn.Add(band);
                            redrawn += (long)band.Width * band.Height;
                        }

                        continue;
                    }

                    System.Drawing.Rectangle rect = DrawRectangle(_renderSurface, walker, Root, dirty, clear);
                    _drawn.Add(rect);
                    redrawn += (long)rect.Width * rect.Height;
                }

                if (VerifyDirtyRegions && !_renderSurface.OnGpu && (damage.Count > 0 || scrolls) && !Verify(clear))
                {
                    // The whole redraw was copied in: present it whole.
                    full = true;
                    reason = global::WpfNt.Platform.Diagnostics.FullFrameReason.Untracked;
                }
            }

            _redrawNext = false;
            _regions.Caches.Sweep();
            if (_regions.Layer is { } layer && Root is not null && !_regions.LayerFresh)
            {
                // The frame is complete: what the viewport shows of the content goes into the scroll layer where it
                // is not painted (the strip just drawn, the viewport of a new layer).
                long taken = layer.Absorb(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(Frame), _width, _regions.LayerOver);
                if (taken > 0 && DirtyRegions.TraceScroll)
                {
                    global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll layer: took {taken} px from the frame, complete {layer.IsComplete}");
                }
            }

            if (global::WpfNt.Platform.Diagnostics.RenderStatistics.TraceRender)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT render: window {_id} {_width}x{_height} root={(Root is null ? "null" : Count(Root).ToString())} {(full ? $"full ({reason})" : $"{_drawn.Count} rects, {redrawn} px")}{(scrolls ? $", scroll {_regions.ScrollSource} by ({_regions.ScrollX}, {_regions.ScrollY}){(_regions.LayerCopies.Count > 0 ? $", {_regions.LayerCopies.Count} from the layer" : "")}" : "")}, damage {(damaged - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms, draw {(System.Diagnostics.Stopwatch.GetTimestamp() - damaged) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
            }

            if (Environment.GetEnvironmentVariable("WPFNT_DUMP_FRAMES") is { Length: > 0 } dumpDirectory)
            {
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dumpDirectory, $"frame{s_frame++:D4}-{_width}x{_height}.bgra"), Frame.ToArray());
            }

            long rendered = System.Diagnostics.Stopwatch.GetTimestamp();
            bool presented = false;
            bool again = _presentNext && _bitmap is not null;
            _presentNext = false;
            if (!full && redrawn == 0 && !scrolls && !again)
            {
                // Nothing on screen changed (a resource no visual draws): no frame.
                return;
            }

            if (_bitmap is not null && _surface.Surface is global::WpfNt.Platform.Windowing.IPlatformGpuSurface surface && System.Drawing.Imaging.WindowPresenter.CanPresent(_bitmap))
            {
                System.Drawing.Imaging.PresentResult result = surface.Present(_bitmap);
                if (result == System.Drawing.Imaging.PresentResult.PixelsLost)
                {
                    // The GPU failed with the only copy of the pixels: the frame is drawn again, in memory.
                    _shownFromGpu = true;
                    RenderFrame(changed, redrawAll: true);
                    return;
                }

                presented = result != System.Drawing.Imaging.PresentResult.InMemory;
                _shownFromGpu |= presented;
            }

            if (presented)
            {
                // SDM showed it: nothing was copied to memory.
            }
            else if (full || _shownFromGpu || again)
            {
                _shownFromGpu = false;
                _surface.Surface.Present(Frame, _width, _height, stride, ReadOnlySpan<global::WpfNt.Platform.PixelRect>.Empty);
            }
            else
            {
                // Partial presentation: the surface updates only what changed (the pixels hold the whole frame): the
                // redrawn rectangles and, when scrolling, where the shifted pixels landed and what the scroll layer gave.
                int copies = scrolls ? _regions.LayerCopies.Count : 0;
                int count = _drawn.Count + (scrolls ? 1 : 0) + copies;
                if (_presentRects.Length < count)
                {
                    _presentRects = new global::WpfNt.Platform.PixelRect[Math.Max(count, 8)];
                }

                for (int i = 0; i < _drawn.Count; i++)
                {
                    _presentRects[i] = new global::WpfNt.Platform.PixelRect(_drawn[i].X, _drawn[i].Y, _drawn[i].Width, _drawn[i].Height);
                }

                if (scrolls)
                {
                    System.Drawing.Rectangle moved = _regions.ScrollDestination;
                    _presentRects[_drawn.Count] = new global::WpfNt.Platform.PixelRect(moved.X, moved.Y, moved.Width, moved.Height);
                    for (int i = 0; i < copies; i++)
                    {
                        System.Drawing.Rectangle copy = _regions.LayerCopies[i];
                        _presentRects[_drawn.Count + 1 + i] = new global::WpfNt.Platform.PixelRect(copy.X, copy.Y, copy.Width, copy.Height);
                    }
                }


                _surface.Surface.Present(Frame, _width, _height, stride, _presentRects.AsSpan(0, count));
            }

            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordRenderAllocations(GC.GetAllocatedBytesForCurrentThread() - allocated);
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordFrame(rendered - start, System.Diagnostics.Stopwatch.GetTimestamp() - rendered, redrawn, area, full);
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordFrameDetail(new global::WpfNt.Platform.Diagnostics.FrameRecord(
                System.Diagnostics.Stopwatch.GetTimestamp(), _id, _width, _height, redrawn, full ? reason ?? global::WpfNt.Platform.Diagnostics.FullFrameReason.Untracked : null, scrolls, layerPixels, rendered - start));
        }

        private static int s_nextId;

        /// <summary>The target's number in frame records and traces.</summary>
        private readonly int _id = System.Threading.Interlocked.Increment(ref s_nextId);

        /// <summary>Whether the last frame was not rendered (a hidden or minimized window).</summary>
        private bool _skipped;

        // Why the frame is drawn whole before its damage is known, or null (the damage decides).
        private global::WpfNt.Platform.Diagnostics.FullFrameReason? WholeFrameReason(bool redrawAll, bool resized)
        {
            if (Root is null && _lastRoot is not null)
            {
                return global::WpfNt.Platform.Diagnostics.FullFrameReason.NoRoot;
            }

            if (_renderSurface is null)
            {
                return global::WpfNt.Platform.Diagnostics.FullFrameReason.First;
            }

            if (resized)
            {
                return global::WpfNt.Platform.Diagnostics.FullFrameReason.Resized;
            }

            if (_redrawNext)
            {
                return _skipped ? global::WpfNt.Platform.Diagnostics.FullFrameReason.Skipped : global::WpfNt.Platform.Diagnostics.FullFrameReason.Untracked;
            }

            if (redrawAll)
            {
                return global::WpfNt.Platform.Diagnostics.FullFrameReason.Requested;
            }

            return !s_dirtyRegions || Root != _lastRoot || !ClearColor.Equals(_lastClear) ? global::WpfNt.Platform.Diagnostics.FullFrameReason.Untracked : null;
        }

        /// <summary>Gets the number of frames that copied pixels from a scroll layer.</summary>
        internal static int LayerFrames { get; private set; }

        /// <summary>Gets the number of scroll layer bands painted.</summary>
        internal static int LayerBands { get; private set; }

        /// <summary>The window-sized buffer scroll layer bands are drawn in (kept while the window has a layer).</summary>
        private byte[] _scratch;
        private RenderSurface _scratchSurface;

        private void ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease kind, string reason)
        {
            _regions.ReleaseLayer(kind, reason);
            _scratch = null;
            _scratchSurface = null;
        }

        /// <summary>Gets whether the window's scroll layer has parts to paint (composition thread).</summary>
        internal bool HasIdleWork => _regions.Layer is { IsComplete: false };

        /// <summary>
        /// Gets when the scroll layer may be painted (a Stopwatch timestamp), or 0 when it is complete: at once (bands are
        /// small, about 2 ms, so a frame that comes meanwhile waits little; waiting for the content to be still first
        /// left a fling's layer unpainted ahead of it).
        /// </summary>
        internal long IdleWorkDue => HasIdleWork ? 1 : 0;

        /// <summary>Gets whether the window keeps a scroll layer (released when it expires: <see cref="ReleaseExpired"/>).</summary>
        internal bool HasLayer => _regions.Layer is not null;

        /// <summary>Releases the scroll layer if it outlived its last scroll (composition thread).</summary>
        internal void ReleaseExpired()
        {
            if (_regions.Layer is { } layer && layer.Expired(System.Diagnostics.Stopwatch.GetTimestamp()))
            {
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.Expired, $"expired, {(System.Diagnostics.Stopwatch.GetTimestamp() - _regions.Layer.LastScroll) / (double)System.Diagnostics.Stopwatch.Frequency:0.0} s after the last scroll");
            }
        }

        /// <summary>
        /// Paints the next band of the window's scroll layer (composition thread, idle): the scrolled content drawn as if
        /// scrolled into the viewport, with what is behind it, into the scratch buffer, and copied into the layer. Returns
        /// whether more remains. A layer that expired is released.
        /// </summary>
        internal bool PaintIdle(long budgetTicks)
        {
            ScrollLayer layer = _regions.Layer;
            if (layer is null || Root is null || _renderSurface is null || !_enabled)
            {
                return false;
            }

            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (layer.Expired(start))
            {
                ReleaseLayer(global::WpfNt.Platform.Diagnostics.ScrollLayerRelease.Expired, $"expired, {(System.Diagnostics.Stopwatch.GetTimestamp() - _regions.Layer.LastScroll) / (double)System.Diagnostics.Stopwatch.Frequency:0.0} s after the last scroll");
                return false;
            }

            if (!layer.NextBand(budgetTicks, out System.Drawing.Rectangle band))
            {
                // Everything painted: the scratch buffer is not needed until something changes.
                _scratch = null;
                _scratchSurface = null;
                return false;
            }

            if (_scratchSurface is null || _scratchSurface.Width != _width || _scratchSurface.Height != _height)
            {
                _scratch = GC.AllocateArray<byte>(_width * 4 * _height, pinned: true);
                _scratchSurface = new RenderSurface(_scratch, _width, _height, _width * 4);
            }

            System.Drawing.Point shift = layer.BandShift(band, out System.Drawing.Point at);
            var target = new System.Drawing.Rectangle(at, band.Size);
            Span<uint> pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(_scratch.AsSpan());
            uint clear = ColorConversion.ToPremultipliedBgra(ClearColor, 1.0);
            System.Drawing.Rectangle rect = target;
            for (int attempt = 0; ; attempt++)
            {
                for (int y = rect.Top; y < rect.Bottom; y++)
                {
                    pixels.Slice((y * _width) + rect.Left, rect.Width).Fill(clear);
                }

                var walker = new RenderWalker(_scratchSurface)
                {
                    Multisample3D = true,
                    TrackUses = true,
                    IgnoreAlphaOf = WindowVisual,
                    Caches = _regions.Caches,
                    Glass = new GlassScene(Root, _width, _height, clear),
                    ShiftParent = layer.Parent,
                    ShiftBy = new Matrix(1, 0, 0, 1, shift.X, shift.Y),
                    ShiftStatic = layer.Static,
                };
                _scratchSurface.Clip = _scratchSurface.IntersectClip(DirtyRegions.Polygon(rect));
                _scratchSurface.EdgeNeeded = int.MaxValue;
                _scratchSurface.TrackEdges = !s_noEdge;
                walker.RenderVisual(Root, Matrix.Identity, 1.0);
                _scratchSurface.TrackEdges = false;
                _scratchSurface.Clip = null;
                int needed = _scratchSurface.EdgeNeeded;
                if (needed >= rect.Left)
                {
                    break;
                }

                // Text outlines WPF NT rasterizes itself cross the band's left side: drawn from further left, as frames are.
                rect = System.Drawing.Rectangle.FromLTRB(attempt >= 2 ? 0 : Math.Max(0, needed), rect.Top, rect.Right, rect.Bottom);
            }

            long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            layer.Store(pixels, _width, band, at, ticks);
            LayerBands++;
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordScrollLayerBand(ticks, (long)band.Width * band.Height);
            if (DirtyRegions.TraceScroll)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT scroll layer: band {band} drawn at {at} (shift {shift.X}, {shift.Y}, from x {rect.Left}) in {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms, complete {layer.IsComplete}");
            }

            return !layer.IsComplete;
        }

        // The window's own visual (the root's child) when the platform window shows its opacity.
        private VisualResource WindowVisual => _surface is { OpacityByWindow: true } && Root is { Children.Count: > 0 } root ? root.Children[0] : null;

        private static readonly bool s_noEdge = Environment.GetEnvironmentVariable("WPFNT_DIRTY_EDGES") == "0";

        private readonly DirtyRegions _regions = new();

        /// <summary>The rectangles drawn in the frame: the dirty ones (from further left where text crossed their left side).</summary>
        private readonly System.Collections.Generic.List<System.Drawing.Rectangle> _drawn = new();

        /// <summary>The rectangles a partial frame draws: the damage, merged.</summary>
        private readonly System.Collections.Generic.List<System.Drawing.Rectangle> _toDraw = new();

        /// <summary>
        /// The rectangles to draw for the damage. Rectangles that overlap are drawn as one when their union is no larger
        /// than both: every rectangle walks the whole tree, and their overlap would be drawn twice. (SDM's rasterizer
        /// accumulates coverage in fixed point since SDM 2f6c71e2, so a rectangle cut through a slanted or curved edge
        /// draws the pixels of a whole redraw; it is no longer drawn from further left.)
        /// </summary>
        private void PrepareRectangles(System.Collections.Generic.List<System.Drawing.Rectangle> damage)
        {
            _toDraw.Clear();
            _toDraw.AddRange(damage);
            for (bool merged = true; merged && _toDraw.Count > 1;)
            {
                merged = false;
                for (int i = 0; i < _toDraw.Count && !merged; i++)
                {
                    for (int j = i + 1; j < _toDraw.Count; j++)
                    {
                        System.Drawing.Rectangle a = _toDraw[i], b = _toDraw[j];
                        System.Drawing.Rectangle union = System.Drawing.Rectangle.Union(a, b);
                        if ((long)union.Width * union.Height <= ((long)a.Width * a.Height) + ((long)b.Width * b.Height))
                        {
                            _toDraw[i] = union;
                            _toDraw.RemoveAt(j);
                            merged = true;
                            break;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// The threads a whole frame is drawn with (<c>WPFNT_RENDER_THREADS</c>; default: the processors, at most 8; 1 draws
        /// on the composition thread alone).
        /// </summary>
        internal static int RenderThreads { get; set; } = Environment.GetEnvironmentVariable("WPFNT_RENDER_THREADS") is { } threads && int.TryParse(threads, out int count) && count > 0
            ? count
            : Math.Clamp(Environment.ProcessorCount, 1, 8);

        /// <summary>Gets the number of whole frames drawn in bands on several threads (tests, tracing).</summary>
        internal static int BandedFrames { get; private set; }

        /// <summary>The bands' surfaces over the back buffer (each has its own compositor and clip).</summary>
        private RenderSurface[] _bandSurfaces;

        /// <summary>
        /// Draws a whole frame in horizontal bands on several threads (the composition thread and the thread pool): each
        /// band walks the tree clipped to its rows, as a dirty rectangle of the window's width is drawn (the rasterizers
        /// draw rows independently, so the pixels are those of one walk; <c>WPFNT_DIRTY_REGIONS_VERIFY=1</c> compares).
        /// The culling bounds are computed first, once, and the bands only read them. False when the frame is too small
        /// to gain from it or one thread is asked for (nothing drawn).
        /// </summary>
        private bool RenderBands(RenderWalker walker, uint clear)
        {
            int count = BandCount(_width, _height, 64);
            if (count < 2)
            {
                return false;
            }

            EnsureBandSurfaces(count);

            walker.PrecomputeBounds(Root);
            VisualResource root = Root, windowVisual = WindowVisual;
            BitmapCacheStore caches = _regions.Caches;
            byte[] pixels = _pixels;
            int width = _width, height = _height;
            RenderSurface[] surfaces = _bandSurfaces;
            using var shared = new SharedDrawings(new System.Drawing.Rectangle(0, 0, width, height));
            System.Threading.Tasks.Parallel.For(0, count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = count }, i =>
            {
                int top = (int)((long)height * i / count), bottom = (int)((long)height * (i + 1) / count);
                System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels.AsSpan(top * width * 4, (bottom - top) * width * 4)).Fill(clear);
                RenderSurface surface = surfaces[i];
                surface.Clip = null;
                surface.Clip = surface.IntersectClip(DirtyRegions.Polygon(new System.Drawing.Rectangle(0, top, width, bottom - top)));
                new RenderWalker(surface, walker) { Multisample3D = true, TrackUses = true, IgnoreAlphaOf = windowVisual, Caches = caches, Shared = shared, Glass = walker.Glass }.RenderVisual(root, Matrix.Identity, 1.0);
                surface.Clip = null;
            });

            BandedFrames++;
            return true;
        }

        /// <summary>
        /// Draws a dirty rectangle (clears it and walks the tree clipped to it), and again from further left if text
        /// outlines WPF NT rasterizes itself cross its left side (RenderSurface.EdgeNeeded); returns the rectangle drawn.
        /// Any thread (a band of a large rectangle).
        /// </summary>
        private System.Drawing.Rectangle DrawRectangle(RenderSurface surface, RenderWalker walker, VisualResource root, System.Drawing.Rectangle dirty, uint clear)
        {
            System.Drawing.Rectangle rect = dirty;
            for (int attempt = 0; ; attempt++)
            {
                surface.Clip = null;
                surface.Clear(rect, clear);
                surface.Clip = surface.IntersectClip(DirtyRegions.Polygon(rect));
                surface.EdgeNeeded = int.MaxValue;
                surface.TrackEdges = !s_noEdge;
                walker.RenderVisual(root, Matrix.Identity, 1.0);
                surface.TrackEdges = false;
                surface.Clip = null;
                int needed = surface.EdgeNeeded;
                if (needed >= rect.Left)
                {
                    return rect;
                }

                if (DirtyRegions.TraceScroll)
                {
                    global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"  edge: {rect} needs to start at {needed} (attempt {attempt})");
                }

                rect = System.Drawing.Rectangle.FromLTRB(attempt >= 2 ? 0 : Math.Max(0, needed), rect.Top, rect.Right, rect.Bottom);
                System.Threading.Interlocked.Increment(ref s_redrawnEdges);
            }
        }

        /// <summary>
        /// The bands a rectangle is drawn in on several threads (at least <paramref name="minimumRows"/> rows and 64,000
        /// pixels each, at most <see cref="RenderThreads"/>), or 1.
        /// </summary>
        private static int BandCount(int width, int height, int minimumRows)
        {
            long area = (long)width * height;
            return (int)Math.Max(1, Math.Min(Math.Min(RenderThreads, height / minimumRows), area / 64000));
        }

        private void EnsureBandSurfaces(int count)
        {
            if (_bandSurfaces is null || _bandSurfaces.Length < count || _bandSurfaces[0].Pixels != _pixels || _bandSurfaces[0].Width != _width || _bandSurfaces[0].Height != _height)
            {
                _bandSurfaces = new RenderSurface[Math.Max(count, RenderThreads)];
                for (int i = 0; i < _bandSurfaces.Length; i++)
                {
                    _bandSurfaces[i] = new RenderSurface(_pixels, _width, _height, _width * 4);
                }
            }
        }

        private static int s_redrawnEdges;

        /// <summary>Gets the number of times a dirty rectangle was drawn again with a column on its left (tests, tracing).</summary>
        internal static int RedrawnEdges => System.Threading.Volatile.Read(ref s_redrawnEdges);
        private global::WpfNt.Platform.PixelRect[] _presentRects = new global::WpfNt.Platform.PixelRect[8];

        /// <summary>Moves the pixels of <paramref name="source"/> by whole pixels (inside the back buffer; rows in the order that keeps them intact).</summary>
        private void Shift(Span<uint> pixels, System.Drawing.Rectangle source, int dx, int dy)
        {
            int width = source.Width;
            if (dy > 0)
            {
                for (int y = source.Bottom - 1; y >= source.Top; y--)
                {
                    pixels.Slice((y * _width) + source.Left, width).CopyTo(pixels.Slice(((y + dy) * _width) + source.Left + dx, width));
                }
            }
            else
            {
                for (int y = source.Top; y < source.Bottom; y++)
                {
                    pixels.Slice((y * _width) + source.Left, width).CopyTo(pixels.Slice(((y + dy) * _width) + source.Left + dx, width));
                }
            }
        }

        /// <summary>Whether the next frame must be drawn whole (the changes since the last one were not tracked).</summary>
        private bool _redrawNext = true;

        /// <summary>Gets the number of frames that scrolled (shifted pixels instead of drawing them).</summary>
        internal static int ScrolledFrames { get; private set; }

        /// <summary>Gets the number of partial frames verification mode compared with a whole redraw.</summary>
        internal static int VerifiedFrames { get; private set; }

        // Verification mode: the frame drawn whole into another buffer must equal the partial frame, exactly. Returns
        // whether it did; if not, the whole redraw replaces it.
        private bool Verify(uint clear)
        {
            VerifiedFrames++;
            byte[] reference = GC.AllocateArray<byte>(Frame.Length, pinned: true);
            System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(reference.AsSpan()).Fill(clear);
            // The whole redraw composites the same bitmap caches (WPF renders cached content as a bitmap, too).
            new RenderWalker(new RenderSurface(reference, _width, _height, _width * 4)) { Multisample3D = true, IgnoreAlphaOf = WindowVisual, Caches = _regions.Caches, Glass = new GlassScene(Root, _width, _height, clear) }.RenderVisual(Root, Matrix.Identity, 1.0);
            int differing = 0, first = -1, maxDifference = 0;
            for (int i = 0; i < reference.Length; i++)
            {
                if (reference[i] != _pixels[i])
                {
                    differing++;
                    maxDifference = Math.Max(maxDifference, Math.Abs(reference[i] - _pixels[i]));
                    if (first < 0)
                    {
                        first = i / 4;
                    }
                }
            }

            if (differing == 0)
            {
                return true;
            }

            VerifyFailures++;
            if (Environment.GetEnvironmentVariable("WPFNT_DUMP_FRAMES") is { Length: > 0 } dump)
            {
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dump, $"verify{VerifyFailures:D3}-partial-{_width}x{_height}.bgra"), Frame.ToArray());
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dump, $"verify{VerifyFailures:D3}-whole-{_width}x{_height}.bgra"), reference);
            }

            global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT dirty regions: {differing} bytes differ from a whole redraw (by up to {maxDifference}), first at ({first % _width}, {first / _width}).");
            reference.AsSpan().CopyTo(_pixels);
            return false;
        }

        private static int s_frame;

        private static int Count(VisualResource visual)
        {
            int count = 1;
            foreach (VisualResource child in visual.Children)
            {
                count += Count(child);
            }

            return count;
        }

        protected override void OnDeleted()
        {
            _regions.Caches.Clear();
            _partition?.RemoveTarget(this);
            if (_surface is not null && s_bySurface.TryGetValue(_surface.Surface, out WindowRenderTargetResource registered) && registered == this)
            {
                s_bySurface.Remove(_surface.Surface);
            }

            _surface?.Release();
            _surface = null;

            // Resources that outlive the window name this one for a while (ServerResource.AddDependent and AddUser drop deleted
            // entries only as their sets grow): the frame, megabytes for a large window, goes now.
            lock (_frameLock)
            {
                _bitmap?.Dispose();
                _bitmap = null;
                _pixels = null;
                _renderSurface = null;
                _bandSurfaces = null;
            }
        }
    }
}
