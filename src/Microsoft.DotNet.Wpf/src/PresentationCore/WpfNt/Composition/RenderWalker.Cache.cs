// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using MS.Internal.WpfNt.Composition.Resources;
using Engine = System.Drawing.Engine.Geometry;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>Bitmap caches (<c>UIElement.CacheMode</c>) and projections (<see cref="BitmapCacheStore"/>).</summary>
    internal sealed partial class RenderWalker
    {
        /// <summary>
        /// Gets or sets the bitmap caches of the window being drawn (null: visuals with a cache mode are drawn directly, as
        /// <c>RenderTargetBitmap</c> and visual brushes draw them).
        /// </summary>
        internal BitmapCacheStore Caches { get; init; }

        /// <summary>A cache composited in this frame: its bitmap and the map of its pixels to the device.</summary>
        private sealed class CacheFrame
        {
            internal BitmapCacheStore.Entry Entry { get; set; }
            internal Projective CacheToDevice { get; set; }
            internal bool Hidden { get; set; }
            internal bool Snaps { get; set; }

            /// <summary>The device bounds of the composited bitmap.</summary>
            internal Rect DeviceBounds { get; set; }
        }

        /// <summary>
        /// Whether a visual is drawn through its bitmap cache (window frames, caches on): once its own transform or
        /// opacity changed alone (<see cref="BitmapCacheStore.Promote"/>), or at once with a projection or a
        /// <c>RenderAtScale</c> other than 1 (which only a cache draws).
        /// </summary>
        private bool IsCacheActive(VisualResource visual) =>
            Caches is not null && visual.CacheMode is { } mode && BitmapCacheStore.Enabled &&
            (Caches.IsActive(visual) || mode.RenderAtScale != 1 || (visual.Transform is { } t && t.TryGetProjection(out _, out _)));

        /// <summary>Whether a visual has a cache mode but is drawn directly for now (damage pass: recorded, <see cref="BitmapCacheStore.MarkPending"/>).</summary>
        private bool IsCachePending(VisualResource visual) => Caches is not null && visual.CacheMode is not null && BitmapCacheStore.Enabled && !IsCacheActive(visual);

        /// <summary>
        /// Whether a visual is drawn through its cache with a projection (<see cref="TransformResource.TryGetProjection"/>):
        /// its bounds are those of the projected plane. Without a cache a projection draws as its affine fallback.
        /// </summary>
        private bool IsProjected(VisualResource visual) => Caches is not null && visual.CacheMode is not null && BitmapCacheStore.Enabled && visual.Transform is { } t && t.TryGetProjection(out _, out _);

        /// <summary>A visual's projection from its local space to its parent's (offset included), when it is drawn projected.</summary>
        private bool TryGetLocalProjection(VisualResource visual, out Projective projection, out bool hidden)
        {
            projection = default;
            hidden = false;
            if (!IsCacheActive(visual) || visual.Transform is not { } transform || !transform.TryGetProjection(out Projective p, out hidden))
            {
                return false;
            }

            projection = p * new Projective(new Matrix(1, 0, 0, 1, visual.OffsetX, visual.OffsetY));
            return true;
        }

        /// <summary>
        /// The bounds in its parent's space of what a visual draws within <paramref name="local"/> bounds of its own space:
        /// through its transform, or for a projected visual the projected plane's bounds (with those of its affine
        /// fallback: what is drawn when the cache cannot be used).
        /// </summary>
        private Rect ToParent(VisualResource visual, Rect local)
        {
            Rect bounds = Rect.Transform(local, visual.LocalTransform);
            if (local.IsEmpty || local == BoundsCalculator.Unbounded || !TryGetLocalProjection(visual, out Projective projection, out _))
            {
                return bounds;
            }

            Rect projected = projection.TransformBounds(local);
            if (projected.IsEmpty)
            {
                // A corner at or behind the eye: nothing of it is drawn projected.
                return bounds;
            }

            bounds.Union(projected);
            return bounds;
        }

        /// <summary>
        /// Prepares the composition of a visual's bitmap cache: renders the cache when it is out of date (something inside
        /// changed, its scale changed, or it moved by a fraction of a pixel at rest) and maps it to the device through
        /// the visual's transform (or projection). Null when the visual is drawn directly (no cache, caches off, too
        /// large, or nothing to draw).
        /// </summary>
        private CacheFrame PrepareCache(VisualResource visual, Matrix transform, Matrix parentTransform)
        {
            if (!IsCacheActive(visual) || _depth >= MaxDepth || ContainsShiftParent(visual))
            {
                return null;
            }

            double ras = visual.CacheMode.RenderAtScale;
            double sx = ras * Math.Sqrt((parentTransform.M11 * parentTransform.M11) + (parentTransform.M12 * parentTransform.M12));
            double sy = ras * Math.Sqrt((parentTransform.M21 * parentTransform.M21) + (parentTransform.M22 * parentTransform.M22));
            if (!(sx > 1e-6) || !(sy > 1e-6) || !double.IsFinite(sx) || !double.IsFinite(sy))
            {
                return null;
            }

            // The cache's pixel grid is aligned with the device's where the visual is at rest (its own transform
            // aside): composited there, it is a whole-pixel copy, the same pixels as drawing it directly.
            Point rest = parentTransform.Transform(new Point(visual.OffsetX, visual.OffsetY));
            double fx = rest.X - Math.Floor(rest.X), fy = rest.Y - Math.Floor(rest.Y);
            BitmapCacheStore.Entry entry = Caches.Find(visual);
            if (entry is null || !entry.Valid || entry.ScaleX != sx || entry.ScaleY != sy || entry.FractionX != fx || entry.FractionY != fy)
            {
                entry = RenderCache(visual, sx, sy, fx, fy, ras);
                if (entry is null)
                {
                    return null;
                }
            }
            else
            {
                Caches.Touch(entry);
            }

            var frame = new CacheFrame { Entry = entry, Snaps = visual.CacheMode.SnapsToDevicePixels };
            Projective toLocal = new Projective(entry.ToLocal);
            if (TryGetLocalProjection(visual, out Projective projection, out bool hidden))
            {
                frame.Hidden = hidden;
                frame.CacheToDevice = toLocal * projection * new Projective(parentTransform);
            }
            else
            {
                frame.CacheToDevice = toLocal * new Projective(transform);
            }

            frame.CacheToDevice = Normalize(frame.CacheToDevice, frame.Snaps);
            frame.DeviceBounds = frame.CacheToDevice.TransformBounds(new Rect(0, 0, entry.Width, entry.Height));
            if (frame.DeviceBounds.IsEmpty)
            {
                frame.Hidden = true;
            }

            return frame;
        }

        // A map within rounding of a whole-pixel translation is one (or snapped to one: BitmapCache.SnapsToDevicePixels).
        private static Projective Normalize(Projective m, bool snaps)
        {
            if (!m.IsAffine || Math.Abs(m.M12) > 1e-9 || Math.Abs(m.M21) > 1e-9 || Math.Abs(m.M11 - 1) > 1e-9 || Math.Abs(m.M22 - 1) > 1e-9)
            {
                return m;
            }

            double x = Math.Round(m.M31), y = Math.Round(m.M32);
            if (snaps || (Math.Abs(m.M31 - x) < 1e-6 && Math.Abs(m.M32 - y) < 1e-6))
            {
                return new Projective(1, 0, 0, 0, 1, 0, x, y, 1);
            }

            return m;
        }

        // The band walker of a scroll layer draws the scrolled content moved: not through a cache around it.
        private bool ContainsShiftParent(VisualResource visual)
        {
            for (VisualResource v = ShiftParent; v is not null; v = v.DamageParent)
            {
                if (v == visual)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Renders a visual's content and descendants into its cache bitmap (clipped by its clip; its own transform, opacity and effect apply when it is composited).</summary>
        private BitmapCacheStore.Entry RenderCache(VisualResource visual, double sx, double sy, double fx, double fy, double ras)
        {
            Rect local = CacheExtent(visual);
            if (visual.Clip is { } clip)
            {
                local.Intersect(clip.GetBounds(Tolerance));
            }

            if (local.IsEmpty || local.Width <= 0 || local.Height <= 0)
            {
                Caches.Remove(visual);
                return null;
            }

            // In cache pixels: a pixel of margin for antialiasing and bilinear sampling.
            double left = (local.Left * sx) - 1, top = (local.Top * sy) - 1, right = (local.Right * sx) + 1, bottom = (local.Bottom * sy) + 1;
            double x0 = Math.Floor(left + fx), y0 = Math.Floor(top + fy);
            double x1 = Math.Ceiling(right + fx), y1 = Math.Ceiling(bottom + fy);
            if (!(x1 - x0 < BitmapCacheStore.MaxSide) || !(y1 - y0 < BitmapCacheStore.MaxSide))
            {
                Caches.Remove(visual);
                return null;
            }

            BitmapCacheStore.Entry entry = Caches.Prepare(visual, (int)(x1 - x0), (int)(y1 - y0), _surface.OnGpu);
            if (entry is null)
            {
                return null;
            }

            entry.ScaleX = sx;
            entry.ScaleY = sy;
            entry.FractionX = fx;
            entry.FractionY = fy;
            entry.RenderAtScale = ras;
            entry.OriginX = x0 - fx;
            entry.OriginY = y0 - fy;
            var inner = new RenderWalker(entry.Surface, _depth + 1)
            {
                BitmapScalingMode = BitmapScalingMode,
                TextRenderingMode = TextRenderingMode,
                Multisample3D = Multisample3D,
                TrackUses = TrackUses,
                IgnoreAlphaOf = IgnoreAlphaOf,
                Caches = Caches,
            };
            inner.RenderVisualBody(visual, new Matrix(sx, 0, 0, sy, -entry.OriginX, -entry.OriginY), 1);
            entry.Valid = true;
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordBitmapCacheRender();
            if (DirtyRegions.TraceScroll || s_traceCache)
            {
                global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT bitmap cache: rendered {visual.GetHashCode():x8} {entry.Width}x{entry.Height} at {sx:0.###}x{sy:0.###}, {Caches.Count} caches, {Caches.Bytes / 1024} KB");
            }

            return entry;
        }

        private static readonly bool s_traceCache = Environment.GetEnvironmentVariable("WPFNT_TRACE_CACHE") is not null;

        /// <summary>
        /// The bounds of what a visual's content and descendants draw, in its own space, ignoring its own effect (applied
        /// when the cache is composited): culling's conservative bounds, or where an effect inside makes those unbounded,
        /// the content's bounds grown by the effects' reach.
        /// </summary>
        private Rect CacheExtent(VisualResource visual)
        {
            Rect bounds = Rect.Empty;
            bool unbounded = false;
            switch (visual.Content)
            {
                case RenderDataResource renderData:
                    if (renderData.CullVersion != renderData.Version || renderData.CullEpoch != _epoch)
                    {
                        renderData.CullBounds = BoundsCalculator.ConservativeRenderData(renderData);
                        renderData.CullVersion = renderData.Version;
                        renderData.CullEpoch = _epoch;
                    }

                    bounds = renderData.CullBounds;
                    break;

                case DrawingResource drawing:
                    bounds = BoundsCalculator.ConservativeDrawing(drawing);
                    break;
            }

            if (bounds == BoundsCalculator.Unbounded)
            {
                unbounded = true;
                bounds = BoundsCalculator.VisualContent(visual, Matrix.Identity);
            }

            if (visual.IsViewport3D && !visual.Viewport.IsEmpty)
            {
                bounds.Union(visual.Viewport);
            }

            if (visual.Glass is { } glass)
            {
                bounds.Union(glass.Reach);
            }

            foreach (VisualResource child in visual.Children)
            {
                if (IsHidden(child))
                {
                    continue;
                }

                Rect childBounds = SubtreeBounds(child, 1);
                if (childBounds == BoundsCalculator.Unbounded)
                {
                    unbounded = true;
                    childBounds = ExtentWithEffects(child, Matrix.Identity, 0);
                    if (child.Clip is { } clip)
                    {
                        childBounds.Intersect(clip.GetBounds(Tolerance));
                    }

                    bounds.Union(Rect.Transform(childBounds, child.LocalTransform));
                    continue;
                }

                if (child.Clip is { } childClip)
                {
                    childBounds.Intersect(childClip.GetBounds(Tolerance));
                }

                if (!childBounds.IsEmpty)
                {
                    bounds.Union(ToParent(child, childBounds));
                }
            }

            if (unbounded && !bounds.IsEmpty)
            {
                // Exact bounds where the conservative ones gave up: a little margin for snapping and antialiasing.
                bounds.Inflate(2, 2);
            }

            return bounds;
        }

        // A visual's exact content bounds and its descendants', each grown by its own effect's reach, in its own space.
        private Rect ExtentWithEffects(VisualResource visual, Matrix transform, int depth)
        {
            if (depth > 256 || IsHidden(visual))
            {
                return Rect.Empty;
            }

            Rect bounds = visual.Content switch
            {
                RenderDataResource renderData => BoundsCalculator.RenderData(renderData, transform),
                DrawingResource drawing => BoundsCalculator.Drawing(drawing, transform),
                _ => Rect.Empty,
            };

            if (visual.IsViewport3D && !visual.Viewport.IsEmpty)
            {
                bounds.Union(Rect.Transform(visual.Viewport, transform));
            }

            if (visual.Glass is { } glass)
            {
                bounds.Union(Rect.Transform(glass.Reach, transform));
            }

            foreach (VisualResource child in visual.Children)
            {
                Matrix childTransform = child.LocalTransform * transform;
                Rect childBounds = ExtentWithEffects(child, childTransform, depth + 1);
                if (child.Clip is { } clip && child.Effect is null)
                {
                    childBounds.Intersect(Rect.Transform(clip.GetBounds(Tolerance), childTransform));
                }

                bounds.Union(childBounds);
            }

            if (visual.Effect is { } effect && !bounds.IsEmpty)
            {
                Rect grown = effect.Inflate(bounds, Math.Max(Scale(transform), 1e-3));
                if (!grown.IsEmpty)
                {
                    bounds = grown;
                }
            }

            return bounds;
        }

        /// <summary>Composites a cache bitmap (its map to the device moved by <paramref name="shift"/>, a layer's origin).</summary>
        private void CompositeCache(CacheFrame frame, Matrix shift, double opacity)
        {
            if (frame.Hidden || opacity <= 0)
            {
                return;
            }

            BitmapCacheStore.Entry entry = frame.Entry;
            Projective map = Normalize(frame.CacheToDevice * new Projective(shift), frame.Snaps);
            if (!map.TryInvert(out Projective inverse))
            {
                return;
            }

            var polygon = new Engine.Polygon(Engine.FillRule.NonZero);
            var corners = new System.Drawing.PointF[4];
            for (int i = 0; i < 4; i++)
            {
                double x = i is 1 or 2 ? entry.Width : 0, y = i >= 2 ? entry.Height : 0;
                if (!(map.WeightOf(x, y) > 1e-3))
                {
                    // At or behind the eye.
                    return;
                }

                Point p = map.Transform(x, y);
                corners[i] = new System.Drawing.PointF((float)Quantize(p.X), (float)Quantize(p.Y));
            }

            polygon.Contours.Add(corners);
            bool translation = map.IsAffine && map.M11 == 1 && map.M22 == 1 && map.M12 == 0 && map.M21 == 0 && map.M31 == Math.Round(map.M31) && map.M32 == Math.Round(map.M32);
            _surface.FillPolygon(polygon, new CachePaint(entry, inverse, opacity), antialias: !translation);
            global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordBitmapCacheComposite();
        }
    }
}
