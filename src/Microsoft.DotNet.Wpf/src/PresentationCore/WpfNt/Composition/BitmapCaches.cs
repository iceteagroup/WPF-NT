// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using MS.Internal.WpfNt.Composition.Resources;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// A projective transform of the plane (3x3, row vectors as WPF's <see cref="Matrix"/>): a point (x, y) maps to
    /// (X / W, Y / W) with [X Y W] = [x y 1] * M. Affine transforms have M13 = M23 = 0, M33 = 1.
    /// </summary>
    internal readonly struct Projective
    {
        internal double M11 { get; }

        internal double M12 { get; }

        internal double M13 { get; }

        internal double M21 { get; }

        internal double M22 { get; }

        internal double M23 { get; }

        internal double M31 { get; }

        internal double M32 { get; }

        internal double M33 { get; }

        internal Projective(double m11, double m12, double m13, double m21, double m22, double m23, double m31, double m32, double m33)
        {
            M11 = m11;
            M12 = m12;
            M13 = m13;
            M21 = m21;
            M22 = m22;
            M23 = m23;
            M31 = m31;
            M32 = m32;
            M33 = m33;
        }

        internal Projective(Matrix m)
            : this(m.M11, m.M12, 0, m.M21, m.M22, 0, m.OffsetX, m.OffsetY, 1)
        {
        }

        internal static Projective Identity => new(1, 0, 0, 0, 1, 0, 0, 0, 1);

        /// <summary>Gets whether it is affine (no perspective).</summary>
        internal bool IsAffine => M13 == 0 && M23 == 0 && M33 == 1;

        /// <summary>The affine part (exact for affine transforms).</summary>
        internal Matrix Affine => new(M11 / M33, M12 / M33, M21 / M33, M22 / M33, M31 / M33, M32 / M33);

        /// <summary>Applies <paramref name="a"/>, then <paramref name="b"/>.</summary>
        public static Projective operator *(Projective a, Projective b) => new(
            (a.M11 * b.M11) + (a.M12 * b.M21) + (a.M13 * b.M31),
            (a.M11 * b.M12) + (a.M12 * b.M22) + (a.M13 * b.M32),
            (a.M11 * b.M13) + (a.M12 * b.M23) + (a.M13 * b.M33),
            (a.M21 * b.M11) + (a.M22 * b.M21) + (a.M23 * b.M31),
            (a.M21 * b.M12) + (a.M22 * b.M22) + (a.M23 * b.M32),
            (a.M21 * b.M13) + (a.M22 * b.M23) + (a.M23 * b.M33),
            (a.M31 * b.M11) + (a.M32 * b.M21) + (a.M33 * b.M31),
            (a.M31 * b.M12) + (a.M32 * b.M22) + (a.M33 * b.M32),
            (a.M31 * b.M13) + (a.M32 * b.M23) + (a.M33 * b.M33));

        /// <summary>The homogeneous weight of a point (positive in front of the eye).</summary>
        internal double WeightOf(double x, double y) => (x * M13) + (y * M23) + M33;

        /// <summary>Maps a point (its weight must be positive).</summary>
        internal Point Transform(double x, double y)
        {
            double w = WeightOf(x, y);
            return new Point(((x * M11) + (y * M21) + M31) / w, ((x * M12) + (y * M22) + M32) / w);
        }

        /// <summary>The inverse (adjugate; scale is irrelevant for a projective map), or false when singular.</summary>
        internal bool TryInvert(out Projective inverse)
        {
            double a = (M22 * M33) - (M23 * M32), b = (M13 * M32) - (M12 * M33), c = (M12 * M23) - (M13 * M22);
            double det = (M11 * a) + (M21 * b) + (M31 * c);
            if (!(Math.Abs(det) > 1e-300) || !double.IsFinite(det))
            {
                inverse = default;
                return false;
            }

            inverse = new Projective(
                a / det, b / det, c / det,
                ((M23 * M31) - (M21 * M33)) / det, ((M11 * M33) - (M13 * M31)) / det, ((M13 * M21) - (M11 * M23)) / det,
                ((M21 * M32) - (M22 * M31)) / det, ((M12 * M31) - (M11 * M32)) / det, ((M11 * M22) - (M12 * M21)) / det);
            return true;
        }

        /// <summary>
        /// The bounds of a rectangle mapped (its four corners), or empty when a corner lies at or behind the eye
        /// (weight below <paramref name="minimumWeight"/>).
        /// </summary>
        internal Rect TransformBounds(Rect rect, double minimumWeight = 1e-3)
        {
            if (rect.IsEmpty)
            {
                return Rect.Empty;
            }

            Rect bounds = Rect.Empty;
            for (int i = 0; i < 4; i++)
            {
                double x = (i & 1) == 0 ? rect.Left : rect.Right, y = (i & 2) == 0 ? rect.Top : rect.Bottom;
                if (!(WeightOf(x, y) >= minimumWeight))
                {
                    return Rect.Empty;
                }

                bounds.Union(Transform(x, y));
            }

            return bounds;
        }
    }

    /// <summary>
    /// The bitmap caches of a window target (WPF's <c>BitmapCache</c>, milcore's cached visual surfaces): a visual whose
    /// <c>CacheMode</c> is a bitmap cache renders its content and descendants once into a bitmap at its local scale times
    /// <c>RenderAtScale</c>, and frames composite that bitmap through the visual's transform and opacity until something
    /// inside the visual changes (the damage pass marks it, <see cref="RenderWalker"/>). Bounded by memory, least
    /// recently used dropped first (<c>WPFNT_BITMAP_CACHE_MB</c>, 64 MB); <c>WPFNT_BITMAP_CACHE=0</c> draws cached
    /// visuals directly. Composition thread only.
    /// </summary>
    internal sealed class BitmapCacheStore
    {
        /// <summary>Whether bitmap caches are used (<c>WPFNT_BITMAP_CACHE=0</c> turns them off).</summary>
        internal static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("WPFNT_BITMAP_CACHE") != "0";

        /// <summary>The most bytes the caches of one window keep (<c>WPFNT_BITMAP_CACHE_MB</c>).</summary>
        internal long Budget { get; set; } = (Environment.GetEnvironmentVariable("WPFNT_BITMAP_CACHE_MB") is { } mb && long.TryParse(mb, out long value) && value > 0 ? value : 64) * 1024 * 1024;

        /// <summary>The largest side of a cache bitmap, in pixels (larger visuals are drawn directly).</summary>
        internal const int MaxSide = 8192;

        private readonly Dictionary<VisualResource, Entry> _entries = new();

        /// <summary>
        /// The visuals drawn through their cache, and those with a cache mode still drawn directly: a cache is made once
        /// the visual's own transform or opacity changes in a frame while nothing inside it does (a cache for a visual
        /// that does not move would only cost; one for a one-frame change would cost a render and a composite).
        /// </summary>
        private readonly HashSet<VisualResource> _active = new();
        private readonly HashSet<VisualResource> _pending = new();
        private readonly List<VisualResource> _promoted = new();
        private long _bytes;
        private long _use;

        /// <summary>Gets the bytes the caches hold.</summary>
        internal long Bytes => _bytes;

        /// <summary>Gets the number of caches held.</summary>
        internal int Count => _entries.Count;

        /// <summary>A cache bitmap: the visual's local space scaled by (<see cref="ScaleX"/>, <see cref="ScaleY"/>), its pixel (0, 0) at local (<see cref="OriginX"/>, <see cref="OriginY"/>) / scale.</summary>
        internal sealed class Entry
        {
            internal byte[] Pixels => Surface.Pixels;
            internal RenderSurface Surface { get; set; }
            internal int Width { get; set; }
            internal int Height { get; set; }
            internal double ScaleX { get; set; }
            internal double ScaleY { get; set; }
            internal double OriginX { get; set; }
            internal double OriginY { get; set; }
            internal double RenderAtScale { get; set; }

            /// <summary>The fraction of a device pixel of the visual's position at rest when the cache was rendered.</summary>
            internal double FractionX { get; set; }
            internal double FractionY { get; set; }
            internal bool Valid { get; set; }
            internal long LastUse { get; set; }

            /// <summary>Maps the bitmap's pixel space to the visual's local space.</summary>
            internal Matrix ToLocal => new(1 / ScaleX, 0, 0, 1 / ScaleY, OriginX / ScaleX, OriginY / ScaleY);

            internal ReadOnlySpan<uint> Texels => Surface.Texels;
        }

        /// <summary>Gets whether a visual (with a cache mode) is drawn through its cache.</summary>
        internal bool IsActive(VisualResource visual) => _active.Contains(visual);

        /// <summary>Records a visual with a cache mode drawn directly (damage pass).</summary>
        internal void MarkPending(VisualResource visual)
        {
            if (!_active.Contains(visual))
            {
                _pending.Add(visual);
            }
        }

        /// <summary>
        /// Before a damage pass: the visuals drawn directly whose only change is their own (<paramref name="movedOnly"/>:
        /// transform, offset or opacity) are drawn through a cache from this frame on (they are redrawn where they were
        /// and are anyway).
        /// </summary>
        internal void Promote(Func<VisualResource, bool> movedOnly)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            _promoted.Clear();
            foreach (VisualResource visual in _pending)
            {
                if (visual.IsDeleted || visual.CacheMode is null || movedOnly(visual))
                {
                    _promoted.Add(visual);
                }
            }

            foreach (VisualResource visual in _promoted)
            {
                _pending.Remove(visual);
                if (!visual.IsDeleted && visual.CacheMode is not null)
                {
                    _active.Add(visual);
                }
            }

            _promoted.Clear();
        }

        /// <summary>Gets a visual's cache, or null.</summary>
        internal Entry Find(VisualResource visual) => _entries.TryGetValue(visual, out Entry entry) ? entry : null;

        /// <summary>Marks a visual's cache as out of date (something inside it changed).</summary>
        internal void Invalidate(VisualResource visual)
        {
            if (_entries.TryGetValue(visual, out Entry entry))
            {
                entry.Valid = false;
            }
        }

        /// <summary>Marks every cache as out of date (a frame whose changes are not tracked).</summary>
        internal void InvalidateAll()
        {
            foreach (Entry entry in _entries.Values)
            {
                entry.Valid = false;
            }
        }

        /// <summary>
        /// Gets a visual's cache sized for a bitmap of <paramref name="width"/> x <paramref name="height"/> pixels, its
        /// pixels cleared (reused when the size is the same), making room for it; null when it does not fit the budget.
        /// </summary>
        /// <param name="gpu">Whether the surface it is drawn on is on the GPU (<see cref="RenderSurface.OnGpu"/>): the cache is there too.</param>
        internal Entry Prepare(VisualResource visual, int width, int height, bool gpu = false)
        {
            long bytes = (long)width * height * 4;
            if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || bytes > Budget)
            {
                Remove(visual);
                return null;
            }

            if (_entries.TryGetValue(visual, out Entry entry) && entry.Width == width && entry.Height == height && !gpu && entry.Surface.Pixels is not null)
            {
                // Also of a cache that a paint took to the GPU.
                entry.Surface = new RenderSurface(entry.Surface.Pixels, width, height, width * 4);
                Array.Clear(entry.Surface.Pixels, 0, (int)bytes);
                entry.LastUse = ++_use;
                return entry;
            }

            Remove(visual);
            MakeRoom(bytes);
            entry = new Entry { Width = width, Height = height, LastUse = ++_use };
            entry.Surface = gpu ? new RenderSurface(width, height) : new RenderSurface(GC.AllocateArray<byte>((int)bytes, pinned: true), width, height, width * 4);
            _entries[visual] = entry;
            _bytes += bytes;
            global::WpfNt.Platform.Diagnostics.RenderStatistics.SetBitmapCacheBytes(_bytes);
            return entry;
        }

        /// <summary>Records a use of a cache (least recently used caches go first).</summary>
        internal void Touch(Entry entry) => entry.LastUse = ++_use;

        /// <summary>Drops a visual's cache.</summary>
        internal void Remove(VisualResource visual)
        {
            if (_entries.Remove(visual, out Entry entry))
            {
                _bytes -= (long)entry.Width * entry.Height * 4;
                entry.Surface.Release();
                global::WpfNt.Platform.Diagnostics.RenderStatistics.SetBitmapCacheBytes(_bytes);
            }
        }

        /// <summary>Drops every cache.</summary>
        internal void Clear()
        {
            _active.Clear();
            _pending.Clear();
            _entries.Clear();
            _bytes = 0;
            global::WpfNt.Platform.Diagnostics.RenderStatistics.SetBitmapCacheBytes(0);
        }

        private readonly List<VisualResource> _stale = new();

        /// <summary>
        /// After a damage pass: the caches of visuals it did not reach (removed from the tree, or inside a hidden
        /// ancestor, where what changed inside them is not seen) are dropped.
        /// </summary>
        internal void InvalidateUnreached(long pass)
        {
            if (_entries.Count + _active.Count + _pending.Count == 0)
            {
                return;
            }

            _stale.Clear();
            foreach (KeyValuePair<VisualResource, Entry> pair in _entries)
            {
                if (pair.Key.LastDamagePass != pass)
                {
                    _stale.Add(pair.Key);
                }
            }

            foreach (VisualResource visual in _active)
            {
                if (visual.LastDamagePass != pass)
                {
                    _stale.Add(visual);
                }
            }

            foreach (VisualResource visual in _pending)
            {
                if (visual.LastDamagePass != pass)
                {
                    _stale.Add(visual);
                }
            }

            foreach (VisualResource visual in _stale)
            {
                Remove(visual);
                _active.Remove(visual);
                _pending.Remove(visual);
            }

            _stale.Clear();
        }

        /// <summary>After a frame: drops the caches of visuals that no longer have a cache mode or were deleted.</summary>
        internal void Sweep()
        {
            _stale.Clear();
            foreach (KeyValuePair<VisualResource, Entry> pair in _entries)
            {
                if (pair.Key.IsDeleted || pair.Key.CacheMode is null)
                {
                    _stale.Add(pair.Key);
                }
            }

            foreach (VisualResource visual in _active)
            {
                if (visual.IsDeleted || visual.CacheMode is null)
                {
                    _stale.Add(visual);
                }
            }

            foreach (VisualResource visual in _stale)
            {
                Remove(visual);
                _active.Remove(visual);
                _pending.Remove(visual);
            }

            _stale.Clear();
        }

        // Least recently used first, until the new cache fits.
        private void MakeRoom(long bytes)
        {
            while (_bytes + bytes > Budget && _entries.Count > 0)
            {
                VisualResource oldest = null;
                long use = long.MaxValue;
                foreach (KeyValuePair<VisualResource, Entry> pair in _entries)
                {
                    if (pair.Value.LastUse < use)
                    {
                        use = pair.Value.LastUse;
                        oldest = pair.Key;
                    }
                }

                Remove(oldest);
                global::WpfNt.Platform.Diagnostics.RenderStatistics.RecordBitmapCacheEviction();
            }
        }
    }

    /// <summary>
    /// Samples a cache bitmap through a projective map from device pixels to bitmap pixels: bilinear (texel centers at
    /// half pixels, transparent outside the bitmap), times an opacity. A map that is a whole-pixel translation samples
    /// texels exactly (as a layer is composited).
    /// </summary>
    internal sealed class CachePaint : System.Drawing.Engine.Paint.ICopyPaintSource, System.Drawing.Engine.Paint.ICanvasPaintSource
    {
        private readonly BitmapCacheStore.Entry _entry;
        private readonly Projective _deviceToCache;
        private readonly uint _alpha;
        private readonly bool _translation;
        private readonly int _dx;
        private readonly int _dy;
        private readonly bool _shift;
        private readonly uint _wx;
        private readonly uint _wy;

        /// <param name="entry">The cache.</param>
        /// <param name="deviceToCache">Maps device pixel coordinates to the cache's.</param>
        /// <param name="opacity">The opacity.</param>
        internal CachePaint(BitmapCacheStore.Entry entry, Projective deviceToCache, double opacity)
        {
            _entry = entry;
            _deviceToCache = deviceToCache;
            _alpha = (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 256);
            Projective m = deviceToCache;
            if (m.IsAffine && m.M11 == 1 && m.M22 == 1 && m.M12 == 0 && m.M21 == 0 && m.M31 == Math.Round(m.M31) && m.M32 == Math.Round(m.M32))
            {
                _translation = true;
                _dx = (int)m.M31;
                _dy = (int)m.M32;
            }
            else if (m.IsAffine && m.M11 == 1 && m.M22 == 1 && m.M12 == 0 && m.M21 == 0 && Math.Abs(m.M31) < 1 << 24 && Math.Abs(m.M32) < 1 << 24)
            {
                // Moved by a fraction of a pixel (a slide): the same bilinear weights for every pixel.
                _shift = true;
                double fx = Math.Floor(m.M31), fy = Math.Floor(m.M32);
                _dx = (int)fx;
                _dy = (int)fy;
                _wx = (uint)Math.Round((m.M31 - fx) * 256);
                _wy = (uint)Math.Round((m.M32 - fy) * 256);
            }
        }

        public bool IsOpaque => false;

        public bool TryGetSource(out System.Drawing.Engine.Pixels.PixelBuffer source, out int dx, out int dy)
        {
            (source, dx, dy) = (_entry.Surface.Buffer, -_dx, -_dy);
            return _translation && _alpha >= 256;
        }

        public bool TryGetScaled(out System.Drawing.Engine.Pixels.PixelBuffer source, out int dx, out int dy, out System.Numerics.Vector4 factors, out bool ofAlpha)
        {
            (source, dx, dy, factors, ofAlpha) = (_entry.Surface.Buffer, -_dx, -_dy, new System.Numerics.Vector4(_alpha / 256f), false);
            return _translation;
        }

        /// <summary>Describes the bitmap for the GPU (its edge is transparent: a pixel of margin).</summary>
        public bool TryDescribe(out System.Drawing.Engine.Paint.CanvasPaint paint)
        {
            Projective m = _deviceToCache;
            double width = _entry.Width, height = _entry.Height;
            paint = new System.Drawing.Engine.Paint.CanvasPaint
            {
                Kind = System.Drawing.Engine.Paint.CanvasPaintKind.Image,
                XX = m.M11 / width,
                XY = m.M12 / height,
                YX = m.M21 / width,
                YY = m.M22 / height,
                X0 = m.M31 / width,
                Y0 = m.M32 / height,
                Image = _entry.Surface.Buffer,
                Size = new System.Numerics.Vector2(_entry.Width, _entry.Height),
                Transparent = true,
                Opacity = _alpha / 256f,
            };
            return m.IsAffine && !_translation;
        }

        public void GetSpan(int x, int y, Span<uint> destination)
        {
            ReadOnlySpan<uint> texels = _entry.Texels;
            int width = _entry.Width, height = _entry.Height;
            if (_translation)
            {
                int ty = y + _dy;
                if ((uint)ty >= (uint)height)
                {
                    destination.Clear();
                    return;
                }

                ReadOnlySpan<uint> row = texels.Slice(ty * width, width);
                for (int i = 0; i < destination.Length; i++)
                {
                    int tx = x + i + _dx;
                    destination[i] = (uint)tx < (uint)width ? Layer.Scale(row[tx], _alpha) : 0;
                }

                return;
            }

            if (_shift)
            {
                Shifted(texels, width, height, x, y, destination);
                return;
            }

            Projective m = _deviceToCache;
            double py = y + 0.5;
            for (int i = 0; i < destination.Length; i++)
            {
                double px = x + i + 0.5;
                double w = (px * m.M13) + (py * m.M23) + m.M33;
                if (!(w > 0))
                {
                    destination[i] = 0;
                    continue;
                }

                double u = (((px * m.M11) + (py * m.M21) + m.M31) / w) - 0.5;
                double v = (((px * m.M12) + (py * m.M22) + m.M32) / w) - 0.5;
                destination[i] = Layer.Scale(Bilinear(texels, width, height, u, v), _alpha);
            }
        }

        private void Shifted(ReadOnlySpan<uint> texels, int width, int height, int x, int y, Span<uint> destination)
        {
            int ty = y + _dy;
            if (ty < -1 || ty >= height)
            {
                destination.Clear();
                return;
            }

            ReadOnlySpan<uint> top = (uint)ty < (uint)height ? texels.Slice(ty * width, width) : default;
            ReadOnlySpan<uint> bottom = (uint)(ty + 1) < (uint)height ? texels.Slice((ty + 1) * width, width) : default;
            uint wx = _wx, wy = _wy;
            for (int i = 0; i < destination.Length; i++)
            {
                int tx = x + i + _dx;
                if (tx < -1 || tx >= width)
                {
                    destination[i] = 0;
                    continue;
                }

                uint a = (uint)tx < (uint)top.Length ? top[tx] : 0, b = (uint)(tx + 1) < (uint)top.Length ? top[tx + 1] : 0;
                uint c = (uint)tx < (uint)bottom.Length ? bottom[tx] : 0, d = (uint)(tx + 1) < (uint)bottom.Length ? bottom[tx + 1] : 0;
                destination[i] = Layer.Scale(Lerp(Lerp(a, b, wx), Lerp(c, d, wx), wy), _alpha);
            }
        }

        // Bilinear between the four texels around (u, v) (texel centers at whole coordinates here); outside is transparent.
        private static uint Bilinear(ReadOnlySpan<uint> texels, int width, int height, double u, double v)
        {
            if (!(u > -1 && v > -1 && u < width && v < height))
            {
                return 0;
            }

            double fu = Math.Floor(u), fv = Math.Floor(v);
            int x0 = (int)fu, y0 = (int)fv;
            uint wx = (uint)Math.Round((u - fu) * 256), wy = (uint)Math.Round((v - fv) * 256);
            uint c00 = Fetch(texels, width, height, x0, y0), c10 = Fetch(texels, width, height, x0 + 1, y0);
            uint c01 = Fetch(texels, width, height, x0, y0 + 1), c11 = Fetch(texels, width, height, x0 + 1, y0 + 1);
            return Lerp(Lerp(c00, c10, wx), Lerp(c01, c11, wx), wy);
        }

        private static uint Fetch(ReadOnlySpan<uint> texels, int width, int height, int x, int y) =>
            (uint)x < (uint)width && (uint)y < (uint)height ? texels[(y * width) + x] : 0;

        // a + (b - a) * w / 256 per channel (premultiplied).
        private static uint Lerp(uint a, uint b, uint w)
        {
            if (w == 0 || a == b)
            {
                return a;
            }

            if (w >= 256)
            {
                return b;
            }

            uint iw = 256 - w;
            uint rb = ((((a & 0x00FF00FF) * iw) + ((b & 0x00FF00FF) * w)) >> 8) & 0x00FF00FF;
            uint ag = ((((a >> 8) & 0x00FF00FF) * iw) + (((b >> 8) & 0x00FF00FF) * w)) & 0xFF00FF00;
            return ag | rb;
        }
    }
}
