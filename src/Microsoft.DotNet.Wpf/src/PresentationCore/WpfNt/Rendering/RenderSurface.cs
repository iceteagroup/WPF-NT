// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Drawing;
using System.Drawing.Engine.Geometry;
using System.Drawing.Engine.Pixels;
using System.Drawing.Engine.Raster;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// A 32-bit premultiplied BGRA surface the composition engine draws on, backed by the SDM engine's compositor
    /// (docs/PLAN.md, section 4.5).
    /// </summary>
    internal sealed unsafe class RenderSurface
    {
        /// <summary>WPF's pixel model: pixel <c>x</c> covers [x, x + 1).</summary>
        private const float PixelCenter = 0.5f;

        private PixelBuffer _buffer;
        private Compositor _compositor;

        /// <summary>Whether the drawing may go to the GPU, where SDM's package then keeps the pixels until something reads them.</summary>
        private readonly bool _gpu;

        /// <param name="pinnedPixels">Pixel memory allocated on the pinned object heap.</param>
        internal RenderSurface(byte[] pinnedPixels, int width, int height, int stride)
        {
            Pixels = pinnedPixels;
            Width = width;
            Height = height;
            Stride = stride;
            _buffer = new PixelBuffer(width, height, PixelLayout.Format32bppPArgb, (IntPtr)Unsafe.AsPointer(ref pinnedPixels[0]), stride);
            _compositor = new Compositor(_buffer);
        }

        /// <summary>Creates the surface of a bitmap over <paramref name="pinnedPixels"/> that a window may show from the GPU.</summary>
        internal RenderSurface(byte[] pinnedPixels, Bitmap bitmap, int stride)
        {
            Pixels = pinnedPixels;
            Width = bitmap.Width;
            Height = bitmap.Height;
            Stride = stride;
            _gpu = true;
            _buffer = bitmap.WritableRaster;
            _compositor = new Compositor(_buffer);
        }

        /// <summary>
        /// Creates a transparent surface that may be on the GPU, for content drawn onto one that is: its memory exists only
        /// when something on the CPU needs it.
        /// </summary>
        internal RenderSurface(int width, int height)
        {
            Width = width;
            Height = height;
            Stride = width * 4;
            _gpu = true;
            _buffer = new PixelBuffer(width, height, PixelLayout.Format32bppPArgb);
            _compositor = new Compositor(_buffer);
        }

        /// <summary>Gets the memory the surface was made over, or null. <see cref="Texels"/> has the pixels wherever they are.</summary>
        internal byte[] Pixels { get; }

        /// <summary>Gets the pixels as SDM's buffer.</summary>
        internal PixelBuffer Buffer => _buffer;

        /// <summary>Gets whether the pixels are on the GPU.</summary>
        internal bool OnGpu => _buffer.Remote is not null;

        /// <summary>Gets the pixels in memory: they come back from the GPU when they are there.</summary>
        internal Span<uint> Texels => MemoryMarshal.Cast<byte, uint>(_buffer.Span);

        /// <summary>
        /// Lets the next drawing in <paramref name="area"/> go to the GPU, or to memory: when the package is off, has
        /// failed, or the area is too small to take the pixels there.
        /// </summary>
        /// <returns>Whether the GPU draws.</returns>
        internal bool Open(Rectangle area)
        {
            if (!_gpu)
            {
                return false;
            }

            PictureCanvas canvas = System.Drawing.Engine.PixelAccelerator.Current?.TryOpen(_buffer, area, System.Drawing.Engine.AcceleratorMode.Default);
            _compositor.Canvas = canvas;
            return canvas is not null;
        }

        private void Open()
        {
            if (_gpu)
            {
                var whole = new Rectangle(0, 0, Width, Height);
                Open(_compositor.Clip is { } clip ? Rectangle.Intersect(whole, clip.Bounds) : whole);
            }
        }

        /// <summary>Replaces the pixels of a rectangle by a premultiplied color.</summary>
        internal void Clear(Rectangle area, uint color)
        {
            area.Intersect(new Rectangle(0, 0, Width, Height));
            if (area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            if (Open(area))
            {
                IShapeCanvas canvas = _compositor.Canvas;
                canvas.Begin(null, color, opaque: (color >> 24) == 255, copy: true, gamma: false, additive: false);
                canvas.Fill(area.X, area.Y, area.Width, area.Height, 255);
                canvas.End();
                return;
            }

            Span<uint> texels = Texels;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                texels.Slice((y * (Stride / 4)) + area.Left, area.Width).Fill(color);
            }
        }

        /// <summary>Moves the pixels of <paramref name="source"/>; false when they are in memory (nothing changed).</summary>
        internal bool TryMove(Rectangle source, int dx, int dy) =>
            _buffer.Remote is { } remote
            && remote.TryMove(Rectangle.Union(source, new Rectangle(source.X + dx, source.Y + dy, source.Width, source.Height)), dx, dy);

        /// <summary>Multiplies the pixels by the alpha of a surface of the same size, on the GPU; false when that is not possible (nothing changed).</summary>
        internal bool TryKeepInside(RenderSurface mask) =>
            Open(new Rectangle(0, 0, Width, Height)) && ((PictureCanvas)_compositor.Canvas).TryKeepInside(mask._buffer);

        /// <summary>
        /// Blurs the pixels on the GPU and leaves them there; false when they are not there (nothing changed).
        /// </summary>
        /// <param name="deviation">The standard deviation.</param>
        /// <param name="tint">A premultiplied color that replaces those of the pixels, for a shadow.</param>
        internal bool TryBlur(float deviation, uint? tint) =>
            OnGpu && System.Drawing.Engine.PixelAccelerator.Current?.TryBlurRemote(
                _buffer, new Rectangle(0, 0, Width, Height), deviation, BlurEdge.Transparent, tint, System.Drawing.Engine.AcceleratorMode.Default) == true;

        /// <summary>Frees the pixels of a surface that is not used any more, on the GPU too.</summary>
        internal void Release()
        {
            if (Pixels is null)
            {
                _buffer.Release();
            }
        }

        internal int Width { get; }

        internal int Height { get; }

        internal int Stride { get; }

        /// <summary>
        /// Gets or sets whether text outlines crossing the left side of the clip are tracked (<see cref="EdgeNeeded"/>):
        /// the dirty rectangles of window frames.
        /// </summary>
        internal bool TrackEdges { get; set; }

        /// <summary>
        /// Gets or sets the leftmost pixel column of the text outlines drawn while <see cref="TrackEdges"/> that cross the
        /// left side of the clip with edges that are not vertical (int.MaxValue: none). WPF NT's glyph rasterizer
        /// (<see cref="GlyphRasterizer"/>, for runs not drawn from the glyph cache) measures a mask from its left pixel
        /// within the clip, so a run cut by the clip can round differently from a whole redraw. SDM's rasterizer (shapes,
        /// clips) is exact under any clip since SDM 2f6c71e2 (fixed-point covers) and is not tracked.
        /// </summary>
        internal int EdgeNeeded { get; set; } = int.MaxValue;

        /// <summary>Tracks text outlines about to be rasterized within the clip (<see cref="EdgeNeeded"/>).</summary>
        internal void TrackEdge(System.Collections.Generic.IReadOnlyList<PointF[]> contours)
        {
            if (!TrackEdges || _compositor.Clip is not { } clip)
            {
                return;
            }

            Rectangle bounds = clip.Bounds;
            int left = bounds.Left;
            if (left <= 0)
            {
                return;
            }

            // The slanted edges in the clip's rows that reach left of it (the rasterizer clips edges to its rows first).
            // A shape that ends left of the clip draws nothing in it (its edges, folded onto the clip's left side,
            // cancel), as in a whole redraw right of it.
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (PointF[] contour in contours)
            {
                for (int i = 0; i < contour.Length; i++)
                {
                    PointF p = contour[i], q = contour[i == 0 ? contour.Length - 1 : i - 1];
                    max = MathF.Max(max, p.X);
                    float x = MathF.Min(p.X, q.X);
                    if (p.X != q.X && p.Y != q.Y && x < left && MathF.Max(p.Y, q.Y) > bounds.Top && MathF.Min(p.Y, q.Y) < bounds.Bottom)
                    {
                        min = MathF.Min(min, x);
                    }
                }
            }

            if (min < left && max > left)
            {
                EdgeNeeded = Math.Min(EdgeNeeded, (int)MathF.Max(0, MathF.Floor(min)));
            }
        }

        /// <summary>Fills a polygon (device coordinates) with a straight (non-premultiplied) sRGB color, 0xAARRGGBB.</summary>
        internal void FillPolygon(Polygon polygon, uint argb, bool antialias)
        {
            if ((argb >> 24) == 0 || polygon.Contours.Count == 0)
            {
                return;
            }

            Open();
            _compositor.SetSource(argb);
            if (TryFillAxisRectangle(polygon, antialias))
            {
                return;
            }

            _compositor.FillPolygon(polygon, antialias, PixelCenter);
        }

        /// <summary>
        /// Gets or sets whether the fast paths for simple primitives are used (<c>WPFNT_RENDER_FAST_PATHS=0</c> turns
        /// them off, for measurements): pixel-aligned rectangles filled as runs, rectangular clips without a coverage
        /// mask, solid paints as colors. They draw the same pixels as the general paths.
        /// </summary>
        internal static bool FastPaths { get; set; } = Environment.GetEnvironmentVariable("WPFNT_RENDER_FAST_PATHS") != "0";

        /// <summary>
        /// Fills a polygon that is one axis-aligned rectangle on whole pixels with the current source as runs (no edges
        /// built, sorted and swept): SDM's <c>FillAxisRectangle</c>, the coverage the rasterizer gives the same
        /// rectangle. False when the polygon is not such a rectangle (nothing drawn).
        /// </summary>
        private bool TryFillAxisRectangle(Polygon polygon, bool antialias)
        {
            if (!FastPaths)
            {
                return false;
            }

            if (polygon.Contours.Count == 2)
            {
                return TryFillAxisRing(polygon, antialias);
            }

            if (polygon.Contours.Count != 1 || !IsAxisRectangle(polygon.Contours[0], out float left, out float top, out float right, out float bottom))
            {
                return false;
            }

            return _compositor.FillAxisRectangle(left, top, right, bottom, antialias, PixelCenter);
        }

        /// <summary>
        /// Fills the outline of a rectangle (a pen's stroke of a rectangle or a line: an outer and an inner axis-aligned
        /// rectangle on whole pixels, wound against each other) as the four strips between them, each as runs: every
        /// pixel of the ring is covered wholly and once, as the rasterizer covers it. False when the polygon is not such
        /// a ring (nothing drawn).
        /// </summary>
        private bool TryFillAxisRing(Polygon polygon, bool antialias)
        {
            PointF[] a = polygon.Contours[0], b = polygon.Contours[1];
            if (!IsAxisRectangle(a, out float al, out float at, out float ar, out float ab) || !IsAxisRectangle(b, out float bl, out float bt, out float br, out float bb)
                || !OnPixels(al, at, ar, ab) || !OnPixels(bl, bt, br, bb))
            {
                return false;
            }

            // Which is outside, and the winding: with the nonzero rule the inner one must turn the other way.
            bool aOuter = al <= bl && at <= bt && ar >= br && ab >= bb;
            bool bOuter = bl <= al && bt <= at && br >= ar && bb >= ab;
            if (!aOuter && !bOuter)
            {
                return false;
            }

            if (polygon.FillRule == FillRule.NonZero && MathF.Sign(SignedArea(a)) == MathF.Sign(SignedArea(b)))
            {
                return false;
            }

            (float ol, float ot, float or, float ob, float il, float it, float ir, float ib) = aOuter ? (al, at, ar, ab, bl, bt, br, bb) : (bl, bt, br, bb, al, at, ar, ab);
            if (ir <= il || ib <= it)
            {
                // No hole: the outer rectangle (a degenerate inner one adds no winding).
                return _compositor.FillAxisRectangle(ol, ot, or, ob, antialias, PixelCenter);
            }

            return _compositor.FillAxisRectangle(ol, ot, or, it, antialias, PixelCenter)
                && _compositor.FillAxisRectangle(ol, ib, or, ob, antialias, PixelCenter)
                && _compositor.FillAxisRectangle(ol, it, il, ib, antialias, PixelCenter)
                && _compositor.FillAxisRectangle(ir, it, or, ib, antialias, PixelCenter);
        }

        private static bool OnPixels(float left, float top, float right, float bottom) =>
            left == MathF.Floor(left) && top == MathF.Floor(top) && right == MathF.Floor(right) && bottom == MathF.Floor(bottom)
            && MathF.Abs(left) < 1 << 24 && MathF.Abs(top) < 1 << 24 && MathF.Abs(right) < 1 << 24 && MathF.Abs(bottom) < 1 << 24;

        private static float SignedArea(PointF[] contour)
        {
            float area = 0;
            for (int i = 0, j = contour.Length - 1; i < contour.Length; j = i++)
            {
                area += (contour[j].X * contour[i].Y) - (contour[i].X * contour[j].Y);
            }

            return area;
        }

        /// <summary>Whether a contour is an axis-aligned rectangle (four corners, either orientation), and its sides.</summary>
        internal static bool IsAxisRectangle(PointF[] contour, out float left, out float top, out float right, out float bottom)
        {
            left = top = right = bottom = 0;
            if (contour.Length != 4)
            {
                return false;
            }

            PointF a = contour[0], b = contour[1], c = contour[2], d = contour[3];
            bool horizontalFirst = a.Y == b.Y && b.X == c.X && c.Y == d.Y && d.X == a.X;
            bool verticalFirst = a.X == b.X && b.Y == c.Y && c.X == d.X && d.Y == a.Y;
            if (!horizontalFirst && !verticalFirst)
            {
                return false;
            }

            left = MathF.Min(a.X, c.X);
            right = MathF.Max(a.X, c.X);
            top = MathF.Min(a.Y, c.Y);
            bottom = MathF.Max(a.Y, c.Y);
            return float.IsFinite(left) && float.IsFinite(right) && float.IsFinite(top) && float.IsFinite(bottom);
        }

        /// <summary>Whether a polygon is one axis-aligned rectangle with sides on whole pixels, and that rectangle.</summary>
        private static bool IsPixelRectangle(Polygon polygon, out Rectangle rect)
        {
            rect = Rectangle.Empty;
            if (polygon.Contours.Count != 1 || !IsAxisRectangle(polygon.Contours[0], out float left, out float top, out float right, out float bottom)
                || left != MathF.Floor(left) || top != MathF.Floor(top) || right != MathF.Floor(right) || bottom != MathF.Floor(bottom)
                || MathF.Abs(left) > 1 << 24 || MathF.Abs(top) > 1 << 24 || MathF.Abs(right) > 1 << 24 || MathF.Abs(bottom) > 1 << 24)
            {
                return false;
            }

            rect = Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
            return true;
        }

        /// <summary>Gets or sets the current clip (device space), or null for none.</summary>
        internal RasterClip Clip
        {
            get => _compositor.Clip;
            set => _compositor.Clip = value;
        }

        /// <summary>Fills a polygon (device coordinates) with a paint source.</summary>
        internal void FillPolygon(Polygon polygon, System.Drawing.Engine.Paint.IPaintSource paint, bool antialias)
        {
            if (paint is null || polygon.Contours.Count == 0 || _compositor.Clip is { IsEmpty: true })
            {
                return;
            }

            Open();
            if (FastPaths && paint is System.Drawing.Engine.Paint.SolidPaint solid)
            {
                // A solid paint as a color: runs of full coverage are filled, not fetched from the paint and blended.
                if ((solid.Argb >> 24) == 0)
                {
                    return;
                }

                _compositor.SetSource(solid.Argb);
            }
            else
            {
                _compositor.SetSource(paint);
            }

            if (TryFillAxisRectangle(polygon, antialias))
            {
                return;
            }

            _compositor.FillPolygon(polygon, antialias, PixelCenter);
        }

        /// <summary>Blends a paint through an alpha mask (rows of <paramref name="bounds"/>.Width bytes), within the clip.</summary>
        internal void BlendMask(Rectangle bounds, byte[] mask, System.Drawing.Engine.Paint.IPaintSource paint)
        {
            RasterClip clip = _compositor.Clip;
            if (paint is null || clip is { IsEmpty: true })
            {
                return;
            }

            Open();
            byte[] rented = null;
            int width = bounds.Width, height = bounds.Height;
            if (FastPaths && paint is System.Drawing.Engine.Paint.SolidPaint solid && (clip is null || (clip.Mask is null && clip.Region.IsRectangle)))
            {
                // A solid color through a rectangular clip (or none): the mask cut to the clip and the surface, blended
                // as a color by SDM's mask blend (vectorized; the same pixels as one span per row through the clip).
                Rectangle visible = Rectangle.Intersect(bounds, new Rectangle(0, 0, Width, Height));
                if (clip is not null)
                {
                    visible.Intersect(clip.Bounds);
                }

                if (visible.Width <= 0 || visible.Height <= 0 || (solid.Argb >> 24) == 0)
                {
                    return;
                }

                if (visible != bounds)
                {
                    rented = System.Buffers.ArrayPool<byte>.Shared.Rent(visible.Width * visible.Height);
                    for (int y = 0; y < visible.Height; y++)
                    {
                        System.Buffer.BlockCopy(mask, ((visible.Y - bounds.Y + y) * width) + (visible.X - bounds.X), rented, y * visible.Width, visible.Width);
                    }

                    mask = rented;
                    bounds = visible;
                    width = visible.Width;
                    height = visible.Height;
                }

                _compositor.Clip = null;
                try
                {
                    _compositor.SetSource(solid.Argb);
                    BlendRows(bounds, mask, width, height);
                }
                finally
                {
                    _compositor.Clip = clip;
                    if (rented is not null)
                    {
                        System.Buffers.ArrayPool<byte>.Shared.Return(rented);
                    }
                }

                return;
            }

            _compositor.SetSource(paint);
            BlendRows(bounds, mask, width, height);
        }

        // The mask's rows blended with the current source, each from its first to its last non-zero column.
        private void BlendRows(Rectangle bounds, byte[] mask, int width, int height)
        {
            short[] rows = System.Buffers.ArrayPool<short>.Shared.Rent(height * 2);
            try
            {
                Span<short> rowStart = rows.AsSpan(0, height), rowEnd = rows.AsSpan(height, height);
                for (int y = 0; y < height; y++)
                {
                    ReadOnlySpan<byte> row = mask.AsSpan(y * width, width);
                    int first = row.IndexOfAnyExcept((byte)0);
                    if (first < 0)
                    {
                        rowStart[y] = 0;
                        rowEnd[y] = 0;
                        continue;
                    }

                    rowStart[y] = (short)first;
                    rowEnd[y] = (short)(row.LastIndexOfAnyExcept((byte)0) + 1);
                }

                _compositor.BlendMask(bounds.X, bounds.Y, mask.AsSpan(0, width * height), width, height, rowStart, rowEnd, default, default);
            }
            finally
            {
                System.Buffers.ArrayPool<short>.Shared.Return(rows);
            }
        }

        /// <summary>Returns the clip <paramref name="polygon"/> (device space) intersected with the current clip.</summary>
        internal RasterClip IntersectClip(Polygon polygon)
        {
            RasterClip current = _compositor.Clip;
            if (FastPaths && IsPixelRectangle(polygon, out Rectangle rect))
            {
                // A rectangle on whole pixels covers its pixels wholly: a region, no coverage mask to allocate,
                // rasterize and multiply every span by (the mask would hold 255 inside, 0 outside).
                rect.Intersect(new Rectangle(0, 0, Width, Height));
                ScanRegion region = ScanRegion.FromRectangle(rect);
                return current is null ? new RasterClip(region) : current.Intersect(region);
            }

            return RasterClip.FromPolygon(polygon, PixelCenter, antialias: true, new Rectangle(0, 0, Width, Height), current);
        }

        /// <summary>Fills a transformed rectangle with a straight sRGB color.</summary>
        internal void FillRectangle(System.Windows.Media.Matrix transform, System.Windows.Rect rect, uint argb, bool antialias)
        {
            if (rect.IsEmpty)
            {
                return;
            }

            var polygon = new Polygon(FillRule.NonZero);
            polygon.Contours.Add(new[]
            {
                Transform(transform, rect.Left, rect.Top),
                Transform(transform, rect.Right, rect.Top),
                Transform(transform, rect.Right, rect.Bottom),
                Transform(transform, rect.Left, rect.Bottom),
            });
            FillPolygon(polygon, argb, antialias);
        }

        private static PointF Transform(System.Windows.Media.Matrix m, double x, double y) =>
            new((float)(x * m.M11 + y * m.M21 + m.OffsetX), (float)(x * m.M12 + y * m.M22 + m.OffsetY));
    }
}
