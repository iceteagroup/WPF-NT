// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Drawing.Engine.Raster;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Geometry;
using MS.Internal.WpfNt.Rendering;
using HintingMode = System.Drawing.Engine.Text.OpenType.Hinting.HintingMode;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Walks a composition tree and draws it (the counterpart of milcore's render pass and drawing context).
    /// </summary>
    internal sealed partial class RenderWalker
    {
        /// <summary>Flattening tolerance in device pixels.</summary>
        private const double Tolerance = 0.2;

        /// <summary>The deepest nesting of offscreen renderings (visual brushes showing visual brushes, ...).</summary>
        private const int MaxDepth = 8;

        private RenderSurface _surface;

        /// <summary>The surface the walker was made for (<see cref="_surface"/> is a layer's or a cache's while one is drawn).</summary>
        private readonly RenderSurface _target;
        private readonly Stack<State> _stack = new();

        /// <summary>The active pixel-snapping frame (guidelines), or null when nothing snaps.</summary>
        private SnappingFrame _snap;
        private readonly int _depth;

        internal RenderWalker(RenderSurface surface)
            : this(surface, 0)
        {
        }

        private RenderWalker(RenderSurface surface, int depth)
        {
            _surface = surface;
            _target = surface;
            _depth = depth;
            _stamp = Interlocked.Increment(ref s_stamp);
            _epoch = ServerResource.ContentEpoch;
        }

        /// <summary>
        /// A walker for a band of a frame drawn on several threads (<see cref="Resources.WindowRenderTargetResource"/>):
        /// it reads the subtree bounds <paramref name="bounds"/> computed (<see cref="PrecomputeBounds"/>) and stores
        /// none, and draws cached visuals one thread at a time.
        /// </summary>
        internal RenderWalker(RenderSurface surface, RenderWalker bounds)
            : this(surface, 0)
        {
            _stamp = bounds._stamp;
            _epoch = bounds._epoch;
            _band = true;
        }

        /// <summary>Whether this walker draws a band of a frame drawn on several threads (see the constructor).</summary>
        private readonly bool _band;

        /// <summary>
        /// Gets or sets what this band shares with the others of the frame, or null (<see cref="SharedDrawings"/>). Used only
        /// for what is drawn straight onto the band's surface: a band that waits for another one then holds no lock of a
        /// bitmap cache.
        /// </summary>
        internal SharedDrawings Shared { get; init; }

        /// <summary>
        /// Computes the culling bounds of every visual of the tree that drawing can reach (before bands are drawn on
        /// several threads with this walker's bounds: they only read them).
        /// </summary>
        internal void PrecomputeBounds(VisualResource visual) => PrecomputeBounds(visual, 0);

        private void PrecomputeBounds(VisualResource visual, int depth)
        {
            SubtreeBounds(visual, depth);
            if (depth > 256)
            {
                return;
            }

            foreach (VisualResource child in visual.Children)
            {
                if (!IsHidden(child))
                {
                    PrecomputeBounds(child, depth + 1);
                }
            }
        }

        private static long s_stamp;

        /// <summary>This pass's stamp for the visuals' cached subtree bounds (<see cref="SubtreeBounds"/>).</summary>
        private readonly long _stamp;

        /// <summary>The content epoch the pass started in (<see cref="ServerResource.ContentEpoch"/>).</summary>
        private readonly long _epoch;

        private readonly record struct State(Matrix Transform, double Opacity, RasterClip Clip, SnappingFrame Snap, LayerFrame Layer = null);

        /// <summary>An open layer: drawing goes to it until it is composited back onto <see cref="Previous"/>.</summary>
        private sealed record LayerFrame(Layer Layer, RenderSurface Previous, BrushResource Mask, Rect MaskBounds, Matrix MaskTransform, EffectResource Effect, double Scale, double Opacity);

        /// <summary>Gets the current bitmap scaling mode (<c>RenderOptions.BitmapScalingMode</c>, inherited down the tree).</summary>
        internal BitmapScalingMode BitmapScalingMode { get; private set; } = BitmapScalingMode.Linear;

        /// <summary>Gets the current text rendering mode (<c>TextOptions.TextRenderingMode</c>, inherited down the tree).</summary>
        internal TextRenderingMode TextRenderingMode { get; private set; } = TextRenderingMode.Auto;

        /// <summary>
        /// Gets or sets whether 3D content is multisampled (4x): in windows, as WPF on the GPU; RenderTargetBitmap
        /// renders 3D aliased, as milcore's software path does.
        /// </summary>
        internal bool Multisample3D { get; init; }

        /// <summary>Renders into a new premultiplied surface of the given size and returns it as a texture.</summary>
        internal ImageTexture RenderToTexture(int width, int height, Action<RenderWalker> draw)
        {
            byte[] pixels = _surface.OnGpu ? null : GC.AllocateArray<byte>(checked(width * height * 4), pinned: true);
            RenderSurface surface = pixels is null ? new RenderSurface(width, height) : new RenderSurface(pixels, width, height, width * 4);
            if (_depth < MaxDepth)
            {
                var inner = new RenderWalker(surface, _depth + 1) { BitmapScalingMode = BitmapScalingMode, TextRenderingMode = TextRenderingMode, Multisample3D = Multisample3D };
                draw(inner);
            }

            return pixels is null ? ImageTexture.FromSurface(surface) : ImageTexture.FromPremultipliedBytes(pixels, width, height);
        }

        /// <summary>
        /// Renders a brush over a <paramref name="width"/> x <paramref name="height"/> pixel area (its relative units span
        /// the area, absolute units are pixels) and returns the premultiplied texels (a shader effect's sampler input).
        /// </summary>
        /// <remarks>With <paramref name="brushBounds"/>, the brush is drawn over that rectangle (its relative units span it), mapped to the area.</remarks>
        internal uint[] RenderBrushToTexels(BrushResource brush, int width, int height, Rect? brushBounds = null)
        {
            Layer layer = Layer.Rent(0, 0, width, height);
            if (_depth < MaxDepth)
            {
                var inner = new RenderWalker(layer.Surface, _depth + 1) { BitmapScalingMode = BitmapScalingMode, Multisample3D = Multisample3D };
                Rect bounds = brushBounds ?? new Rect(0, 0, width, height);
                var transform = new Matrix(width / bounds.Width, 0, 0, height / bounds.Height, -bounds.X * width / bounds.Width, -bounds.Y * height / bounds.Height);
                inner.FillWith(brush, WpfPath.Rectangle(bounds).Transformed(transform).ToPolygon(Tolerance), bounds, transform, 1);
            }

            uint[] texels = layer.Texels.ToArray();
            layer.Release();
            return texels;
        }

        /// <summary>Renders a visual's content and descendants with <paramref name="transform"/>, ignoring its own offset and transform (visual brushes).</summary>
        internal void RenderVisualContent(VisualResource visual, Matrix transform, double opacity) => RenderVisual(visual, transform, opacity, applyOwnTransform: false);

        internal void RenderVisual(VisualResource visual, Matrix parentTransform, double parentOpacity) => RenderVisual(visual, parentTransform, parentOpacity, applyOwnTransform: true);

        /// <summary>Gets or sets a visual whose own opacity is not drawn (a window whose platform window shows it).</summary>
        internal VisualResource IgnoreAlphaOf { get; set; }

        /// <summary>Whether a visual draws nothing (hidden and collapsed elements have opacity 0; <see cref="IgnoreAlphaOf"/> draws).</summary>
        private bool IsHidden(VisualResource visual) => visual.Alpha <= 0 && visual != IgnoreAlphaOf;

        private void RenderVisual(VisualResource visual, Matrix parentTransform, double parentOpacity, bool applyOwnTransform)
        {
            if (!TrackUses)
            {
                RenderVisualCore(visual, parentTransform, parentOpacity, applyOwnTransform);
                return;
            }

            // Dirty regions: the resources looked up while this visual draws record it as a user.
            VisualResource previous = Channel.SetUser(visual);
            try
            {
                RenderVisualCore(visual, parentTransform, parentOpacity, applyOwnTransform);
            }
            finally
            {
                Channel.SetUser(previous);
            }
        }

        /// <summary>
        /// Gets or sets whether the resources visuals look up while drawing are recorded (<see cref="ServerResource.GetUsers"/>):
        /// windows, which redraw only what changed.
        /// </summary>
        internal bool TrackUses { get; init; }

        /// <summary>
        /// Gets or sets the visual whose children are drawn moved by <see cref="ShiftBy"/> (a band of a scroll layer: the
        /// scrolled content drawn as if scrolled into the viewport); nothing is drawn after them (what is over the
        /// content). Children in <see cref="ShiftStatic"/> are drawn where they are, before the moved ones only.
        /// </summary>
        internal VisualResource ShiftParent { get; init; }

        internal Matrix ShiftBy { get; init; }

        internal ICollection<VisualResource> ShiftStatic { get; init; }

        /// <summary>Whether the children of <see cref="ShiftParent"/> were drawn (nothing more is).</summary>
        private bool _stopped;

        private void RenderVisualCore(VisualResource visual, Matrix parentTransform, double parentOpacity, bool applyOwnTransform)
        {
            if (_stopped || visual == _stopAt)
            {
                // What is behind a pane of glass ends at the glass.
                _stopped = true;
                return;
            }

            Matrix transform = applyOwnTransform ? visual.LocalTransform * parentTransform : parentTransform;
            double alpha = applyOwnTransform && visual != IgnoreAlphaOf ? visual.Alpha : 1;
            double opacity = parentOpacity * alpha;
            if (opacity <= 0 || !IsVisible(visual, transform, applyOwnTransform ? parentTransform : null))
            {
                return;
            }

            RasterClip savedClip = _surface.Clip;
            BitmapScalingMode savedScaling = BitmapScalingMode;
            TextRenderingMode savedTextMode = TextRenderingMode;
            SnappingFrame savedSnap = _snap;
            if (visual.BitmapScalingMode is { } scaling)
            {
                BitmapScalingMode = scaling;
            }

            if (visual.TextRenderingMode is { } textMode)
            {
                TextRenderingMode = textMode;
            }

            try
            {
                RenderVisualOrCache(visual, transform, parentTransform, opacity, alpha, applyOwnTransform);
            }
            finally
            {
                _surface.Clip = savedClip;
                BitmapScalingMode = savedScaling;
                TextRenderingMode = savedTextMode;
                _snap = savedSnap;
            }
        }

        // Bands drawn on several threads: a bitmap cache is found, rendered or evicted one thread at a time (the store is
        // shared); once prepared in a frame it is valid for the other bands, which composite it in parallel (an entry's
        // pixels are only cleared and drawn again by its own visual's preparation).
        private CacheFrame PrepareCacheLocked(VisualResource visual, Matrix transform, Matrix parentTransform)
        {
            lock (Caches)
            {
                return PrepareCache(visual, transform, parentTransform);
            }
        }

        // A visual's cache, layer or body (RenderVisualCore).
        private void RenderVisualOrCache(VisualResource visual, Matrix transform, Matrix parentTransform, double opacity, double alpha, bool applyOwnTransform)
        {
            // A visual with a bitmap cache (UIElement.CacheMode) composites its cache (rendered when out of date).
            CacheFrame cache = !applyOwnTransform ? null : _band && IsCacheActive(visual) ? PrepareCacheLocked(visual, transform, parentTransform) : PrepareCache(visual, transform, parentTransform);
            if (cache is { Hidden: true })
            {
                return;
            }

            // A visual's opacity applies to what it renders as a whole (its overlapping drawings and children do not
            // show through each other), as in WPF: a translucent visual is rendered into a layer (a cache is one).
            bool groupOpacity = alpha < 1 && (visual.Children.Count > 0 || visual.Content is not null) && cache is null;
            if (visual.Effect is not null || visual.AlphaMask is not null || groupOpacity)
            {
                RenderVisualLayer(visual, transform, opacity, cache);
            }
            else if (cache is not null)
            {
                CompositeCache(cache, Matrix.Identity, opacity);
            }
            else
            {
                RenderVisualBody(visual, transform, opacity);
            }
        }

        /// <summary>
        /// Culling: whether anything of a visual's subtree can land inside the surface and its clip. Only visible
        /// subtrees are walked, so the cost of a frame follows what is on screen rather than everything in the tree (the
        /// items of a long list scrolled out of view, the parts of a document outside the viewport).
        /// </summary>
        private bool IsVisible(VisualResource visual, Matrix transform, Matrix? parentTransform)
        {
            Rect local = SubtreeBounds(visual, 0);
            if (local.IsEmpty)
            {
                return false;
            }

            if (local == BoundsCalculator.Unbounded)
            {
                return true;
            }

            if (visual.Clip is { } clip && visual.Effect is null)
            {
                local.Intersect(clip.GetBounds(Tolerance));
                if (local.IsEmpty)
                {
                    return false;
                }
            }

            Rect device = parentTransform is { } parent && IsProjected(visual) ? Rect.Transform(ToParent(visual, local), parent) : Rect.Transform(local, transform);

            // Pixel snapping moves drawings by up to half a pixel; antialiasing reaches the next pixel.
            device.Inflate(2, 2);
            return IsInClip(device);
        }

        /// <summary>
        /// Whether device bounds reach the surface and its clip: the clip's region, not only its bounds (a dirty
        /// rectangle is drawn with the window's first column, <see cref="Resources.WindowRenderTargetResource"/>).
        /// </summary>
        private bool IsInClip(Rect device)
        {
            var visible = new Rect(0, 0, _surface.Width, _surface.Height);
            RasterClip clip = _surface.Clip;
            if (clip is not null)
            {
                System.Drawing.Rectangle c = clip.Bounds;
                visible.Intersect(new Rect(c.X, c.Y, c.Width, c.Height));
            }

            if (!device.IntersectsWith(visible))
            {
                return false;
            }

            if (clip is null || clip.Region.IsRectangle)
            {
                return true;
            }

            device.Intersect(visible);
            int left = (int)Math.Floor(device.Left), top = (int)Math.Floor(device.Top);
            var rectangle = new System.Drawing.Rectangle(left, top, Math.Max(1, (int)Math.Ceiling(device.Right) - left), Math.Max(1, (int)Math.Ceiling(device.Bottom) - top));
            return clip.Region.IsVisible(rectangle);
        }

        /// <summary>
        /// Conservative bounds of a visual's content and descendants in its own space, computed once per pass (each
        /// render data's cached until it or a resource it may refer to changes); <see cref="BoundsCalculator.Unbounded"/>
        /// when an effect can draw outside them.
        /// </summary>
        private Rect SubtreeBounds(VisualResource visual, int depth)
        {
            if (visual.CullStamp == _stamp)
            {
                return visual.CullBounds;
            }

            if (_band)
            {
                // Not precomputed (a band's walker stores nothing other threads read): computed again.
                return SubtreeBoundsCore(visual, depth);
            }

            // The resources the content's bounds depend on are used by this visual (dirty regions), not by the ancestor
            // whose bounds asked.
            VisualResource user = TrackUses ? Channel.SetUser(visual) : null;
            try
            {
                return SubtreeBoundsCore(visual, depth);
            }
            finally
            {
                if (TrackUses)
                {
                    Channel.SetUser(user);
                }
            }
        }

        private Rect SubtreeBoundsCore(VisualResource visual, int depth)
        {
            Rect bounds = Rect.Empty;
            if (visual.Effect is not null || depth > 256)
            {
                bounds = BoundsCalculator.Unbounded;
            }
            else
            {
                switch (visual.Content)
                {
                    case RenderDataResource renderData:
                        if (_band && (renderData.CullVersion != renderData.Version || renderData.CullEpoch != _epoch))
                        {
                            bounds = BoundsCalculator.ConservativeRenderData(renderData);
                            break;
                        }

                        if (renderData.CullVersion != renderData.Version || renderData.CullEpoch != _epoch)
                        {
                            renderData.CullBounds = BoundsCalculator.ConservativeRenderData(renderData);
                            renderData.CullVersion = renderData.Version;
                            renderData.CullEpoch = _epoch;
                        }

                        bounds = renderData.CullBounds;
                        break;

                    case DrawingResource drawing:
                        if (_band && visual.CullDrawingEpoch != _epoch)
                        {
                            bounds = BoundsCalculator.ConservativeDrawing(drawing);
                            break;
                        }

                        if (visual.CullDrawingEpoch != _epoch)
                        {
                            visual.CullDrawingBounds = BoundsCalculator.ConservativeDrawing(drawing);
                            visual.CullDrawingEpoch = _epoch;
                        }

                        bounds = visual.CullDrawingBounds;
                        break;
                }

                if (visual.IsViewport3D && !visual.Viewport.IsEmpty)
                {
                    bounds.Union(visual.Viewport);
                }

                if (visual.Glass is { } glass && bounds != BoundsCalculator.Unbounded)
                {
                    bounds.Union(glass.Reach);
                }

                if (bounds != BoundsCalculator.Unbounded)
                {
                    foreach (VisualResource child in visual.Children)
                    {
                        if (IsHidden(child))
                        {
                            // Draws nothing (hidden and collapsed elements have opacity 0).
                            continue;
                        }

                        Rect childBounds = SubtreeBounds(child, depth + 1);
                        if (childBounds.IsEmpty)
                        {
                            continue;
                        }

                        if (childBounds == BoundsCalculator.Unbounded)
                        {
                            bounds = BoundsCalculator.Unbounded;
                            break;
                        }

                        if (child.Clip is { } clip)
                        {
                            childBounds.Intersect(clip.GetBounds(Tolerance));
                            if (childBounds.IsEmpty)
                            {
                                continue;
                            }
                        }

                        bounds.Union(ToParent(child, childBounds));
                    }
                }
            }

            if (IsCacheActive(visual) && !bounds.IsEmpty && bounds != BoundsCalculator.Unbounded)
            {
                // A cache bitmap reaches a pixel of it further (sampled bilinearly): beyond the two device pixels bounds
                // are grown by anyway when its pixels are larger than the device's.
                double margin = Math.Max(0, (2 / visual.CacheMode.RenderAtScale) - 2);
                if (margin > 0)
                {
                    bounds.Inflate(margin, margin);
                }
            }

            if (!_band)
            {
                visual.CullBounds = bounds;
                visual.CullStamp = _stamp;
            }

            return bounds;
        }

        /// <summary>A visual's clip, content and children.</summary>
        private void RenderVisualBody(VisualResource visual, Matrix transform, double opacity)
        {
            // A visual's content snaps to its own guidelines only: the parent's never apply (milcore pushes the
            // visual's guideline collection, or an empty frame, for every visual).
            _snap = visual.GetSnappingFrame(transform);

            if (visual.Clip is { } clip)
            {
                _surface.Clip = _surface.IntersectClip(ToDevice(clip.GetPath(), transform, Tolerance));
                if (_surface.Clip.IsEmpty)
                {
                    return;
                }
            }

            if (visual.Glass is { } glass)
            {
                DrawGlass(visual, glass, transform, opacity);
            }

            if (visual.Content is RenderDataResource renderData)
            {
                RenderData(renderData, transform, opacity);
            }
            else if (visual.Content is DrawingResource drawing)
            {
                RenderDrawing(drawing, transform, opacity);
            }

            if (visual.IsViewport3D)
            {
                Render3D(visual, transform, opacity);
            }

            if (visual == ShiftParent && ShiftParent is not null)
            {
                bool moved = false;
                foreach (VisualResource child in visual.Children)
                {
                    if (ShiftStatic?.Contains(child) == true)
                    {
                        if (!moved)
                        {
                            RenderVisual(child, transform, opacity);
                        }
                    }
                    else
                    {
                        moved = true;
                        RenderVisual(child, transform * ShiftBy, opacity);
                    }
                }

                _stopped = true;
                return;
            }

            foreach (VisualResource child in visual.Children)
            {
                RenderVisual(child, transform, opacity);
            }
        }

        /// <summary>Draws a Viewport3DVisual's 3D content, clipped to its viewport (software rasterizer, <see cref="Viewport3DRenderer"/>).</summary>
        private void Render3D(VisualResource visual, Matrix transform, double opacity)
        {
            Rect viewport = visual.Viewport;
            if (viewport.IsEmpty || visual.Camera is null || visual.Child3D is null)
            {
                return;
            }

            Rect device = Rect.Transform(viewport, transform);
            device.Intersect(new Rect(0, 0, _surface.Width, _surface.Height));
            if (device.IsEmpty || device.Width < 0.5 || device.Height < 0.5)
            {
                return;
            }

            int x0 = (int)Math.Floor(device.Left), y0 = (int)Math.Floor(device.Top);
            int x1 = (int)Math.Ceiling(device.Right), y1 = (int)Math.Ceiling(device.Bottom);
            Layer layer = Layer.Rent(x0, y0, x1 - x0, y1 - y0, _surface.OnGpu);
            Viewport3DRenderer.Render(this, visual, transform * new Matrix(1, 0, 0, 1, -x0, -y0), layer, Multisample3D);
            _surface.FillPolygon(WpfPath.Rectangle(viewport).Transformed(transform).ToPolygon(Tolerance), new SaturatingLayerPaint(layer, opacity, _surface), antialias: false);
            layer.Release();
        }

        /// <summary>
        /// A visual with an opacity mask, an effect or an opacity below 1: rendered into a layer (clip and content), masked, processed by the
        /// effect, then composited with the visual's opacity.
        /// </summary>
        private void RenderVisualLayer(VisualResource visual, Matrix transform, double opacity, CacheFrame cache = null)
        {
            Rect bounds = cache?.DeviceBounds ?? BoundsCalculator.VisualContent(visual, transform);
            if (visual.Clip is { } clip && cache is null)
            {
                bounds.Intersect(clip.GetPath().Transformed(transform).GetBounds(Tolerance));
            }

            double scale = Scale(transform);
            EffectResource effect = visual.Effect;
            if (Shared is not null && effect is (BlurEffectResource or DropShadowEffectResource) && cache is null && _surface == _target)
            {
                // Bands that share: one draws the layer, every band composites its part of it.
                Layer shared = Shared.GetLayer(visual, () =>
                {
                    LayerFrame open = BeginLayer(bounds, effect?.Padding(scale) ?? 0, visual.AlphaMask, BoundsCalculator.VisualContent(visual, Matrix.Identity), transform, effect, scale, opacity);
                    if (open is null)
                    {
                        return null;
                    }

                    RenderVisualBody(visual, transform * Shift(open), 1);
                    return FinishLayer(open) ? open.Layer : null;
                });

                if (shared is not null)
                {
                    CompositeLayer(shared, effect, opacity);
                }

                return;
            }

            LayerFrame frame = BeginLayer(bounds, effect?.Padding(scale) ?? 0, visual.AlphaMask, BoundsCalculator.VisualContent(visual, Matrix.Identity), transform, effect, scale, opacity);
            if (frame is null)
            {
                return;
            }

            if (cache is not null)
            {
                CompositeCache(cache, Shift(frame), 1);
            }
            else
            {
                RenderVisualBody(visual, transform * Shift(frame), 1);
            }

            EndLayer(frame);
        }

        /// <summary>The device scale of a transform (square root of its area scale).</summary>
        private static double Scale(Matrix m) => Math.Sqrt(Math.Abs((m.M11 * m.M22) - (m.M12 * m.M21)));

        private static Matrix Shift(LayerFrame frame) => new(1, 0, 0, 1, -frame.Layer.X, -frame.Layer.Y);

        /// <summary>Opens a layer over device bounds (grown by the padding) and directs drawing to it; null if nothing is visible.</summary>
        private LayerFrame BeginLayer(Rect deviceBounds, double padding, BrushResource mask, Rect maskBounds, Matrix maskTransform, EffectResource effect, double scale, double opacity)
        {
            if (deviceBounds.IsEmpty || opacity <= 0)
            {
                return null;
            }

            Rect area = deviceBounds;
            if (effect is not null)
            {
                area = effect.Inflate(area, scale);
            }
            else
            {
                area.Inflate(padding, padding);
            }

            if (effect is null || !effect.NeedsWholeInput)
            {
                area.Intersect(new Rect(-padding, -padding, _surface.Width + (2 * padding), _surface.Height + (2 * padding)));
            }

            if (area.IsEmpty || area.Width < 0.5 || area.Height < 0.5)
            {
                return null;
            }

            int x0 = (int)Math.Floor(area.Left), y0 = (int)Math.Floor(area.Top);
            int x1 = (int)Math.Ceiling(area.Right), y1 = (int)Math.Ceiling(area.Bottom);
            if ((long)(x1 - x0) * (y1 - y0) > 64L * 1024 * 1024)
            {
                return null;
            }

            var frame = new LayerFrame(Layer.Rent(x0, y0, x1 - x0, y1 - y0, _surface.OnGpu), _surface, mask, maskBounds, maskTransform, effect, scale, opacity);
            _surface = frame.Layer.Surface;
            _originX += x0;
            _originY += y0;
            return frame;
        }

        /// <summary>Masks and processes a layer, then composites it back (within the clip of the surface below).</summary>
        private void EndLayer(LayerFrame frame)
        {
            if (FinishLayer(frame))
            {
                CompositeLayer(frame.Layer, frame.Effect, frame.Opacity);
                frame.Layer.Release();
            }
        }

        /// <summary>Masks and processes a layer and directs drawing to the surface below again; false (the layer is released) if nothing of it is visible.</summary>
        private bool FinishLayer(LayerFrame frame)
        {
            Layer layer = frame.Layer;
            _originX -= layer.X;
            _originY -= layer.Y;
            if (frame.Mask is not null)
            {
                if (frame.MaskBounds.IsEmpty)
                {
                    _surface = frame.Previous;
                    layer.Release();
                    return false;
                }

                // The mask brush painted over the content bounds; its alpha scales the layer.
                Layer mask = Layer.Rent(layer.X, layer.Y, layer.Width, layer.Height, layer.Pixels is null);
                _surface = mask.Surface;
                Matrix maskTransform = frame.MaskTransform * Shift(frame);
                FillWith(frame.Mask, WpfPath.Rectangle(frame.MaskBounds).Transformed(maskTransform).ToPolygon(Tolerance), frame.MaskBounds, maskTransform, 1);
                layer.MultiplyByAlpha(mask);
                mask.Release();
            }

            frame.Effect?.Apply(layer, frame.Scale, this);
            _surface = frame.Previous;
            return true;
        }

        /// <summary>Draws a finished layer onto the current surface, within its clip.</summary>
        private void CompositeLayer(Layer layer, EffectResource effect, double opacity)
        {
            var polygon = new Engine.Polygon(Engine.FillRule.NonZero);
            polygon.Contours.Add(new[]
            {
                new System.Drawing.PointF(layer.X, layer.Y),
                new System.Drawing.PointF(layer.X + layer.Width, layer.Y),
                new System.Drawing.PointF(layer.X + layer.Width, layer.Y + layer.Height),
                new System.Drawing.PointF(layer.X, layer.Y + layer.Height),
            });
            _surface.FillPolygon(polygon, effect is ShaderEffectResource ? new SaturatingLayerPaint(layer, opacity, _surface) : new LayerPaint(layer, opacity), antialias: false);
        }

        private unsafe void RenderData(RenderDataResource renderData, Matrix transform, double opacity)
        {
            byte[] instructions = renderData.Instructions;
            Channel channel = renderData.Channel;
            using Channel.ReadingScope reading = Channel.Reading(renderData);
            int depth = _stack.Count;
            fixed (byte* start = instructions)
            {
                int offset = 0;
                while (offset + sizeof(RenderData.RecordHeader) <= instructions.Length)
                {
                    var header = (RenderData.RecordHeader*)(start + offset);
                    byte* record = start + offset + sizeof(RenderData.RecordHeader);
                    switch (header->Id)
                    {
                        case MILCMD.MilDrawLine:
                        {
                            var cmd = (MILCMD_DRAW_LINE*)record;
                            Stroke(channel.GetResource<PenResource>(cmd->hPen), WpfPath.Line(cmd->point0, cmd->point1), transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawRectangle:
                        {
                            var cmd = (MILCMD_DRAW_RECTANGLE*)record;
                            Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(cmd->rectangle), transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawRoundedRectangle:
                        {
                            var cmd = (MILCMD_DRAW_ROUNDED_RECTANGLE*)record;
                            Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(cmd->rectangle, cmd->radiusX, cmd->radiusY), transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawEllipse:
                        {
                            var cmd = (MILCMD_DRAW_ELLIPSE*)record;
                            Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), WpfPath.Ellipse(cmd->center, cmd->radiusX, cmd->radiusY), transform, opacity);
                            break;
                        }

                        // The overloads of DrawingContext taking animation clocks: the current values come from value resources.
                        case MILCMD.MilDrawLineAnimate:
                        {
                            var cmd = (MILCMD_DRAW_LINE_ANIMATE*)record;
                            Stroke(channel.GetResource<PenResource>(cmd->hPen), WpfPath.Line(ValueResource.AnimatedPoint(channel, cmd->hPoint0Animations, cmd->point0), ValueResource.AnimatedPoint(channel, cmd->hPoint1Animations, cmd->point1)), transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawRectangleAnimate:
                        {
                            var cmd = (MILCMD_DRAW_RECTANGLE_ANIMATE*)record;
                            Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), WpfPath.Rectangle(ValueResource.AnimatedRect(channel, cmd->hRectangleAnimations, cmd->rectangle)), transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawRoundedRectangleAnimate:
                        {
                            var cmd = (MILCMD_DRAW_ROUNDED_RECTANGLE_ANIMATE*)record;
                            WpfPath path = WpfPath.Rectangle(
                                ValueResource.AnimatedRect(channel, cmd->hRectangleAnimations, cmd->rectangle),
                                ValueResource.AnimatedDouble(channel, cmd->hRadiusXAnimations, cmd->radiusX),
                                ValueResource.AnimatedDouble(channel, cmd->hRadiusYAnimations, cmd->radiusY));
                            Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), path, transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawEllipseAnimate:
                        {
                            var cmd = (MILCMD_DRAW_ELLIPSE_ANIMATE*)record;
                            WpfPath path = WpfPath.Ellipse(
                                ValueResource.AnimatedPoint(channel, cmd->hCenterAnimations, cmd->center),
                                ValueResource.AnimatedDouble(channel, cmd->hRadiusXAnimations, cmd->radiusX),
                                ValueResource.AnimatedDouble(channel, cmd->hRadiusYAnimations, cmd->radiusY));
                            Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), path, transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawGeometry:
                        {
                            var cmd = (MILCMD_DRAW_GEOMETRY*)record;
                            if (channel.GetResource<GeometryResource>(cmd->hGeometry) is { } geometry)
                            {
                                Draw(channel.GetResource<BrushResource>(cmd->hBrush), channel.GetResource<PenResource>(cmd->hPen), geometry.GetPath(), transform, opacity);
                            }

                            break;
                        }

                        case MILCMD.MilDrawGlyphRun:
                        {
                            var cmd = (MILCMD_DRAW_GLYPH_RUN*)record;
                            DrawGlyphRun(channel.GetResource<GlyphRunResource>(cmd->hGlyphRun), channel.GetResource<BrushResource>(cmd->hForegroundBrush), transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawImage:
                        {
                            var cmd = (MILCMD_DRAW_IMAGE*)record;
                            DrawImage(channel.GetResource<ImageSourceResource>(cmd->hImageSource), cmd->rectangle, transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawImageAnimate:
                        {
                            var cmd = (MILCMD_DRAW_IMAGE_ANIMATE*)record;
                            Rect rect = channel.GetResource<ValueResource>(cmd->hRectangleAnimations)?.Rect ?? cmd->rectangle;
                            DrawImage(channel.GetResource<ImageSourceResource>(cmd->hImageSource), rect, transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawDrawing:
                        {
                            var cmd = (MILCMD_DRAW_DRAWING*)record;
                            if (channel.GetResource<DrawingResource>(cmd->hDrawing) is { } drawing)
                            {
                                RenderDrawing(drawing, transform, opacity);
                            }

                            break;
                        }

                        case MILCMD.MilPushTransform:
                        {
                            var cmd = (MILCMD_PUSH_TRANSFORM*)record;
                            Push(transform, opacity);
                            if (channel.GetResource<TransformResource>(cmd->hTransform) is { } pushed)
                            {
                                transform = pushed.Value * transform;
                            }

                            break;
                        }

                        case MILCMD.MilPushOpacity:
                            Push(transform, opacity);
                            opacity *= ((MILCMD_PUSH_OPACITY*)record)->opacity;
                            break;

                        case MILCMD.MilPushClip:
                        {
                            var cmd = (MILCMD_PUSH_CLIP*)record;
                            Push(transform, opacity);
                            if (channel.GetResource<GeometryResource>(cmd->hClipGeometry) is { } clip)
                            {
                                _surface.Clip = _surface.IntersectClip(ToDevice(clip.GetPath(), transform, Tolerance));
                            }

                            break;
                        }

                        case MILCMD.MilPushOpacityAnimate:
                        {
                            var cmd = (MILCMD_PUSH_OPACITY_ANIMATE*)record;
                            Push(transform, opacity);
                            opacity *= channel.GetResource<ValueResource>(cmd->hOpacityAnimations)?.Double ?? cmd->opacity;
                            break;
                        }

                        case MILCMD.MilPushOpacityMask:
                        {
                            var cmd = (MILCMD_PUSH_OPACITY_MASK*)record;
                            BrushResource mask = channel.GetResource<BrushResource>(cmd->hOpacityMask);
                            int next = offset + Math.Max(header->Size, sizeof(RenderData.RecordHeader));
                            Rect local = mask is null ? Rect.Empty : BoundsCalculator.RenderData(renderData, Matrix.Identity, next, untilPop: true);
                            LayerFrame frame = mask is null ? null : BeginLayer(Rect.Transform(local, transform), 0, mask, local, transform, null, 1, 1);
                            _stack.Push(new State(transform, opacity, _surface.Clip, _snap, frame));
                            if (frame is not null)
                            {
                                transform *= Shift(frame);
                            }

                            break;
                        }

                        // Guidelines: a null guideline set keeps the current snapping; a set replaces it (an empty one
                        // turns snapping off). Text lines push dynamic y guidelines (baseline, and underline offsets).
                        case MILCMD.MilPushGuidelineSet:
                        {
                            var cmd = (MILCMD_PUSH_GUIDELINE_SET*)record;
                            Push(transform, opacity);
                            if (cmd->hGuidelines != 0)
                            {
                                _snap = channel.GetResource<GuidelineSetResource>(cmd->hGuidelines)?.CreateFrame(transform);
                            }

                            break;
                        }

                        case MILCMD.MilPushGuidelineY1:
                        {
                            var cmd = (MILCMD_PUSH_GUIDELINE_Y1*)record;
                            Push(transform, opacity);
                            _snap = SnappingFrame.Create(default, new float[] { (float)cmd->coordinate, 0 }, dynamic: true, transform);
                            break;
                        }

                        case MILCMD.MilPushGuidelineY2:
                        {
                            var cmd = (MILCMD_PUSH_GUIDELINE_Y2*)record;
                            Push(transform, opacity);
                            _snap = SnappingFrame.Create(default, new float[] { (float)cmd->leadingCoordinate, (float)cmd->offsetToDrivenCoordinate }, dynamic: true, transform);
                            break;
                        }

                        case MILCMD.MilDrawVideo:
                        {
                            var cmd = (MILCMD_DRAW_VIDEO*)record;
                            DrawVideo(channel.GetResource<MediaPlayerResource>(cmd->hPlayer), cmd->rectangle, transform, opacity);
                            break;
                        }

                        case MILCMD.MilDrawVideoAnimate:
                        {
                            var cmd = (MILCMD_DRAW_VIDEO_ANIMATE*)record;
                            Rect rect = channel.GetResource<ValueResource>(cmd->hRectangleAnimations)?.Rect ?? cmd->rectangle;
                            DrawVideo(channel.GetResource<MediaPlayerResource>(cmd->hPlayer), rect, transform, opacity);
                            break;
                        }

                        // Not rendered yet: legacy bitmap effects (pushed as no-ops).
                        case MILCMD.MilPushEffect:
                            Push(transform, opacity);
                            break;

                        case MILCMD.MilPop:
                            if (_stack.Count > depth)
                            {
                                (transform, opacity) = Pop();
                            }

                            break;

                        default:
                            break;
                    }

                    offset += Math.Max(header->Size, sizeof(RenderData.RecordHeader));
                }
            }

            while (_stack.Count > depth)
            {
                Pop();
            }
        }

        internal void RenderDrawing(DrawingResource drawing, Matrix transform, double opacity)
        {
            switch (drawing)
            {
                case ImageDrawingResource imageDrawing:
                    DrawImage(imageDrawing.ImageSource, imageDrawing.Rect, transform, opacity);
                    break;

                case VideoDrawingResource videoDrawing:
                    DrawVideo(videoDrawing.Player, videoDrawing.Rect, transform, opacity);
                    break;

                case GeometryDrawingResource geometryDrawing when geometryDrawing.Geometry is not null:
                    Draw(geometryDrawing.Brush, geometryDrawing.Pen, geometryDrawing.Geometry.GetPath(), transform, opacity);
                    break;

                case GlyphRunDrawingResource glyphRunDrawing:
                    DrawGlyphRun(glyphRunDrawing.GlyphRun, glyphRunDrawing.Foreground, transform, opacity);
                    break;

                case DrawingGroupResource group:
                {
                    RasterClip savedClip = _surface.Clip;
                    BitmapScalingMode savedScaling = BitmapScalingMode;
                    SnappingFrame savedSnap = _snap;
                    Matrix inner = group.Transform is { } t ? t.Value * transform : transform;
                    double innerOpacity = opacity * group.Opacity;
                    if (innerOpacity <= 0)
                    {
                        return;
                    }

                    if (group.BitmapScalingMode != BitmapScalingMode.Unspecified)
                    {
                        BitmapScalingMode = group.BitmapScalingMode;
                    }

                    if (group.Clip is { } clip)
                    {
                        _surface.Clip = _surface.IntersectClip(ToDevice(clip.GetPath(), inner, Tolerance));
                    }

                    LayerFrame frame = null;
                    Matrix childTransform = inner;
                    if (group.OpacityMask is { } mask)
                    {
                        Rect local = Rect.Empty;
                        foreach (DrawingResource child in group.Children)
                        {
                            if (child != group)
                            {
                                local.Union(BoundsCalculator.Drawing(child, Matrix.Identity));
                            }
                        }

                        frame = BeginLayer(Rect.Transform(local, inner), 0, mask, local, inner, null, 1, 1);
                        if (frame is null)
                        {
                            _surface.Clip = savedClip;
                            BitmapScalingMode = savedScaling;
                            break;
                        }

                        childTransform = inner * Shift(frame);
                    }

                    // A drawing group's guideline set applies to its children (unlike a visual's, the enclosing
                    // guidelines stay when it has none).
                    if (group.GuidelineSet is { } guidelines)
                    {
                        _snap = guidelines.CreateFrame(childTransform);
                    }

                    foreach (DrawingResource child in group.Children)
                    {
                        if (child != group)
                        {
                            RenderDrawing(child, childTransform, innerOpacity);
                        }
                    }

                    if (frame is not null)
                    {
                        EndLayer(frame);
                    }

                    _surface.Clip = savedClip;
                    BitmapScalingMode = savedScaling;
                    _snap = savedSnap;
                    break;
                }
            }
        }

        /// <summary>Draws a media player's current video frame stretched over a rectangle (<c>DrawVideo</c>, <c>VideoDrawing</c>).</summary>
        private void DrawVideo(MediaPlayerResource player, Rect rect, Matrix transform, double opacity)
        {
            if (player is null || rect.IsEmpty || !(rect.Width > 0) || !(rect.Height > 0))
            {
                return;
            }

            // Nothing is drawn before the first frame (or for audio), as in WPF.
            ImageTexture texture = player.GetTexture();
            if (texture is null)
            {
                return;
            }

            Engine.Polygon polygon = ImageArea(rect, transform, out Matrix tileToDevice);
            var paint = new ImagePaint(texture, tileToDevice, new Rect(0, 0, texture.Width, texture.Height), TileMode.None, BitmapScalingMode, opacity);
            FillWithImage(polygon, paint);
        }

        /// <summary>
        /// The device polygon of an image's rectangle and the mapping of the unit square onto it (snapped to the
        /// guidelines in effect).
        /// </summary>
        private Engine.Polygon ImageArea(Rect rect, Matrix transform, out Matrix tileToDevice)
        {
            Engine.Polygon polygon = WpfPath.Rectangle(rect).Transformed(transform).ToPolygon(Tolerance);
            tileToDevice = new Matrix(rect.Width, 0, 0, rect.Height, rect.X, rect.Y) * transform;
            if (_snap is not null)
            {
                // The image's corners snap; an axis-aligned image is stretched over the snapped rectangle.
                _snap.Snap(polygon);
                if (transform.M12 == 0 && transform.M21 == 0)
                {
                    float x0 = (float)tileToDevice.OffsetX, y0 = (float)tileToDevice.OffsetY;
                    float x1 = (float)(tileToDevice.OffsetX + tileToDevice.M11), y1 = (float)(tileToDevice.OffsetY + tileToDevice.M22);
                    _snap.SnapPoint(ref x0, ref y0);
                    _snap.SnapPoint(ref x1, ref y1);
                    tileToDevice = new Matrix(x1 - x0, 0, 0, y1 - y0, x0, y0);
                }
            }

            return polygon;
        }

        /// <summary>Draws an image source into a rectangle (<c>DrawImage</c>, <c>ImageDrawing</c>).</summary>
        private void DrawImage(ImageSourceResource image, Rect rect, Matrix transform, double opacity)
        {
            if (image is null || rect.IsEmpty || !(rect.Width > 0) || !(rect.Height > 0))
            {
                return;
            }

            Engine.Polygon polygon = ImageArea(rect, transform, out Matrix tileToDevice);

            switch (image)
            {
                case BitmapImageResource bitmap:
                {
                    // The device size of the image (an SVG image is rendered at it).
                    ImageTexture texture = bitmap.GetTexture(Math.Sqrt((tileToDevice.M11 * tileToDevice.M11) + (tileToDevice.M12 * tileToDevice.M12)), Math.Sqrt((tileToDevice.M21 * tileToDevice.M21) + (tileToDevice.M22 * tileToDevice.M22)));
                    if (texture is null)
                    {
                        return;
                    }

                    var paint = new ImagePaint(texture, tileToDevice, new Rect(0, 0, texture.Width, texture.Height), TileMode.None, BitmapScalingMode, opacity);
                    FillWithImage(polygon, paint);
                    break;
                }

                case DrawingImageResource drawingImage when drawingImage.Drawing is { } drawing:
                {
                    // The drawing's bounds are stretched to the rectangle.
                    Rect bounds = drawingImage.ContentBounds;
                    if (bounds.IsEmpty || !(bounds.Width > 0) || !(bounds.Height > 0))
                    {
                        return;
                    }

                    var toRect = new Matrix(rect.Width / bounds.Width, 0, 0, rect.Height / bounds.Height, rect.X - (bounds.X * rect.Width / bounds.Width), rect.Y - (bounds.Y * rect.Height / bounds.Height));
                    RasterClip savedClip = _surface.Clip;
                    _surface.Clip = _surface.IntersectClip(polygon);
                    RenderDrawing(drawing, toRect * transform, opacity);
                    _surface.Clip = savedClip;
                    break;
                }
            }
        }

        /// <summary>Fills a device-space polygon with a brush, within the extra clip the brush may ask for.</summary>
        private void FillWith(BrushResource brush, Engine.Polygon polygon, Rect bounds, Matrix transform, double opacity)
        {
            var paint = brush.CreatePaint(bounds, transform, opacity, this, out Engine.Polygon clip);
            if (paint is null)
            {
                return;
            }

            if (clip is null)
            {
                Fill(polygon, paint);
                return;
            }

            RasterClip savedClip = _surface.Clip;
            _surface.Clip = _surface.IntersectClip(clip);
            Fill(polygon, paint);
            _surface.Clip = savedClip;

            void Fill(Engine.Polygon area, System.Drawing.Engine.Paint.IPaintSource source)
            {
                if (source is ImagePaint image)
                {
                    FillWithImage(area, image);
                }
                else
                {
                    _surface.FillPolygon(area, source, antialias: true);
                }
            }
        }

        /// <summary>
        /// Fills a device-space polygon with an image. With the GPU package on, a large rotated image is sampled in advance
        /// (<see cref="Acceleration"/>), once for all bands of the frame.
        /// </summary>
        private void FillWithImage(Engine.Polygon polygon, ImagePaint paint)
        {
            if (Acceleration.IsOn && !_surface.OnGpu && paint.CanResample)
            {
                System.Drawing.Rectangle area = DeviceBounds(polygon);
                if ((long)area.Width * area.Height >= Acceleration.MinimumPixels)
                {
                    bool share = Shared is not null && _surface == _target;
                    area.Intersect(new System.Drawing.Rectangle(0, 0, _surface.Width, _surface.Height));
                    RasterClip clip = _surface.Clip;
                    System.Drawing.Rectangle visible = clip is null ? area : System.Drawing.Rectangle.Intersect(area, clip.Bounds);
                    if (visible.Width <= 0 || visible.Height <= 0)
                    {
                        return;
                    }

                    if (share)
                    {
                        area.Intersect(Shared.Area);
                        paint.SetResampled(Shared.GetImage((paint.ResampleKey, area), () => paint.Resample(area)), area);
                    }
                    else
                    {
                        paint.SetResampled(paint.Resample(visible), visible);
                    }
                }
            }

            _surface.FillPolygon(polygon, paint, antialias: true);
        }

        /// <summary>The whole pixels a polygon can touch.</summary>
        private static System.Drawing.Rectangle DeviceBounds(Engine.Polygon polygon)
        {
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            foreach (System.Drawing.PointF[] contour in polygon.Contours)
            {
                foreach (System.Drawing.PointF p in contour)
                {
                    left = Math.Min(left, p.X);
                    top = Math.Min(top, p.Y);
                    right = Math.Max(right, p.X);
                    bottom = Math.Max(bottom, p.Y);
                }
            }

            const float Limit = 1 << 24;
            return left > right ? System.Drawing.Rectangle.Empty : System.Drawing.Rectangle.FromLTRB(
                (int)Math.Clamp(left, -Limit, Limit) - 1,
                (int)Math.Clamp(top, -Limit, Limit) - 1,
                (int)Math.Clamp(right, -Limit, Limit) + 2,
                (int)Math.Clamp(bottom, -Limit, Limit) + 2);
        }

        private void Push(Matrix transform, double opacity) => _stack.Push(new State(transform, opacity, _surface.Clip, _snap));

        private (Matrix Transform, double Opacity) Pop()
        {
            State state = _stack.Pop();
            if (state.Layer is not null)
            {
                EndLayer(state.Layer);
            }

            _surface.Clip = state.Clip;
            _snap = state.Snap;
            return (state.Transform, state.Opacity);
        }

        private void Draw(BrushResource brush, PenResource pen, WpfPath path, Matrix transform, double opacity)
        {
            if (brush is not null)
            {
                Fill(brush, path, transform, opacity);
            }

            if (pen is not null)
            {
                Stroke(pen, path, transform, opacity);
            }
        }

        private void Fill(BrushResource brush, WpfPath path, Matrix transform, double opacity)
        {
            if (path.IsEmpty)
            {
                return;
            }

            Rect bounds = path.GetBounds(Tolerance);
            Engine.Polygon polygon = ToDevice(path, transform, Tolerance);
            _snap?.Snap(polygon);
            FillWith(brush, polygon, bounds, transform, opacity);
        }

        private void Stroke(PenResource pen, WpfPath path, Matrix transform, double opacity)
        {
            if (pen?.Brush is null || path.IsEmpty)
            {
                return;
            }

            PenData data = pen.ToPenData();
            if (!(data.Thickness > 0))
            {
                return;
            }

            Rect bounds = path.GetBounds(Tolerance);
            if (!bounds.IsEmpty)
            {
                bounds.Inflate(data.Thickness / 2, data.Thickness / 2);
            }

            // The widened outline snaps (milcore snaps the final shape's points in device space).
            Engine.Polygon outline = PenStroker.Outline(path, data, Fractional(transform, out float ox, out float oy), Tolerance);
            Rebase(outline, ox, oy);
            _snap?.Snap(outline);
            FillWith(pen.Brush, outline, bounds, transform, opacity);
        }

        private void DrawGlyphRun(GlyphRunResource glyphRun, BrushResource foreground, Matrix transform, double opacity)
        {
            if (glyphRun is null || foreground is null)
            {
                return;
            }

            // The outline is built only when needed (the run's bounds are unknown, or it is drawn as geometry): runs drawn
            // as bitmaps come from the glyph cache.
            WpfPath outline = null;
            if (glyphRun.Bounds.IsEmpty)
            {
                outline = glyphRun.GetOutline();
                if (outline.IsEmpty)
                {
                    return;
                }
            }

            // Culling: a run outside the surface and its clip draws nothing.
            Rect cull = glyphRun.Bounds.IsEmpty ? outline.GetBounds(Tolerance) : glyphRun.Bounds;
            cull.Inflate(glyphRun.EmSize, glyphRun.EmSize);
            cull.Transform(transform);
            if (!IsInClip(cull))
            {
                return;
            }

            Matrix glyphTransform = transform;
            if (_snap is not null)
            {
                // A glyph run snaps vertically only, by its baseline origin.
                Point origin = transform.Transform(new Point(glyphRun.Origin.X, glyphRun.Origin.Y));
                double dy = _snap.SnapY((float)origin.Y) - (float)origin.Y;
                if (dy != 0)
                {
                    glyphTransform.Translate(0, dy);
                }
            }

            Rect bounds = glyphRun.Bounds.IsEmpty ? outline.GetBounds(Tolerance) : glyphRun.Bounds;
            if (DrawGlyphRunMask(glyphRun, ref outline, foreground, glyphTransform, bounds, transform, opacity))
            {
                return;
            }

            outline ??= glyphRun.GetOutline();
            if (!outline.IsEmpty)
            {
                FillWith(foreground, ToDevice(outline, glyphTransform, Tolerance / 2), bounds, transform, opacity);
            }
        }

        /// <summary>
        /// Draws a glyph run as milcore draws text realized as bitmaps (<see cref="GlyphRasterizer"/>): false when the run
        /// is drawn as geometry instead (text too large for bitmaps, DirectWrite's outline rendering mode).
        /// </summary>
        private bool DrawGlyphRunMask(GlyphRunResource glyphRun, ref WpfPath outline, BrushResource foreground, Matrix glyphTransform, Rect bounds, Matrix brushTransform, double opacity)
        {
            // The scales of the realization (CBaseGlyphRunPainter::Init): the x basis vector's length (its x component
            // when the transform keeps text upright) and the y basis vector projected on its normal.
            Matrix m = glyphTransform;
            bool upright = m.M12 == 0 && Math.Abs(m.M22) > Math.Abs(m.M21);
            double scaleX = upright ? Math.Abs(m.M11) : Math.Sqrt((m.M11 * m.M11) + (m.M12 * m.M12));
            double scaleY = scaleX == 0 ? 0 : Math.Abs(m.Determinant) / scaleX;
            double ppem = glyphRun.EmSize * Math.Max(scaleX, scaleY);
            if (!(scaleY > 0) || ppem > GlyphRasterizer.MaxPixelsPerEm)
            {
                return false;
            }

            var clipBounds = new System.Drawing.Rectangle(0, 0, _surface.Width, _surface.Height);
            if (_surface.Clip is { } clip)
            {
                // The mask is computed a pixel beyond the clip (as far as a clip mask's bounds reach): the row above
                // its top is in it when the run is shifted down by a fraction (the clip's own region cuts the mask).
                System.Drawing.Rectangle c = clip.Bounds;
                clipBounds.Intersect(clip.Mask is null ? System.Drawing.Rectangle.FromLTRB(c.Left - 1, c.Top - 1, c.Right + 2, c.Bottom + 2) : c);
            }

            if (clipBounds.IsEmpty)
            {
                return true;
            }

            // The realization's space (work space) is the run's scaled by (scaleX, scaleY); the rest of the transform
            // (rotation, skew, mirroring and the translation) maps it to the device.
            Matrix workToDevice = new Matrix(1 / scaleX, 0, 0, 1 / scaleY, 0, 0) * m;
            bool translation = Math.Abs(workToDevice.M11 - 1) < 1e-6 && Math.Abs(workToDevice.M22 - 1) < 1e-6
                && Math.Abs(workToDevice.M12) < 1e-6 && Math.Abs(workToDevice.M21) < 1e-6;
            Point origin = m.Transform(new Point(glyphRun.Origin.X, glyphRun.Origin.Y));

            // TextOptions.TextRenderingMode: aliased text measured for display is realized bilevel (DirectWrite's aliased
            // mode, monochrome hinting); otherwise grayscale (ClearType becomes grayscale in this renderer, as in a
            // RenderTargetBitmap).
            bool aliased = TextRenderingMode == TextRenderingMode.Aliased && glyphRun.IsDisplayMeasured;
            HintingMode hinting = aliased ? HintingMode.Monochrome : HintingMode.ClearType;
            var contours = new List<System.Drawing.PointF[]>();
            bool fitted;
            byte[] mask;
            System.Drawing.Rectangle maskBounds;
            if (translation)
            {
                // Upright text: the bitmap is realized on a whole-pixel baseline and sampled between rows for a fractional
                // one; display-measured text sits on whole pixels (CBaseGlyphRunPainter::Init).
                float originX = glyphRun.IsDisplayMeasured ? MathF.Round((float)origin.X) : (float)origin.X;

                // The baseline's whole pixel and fraction in double precision (rounded to 1/256): text moved by whole
                // pixels (scrolling) draws exactly the same pixels moved (RenderWalker.ToDevice).
                double baseline = Math.Floor(origin.Y + 0.005);
                float row = (float)baseline;
                float fraction = (float)Quantize(origin.Y - baseline);
                if (fraction < 0.005f)
                {
                    fraction = 0;
                }

                if (glyphRun.CanGridFit((float)scaleY) && GlyphCache.Enabled)
                {
                    // Grid-fitted glyphs come from the glyph cache, placed from the run's whole pixel (as above).
                    double left = glyphRun.IsDisplayMeasured ? Math.Round(origin.X) : Math.Floor(origin.X);
                    float start = glyphRun.IsDisplayMeasured ? 0 : (float)Quantize(origin.X - left);
                    mask = RasterizeCachedRun(glyphRun, (float)scaleX, (float)scaleY, start, (int)left, row, hinting, aliased, clipBounds, out maskBounds);
                }
                else if (glyphRun.TryGetGridFittedContours((float)scaleX, (float)scaleY, originX, row, glyphRun.IsDisplayMeasured, hinting, contours))
                {
                    // Without the cache (WPFNT_GLYPH_CACHE=0): the run's grid-fitted outlines rasterized at once.
                    _surface.TrackEdge(contours);
                    mask = GlyphRasterizer.Rasterize(contours, clipBounds, 1, aliased, out maskBounds);
                }
                else
                {
                    contours.Clear();
                    fraction = 0;
                    contours.AddRange(ToDevice(outline ??= glyphRun.GetOutline(), m, Tolerance / 2).Contours);
                    _surface.TrackEdge(contours);
                    mask = GlyphRasterizer.Rasterize(contours, clipBounds, GlyphRasterizer.UnfittedRowSamples, aliased, out maskBounds);
                }

                if (mask is null)
                {
                    return true;
                }

                if (fraction > 0)
                {
                    mask = GlyphRasterizer.ShiftDown(mask, ref maskBounds, fraction);
                }

                if (!aliased)
                {
                    GlyphRasterizer.ApplyContrast(mask);
                }
            }
            else
            {
                // Rotated, skewed or mirrored text: the bitmap is realized in work space, relative to the run's origin, and
                // sampled bilinearly at the device pixels' centers (CSWGlyphRunPainter's bilinear scan operations).
                fitted = glyphRun.TryGetGridFittedContours((float)scaleX, (float)scaleY, 0, 0, glyphRun.IsDisplayMeasured, hinting, contours);
                if (!fitted)
                {
                    contours.Clear();
                    var toWork = new Matrix(scaleX, 0, 0, scaleY, -glyphRun.Origin.X * scaleX, -glyphRun.Origin.Y * scaleY);
                    contours.AddRange((outline ??= glyphRun.GetOutline()).Transformed(toWork).ToPolygon(Tolerance / 2).Contours);
                }

                const int Limit = 1 << 14;
                byte[] work = GlyphRasterizer.Rasterize(contours, new System.Drawing.Rectangle(-Limit, -Limit, 2 * Limit, 2 * Limit), fitted ? 1 : GlyphRasterizer.UnfittedRowSamples, aliased, out System.Drawing.Rectangle workBounds);
                if (work is null)
                {
                    return true;
                }

                if (!aliased)
                {
                    GlyphRasterizer.ApplyContrast(work);
                }

                Matrix workOriginToDevice = new Matrix(1, 0, 0, 1, glyphRun.Origin.X * scaleX, glyphRun.Origin.Y * scaleY) * workToDevice;
                mask = GlyphRasterizer.Resample(work, workBounds, workOriginToDevice.M11, workOriginToDevice.M12, workOriginToDevice.M21, workOriginToDevice.M22, workOriginToDevice.OffsetX, workOriginToDevice.OffsetY, clipBounds, out maskBounds);
                if (mask is null)
                {
                    return true;
                }
            }

            // A solid brush's alpha combines with the glyph's (CSWGlyphRunPainter::ApplyGreyScaleOver).
            System.Drawing.Engine.Paint.IPaintSource paint;
            Engine.Polygon brushClip = null;
            if (foreground is SolidColorBrushResource solid)
            {
                uint argb = ColorConversion.ToStraightArgb(solid.Color, opacity * solid.CurrentOpacity);
                uint alpha = argb >> 24;
                if (alpha == 0)
                {
                    return true;
                }

                if (alpha < 255)
                {
                    for (int i = 0; i < mask.Length; i++)
                    {
                        mask[i] = (byte)(((mask[i] * alpha) + 127) / 255);
                    }
                }

                paint = new System.Drawing.Engine.Paint.SolidPaint(argb | 0xFF000000);
            }
            else
            {
                paint = foreground.CreatePaint(bounds, brushTransform, opacity, this, out brushClip);
                if (paint is null)
                {
                    return true;
                }
            }

            RasterClip savedClip = _surface.Clip;
            if (brushClip is not null)
            {
                _surface.Clip = _surface.IntersectClip(brushClip);
            }

            _surface.BlendMask(maskBounds, mask, paint);
            _surface.Clip = savedClip;
            return true;
        }

        /// <summary>
        /// Flattens a path to a device polygon so that the same shape moved by whole pixels gives the same polygon moved by
        /// exactly those pixels (scrolling shifts pixels instead of drawing them again; the result must not differ from
        /// drawing them again): the shape is flattened relative to the whole pixel at the transform's origin, its points
        /// are rounded to 1/256 pixel there (exact in single precision) and moved by that whole pixel (exact, too).
        /// </summary>
        internal static Engine.Polygon ToDevice(WpfPath path, Matrix transform, double tolerance)
        {
            Engine.Polygon polygon = path.ToPolygon(tolerance, Fractional(transform, out float ox, out float oy));
            Rebase(polygon, ox, oy);
            return polygon;
        }

        /// <summary>A transform without the whole pixels of its translation, which are returned (<see cref="ToDevice"/>).</summary>
        internal static Matrix Fractional(Matrix transform, out float ox, out float oy)
        {
            double x = Math.Floor(transform.OffsetX), y = Math.Floor(transform.OffsetY);
            if (!(Math.Abs(x) < 1 << 20) || !(Math.Abs(y) < 1 << 20))
            {
                ox = oy = 0;
                return transform;
            }

            ox = (float)x;
            oy = (float)y;
            transform.OffsetX -= x;
            transform.OffsetY -= y;
            return transform;
        }

        /// <summary>Rounds a polygon's points to 1/256 pixel and moves them by whole pixels (<see cref="ToDevice"/>).</summary>
        internal static void Rebase(Engine.Polygon polygon, float ox, float oy)
        {
            foreach (System.Drawing.PointF[] contour in polygon.Contours)
            {
                for (int i = 0; i < contour.Length; i++)
                {
                    contour[i] = new System.Drawing.PointF(Quantize(contour[i].X) + ox, Quantize(contour[i].Y) + oy);
                }
            }
        }

        /// <summary>Rounds to 1/256 (exact in single precision up to 32768).</summary>
        internal static float Quantize(float value) => MathF.Abs(value) < 32768 ? MathF.Round(value * 256) / 256 : value;

        /// <inheritdoc cref="Quantize(float)"/>
        internal static double Quantize(double value) => Math.Abs(value) < 32768 ? Math.Round(value * 256) / 256 : value;

        private List<GlyphRunResource.GlyphPlacement> _placements;
        private List<(GlyphCache.Entry Entry, int X, int Y)> _runGlyphs;
        private List<System.Drawing.PointF[]> _glyphContours;
        private List<System.Drawing.PointF> _glyphPoints;

        /// <summary>
        /// The coverage mask of an upright, grid-fitted glyph run (what <see cref="GlyphRasterizer.Rasterize"/> gives for
        /// the run's contours), composed from the glyph cache: each glyph's coverage is rasterized once per face, size,
        /// simulations, mode and subpixel position, and added at its whole-pixel position. Null when nothing is covered.
        /// </summary>
        private byte[] RasterizeCachedRun(GlyphRunResource glyphRun, float scaleX, float scaleY, float originX, int baseX, float baselineY, HintingMode hinting, bool aliased, System.Drawing.Rectangle clip, out System.Drawing.Rectangle bounds)
        {
            bounds = System.Drawing.Rectangle.Empty;
            List<GlyphRunResource.GlyphPlacement> placements = _placements ??= new();
            List<(GlyphCache.Entry Entry, int X, int Y)> glyphs = _runGlyphs ??= new();
            placements.Clear();
            glyphs.Clear();
            glyphRun.GetPlacements(scaleX, scaleY, originX, baselineY, placements);
            GlyphCache cache = GlyphCache.Shared;
            int steps = GlyphCache.SubpixelSteps;
            bool fitX = glyphRun.IsDisplayMeasured;
            int hits = 0, misses = 0;
            int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
            foreach (GlyphRunResource.GlyphPlacement placement in placements)
            {
                if (!float.IsFinite(placement.X) || !float.IsFinite(placement.Y))
                {
                    continue;
                }

                float floorX = MathF.Floor(placement.X), floorY = MathF.Floor(placement.Y);
                int x = (int)floorX + baseX, y = (int)floorY;
                GlyphCache.Entry entry;
                if (floorY == placement.Y)
                {
                    int step = (int)MathF.Round((placement.X - floorX) * steps);
                    if (step == steps)
                    {
                        x++;
                        step = 0;
                    }

                    var key = new GlyphCache.Key(glyphRun.Face, placement.Glyph, glyphRun.EmSize, scaleX, scaleY, glyphRun.Simulations, hinting, fitX, (byte)step);
                    entry = cache.Find(key);
                    if (entry is null)
                    {
                        misses++;
                        entry = cache.Add(key, RasterizeGlyph(glyphRun, placement.Glyph, (float)step / steps, 0, scaleX, scaleY, fitX, hinting));
                    }
                    else
                    {
                        hits++;
                    }
                }
                else
                {
                    // A glyph moved off the baseline (a mark's offset): rasterized where it is, not cached.
                    entry = RasterizeGlyph(glyphRun, placement.Glyph, placement.X - floorX, placement.Y - floorY, scaleX, scaleY, fitX, hinting);
                }

                if (entry.Coverage is null)
                {
                    continue;
                }

                System.Drawing.Rectangle b = entry.Bounds;
                left = Math.Min(left, x + b.Left);
                top = Math.Min(top, y + b.Top);
                right = Math.Max(right, x + b.Right);
                bottom = Math.Max(bottom, y + b.Bottom);
                glyphs.Add((entry, x, y));
            }

            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordGlyphCache(hits, misses);
            left = Math.Max(left, clip.Left);
            top = Math.Max(top, clip.Top);
            right = Math.Min(right, clip.Right);
            bottom = Math.Min(bottom, clip.Bottom);
            if (glyphs.Count == 0 || right <= left || bottom <= top)
            {
                return null;
            }

            int width = right - left, height = bottom - top;
            const int Bins = GlyphRasterizer.Subpixels;
            int stride = width * Bins;
            float[] coverage = System.Buffers.ArrayPool<float>.Shared.Rent(stride * height);
            try
            {
                Array.Clear(coverage, 0, stride * height);
                foreach ((GlyphCache.Entry entry, int gx, int gy) in glyphs)
                {
                    System.Drawing.Rectangle b = entry.Bounds;
                    int x0 = Math.Max(gx + b.Left, left), x1 = Math.Min(gx + b.Right, right);
                    int y0 = Math.Max(gy + b.Top, top), y1 = Math.Min(gy + b.Bottom, bottom);
                    if (x1 <= x0 || y1 <= y0)
                    {
                        continue;
                    }

                    int count = (x1 - x0) * Bins;
                    int sourceStride = b.Width * Bins;
                    for (int yy = y0; yy < y1; yy++)
                    {
                        ReadOnlySpan<float> source = entry.Coverage.AsSpan(((yy - gy - b.Top) * sourceStride) + ((x0 - gx - b.Left) * Bins), count);
                        Span<float> target = coverage.AsSpan(((yy - top) * stride) + ((x0 - left) * Bins), count);
                        int i = 0;
                        if (System.Numerics.Vector.IsHardwareAccelerated)
                        {
                            // The same additions, a vector at a time.
                            int lanes = System.Numerics.Vector<float>.Count;
                            for (; i <= count - lanes; i += lanes)
                            {
                                (new System.Numerics.Vector<float>(source.Slice(i)) + new System.Numerics.Vector<float>(target.Slice(i))).CopyTo(target.Slice(i));
                            }
                        }

                        for (; i < count; i++)
                        {
                            target[i] += source[i];
                        }
                    }
                }

                bounds = new System.Drawing.Rectangle(left, top, width, height);
                return GlyphRasterizer.ToMask(coverage, width, height, aliased);
            }
            finally
            {
                System.Buffers.ArrayPool<float>.Shared.Return(coverage);
            }
        }

        /// <summary>Rasterizes one grid-fitted glyph with its pen position at (<paramref name="x"/>, <paramref name="y"/>) pixels.</summary>
        private GlyphCache.Entry RasterizeGlyph(GlyphRunResource glyphRun, ushort glyph, float x, float y, float scaleX, float scaleY, bool fitX, HintingMode hinting)
        {
            List<System.Drawing.PointF[]> contours = _glyphContours ??= new();
            List<System.Drawing.PointF> points = _glyphPoints ??= new();
            contours.Clear();
            points.Clear();
            glyphRun.AddGlyphContours(glyph, x, y, scaleX, scaleY, fitX, hinting, contours, points);
            const int Limit = 1 << 14;
            System.Drawing.Rectangle bounds = System.Drawing.Rectangle.Empty;
            float[] coverage = contours.Count == 0 ? null : GlyphRasterizer.RasterizeCoverage(contours, new System.Drawing.Rectangle(-Limit, -Limit, 2 * Limit, 2 * Limit), 1, out bounds);
            return coverage is null ? new GlyphCache.Entry(null, System.Drawing.Rectangle.Empty) : new GlyphCache.Entry(coverage, bounds);
        }
    }
}
