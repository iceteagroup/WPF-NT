// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using MS.Internal.WpfNt.Composition.Resources;
using Rect = System.Windows.Rect;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// A pre-painted scroll layer (WinForms NT's <c>NTScrollLayer</c>, adapted to the composition tree): the scrolled
    /// content of one viewport (the children of the visual whose children move when it scrolls, inside the clip of its
    /// <c>ScrollContentPresenter</c>) painted into a bitmap covering the viewport and up to one viewport before and after
    /// it on the axis it scrolls (a quarter of a viewport for the wheel of the remote and browser backends,
    /// <see cref="WheelMarginViewports"/>). A scroll step whose uncovered strip the layer holds copies the strip from
    /// the layer instead of drawing it; the layer is painted in bands while the composition thread is idle.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Coordinates: the layer is a piece of the "content plane", device pixels with the content where it was when the
    /// layer was created: a device pixel is at content position <c>device - Offset</c>, and every scroll of the content
    /// (by whole device pixels) adds to <see cref="OffsetX"/>, <see cref="OffsetY"/>.
    /// </para>
    /// <para>
    /// What the layer holds: for each content position, what a whole redraw draws there when the content is scrolled so
    /// that the position is in the viewport, without what is drawn over the content (later siblings of the scrolled
    /// visuals' ancestors: adorners, overlays): the visuals behind the content (backgrounds) must fill the viewport with
    /// one color (they are drawn where they are, the content moved over them); what is drawn over the content, and moved
    /// content that does not draw the same pixels when moved by whole pixels (gradients, images, effects), is redrawn
    /// where it lands in the copied strips (<see cref="DirtyRegions"/>).
    /// </para>
    /// <para>
    /// Validity is tracked in tiles of <see cref="Tile"/> pixels. Changes of the content (a row recycled, a hover
    /// highlight, new rows realized in the cache of a virtualizing panel) invalidate the tiles where the changed visuals
    /// were and are, also outside the viewport; changes behind the content inside the viewport invalidate everything.
    /// </para>
    /// </remarks>
    internal sealed class ScrollLayer
    {
        /// <summary>The size of the tiles whose validity is tracked, in device pixels.</summary>
        internal const int Tile = 16;

        /// <summary>Whether windows keep scroll layers (<c>WPFNT_SCROLL_LAYER=0</c> turns them off).</summary>
        internal static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("WPFNT_SCROLL_LAYER") != "0";

        /// <summary>The most bytes a layer's pixels take (<c>WPFNT_SCROLL_LAYER_MB</c>, 48 MB by default): the margins shrink to fit.</summary>
        internal static long MaxBytes { get; } = (long.TryParse(Environment.GetEnvironmentVariable("WPFNT_SCROLL_LAYER_MB"), out long mb) && mb > 0 ? mb : 48) * 1024 * 1024;

        /// <summary>The margin before and after the viewport of a layer made for a finger (or any scroll but the wheel's), in viewports.</summary>
        internal static double MarginViewports { get; set; } = 1;

        /// <summary>
        /// The margin of a layer made for the mouse wheel (<see cref="global::WpfNt.Platform.Input.ScrollInput.IsWheel"/>:
        /// the remote and browser backends note their wheel), in viewports: a wheel step uncovers a few lines, not the
        /// viewport a fling covers, and the layer is the largest memory a scroll takes (about 8 MB more per viewport of
        /// margin at 1920x1080). A finger on that viewport replaces the layer with one of <see cref="MarginViewports"/>.
        /// </summary>
        internal static double WheelMarginViewports { get; set; } = 0.25;

        /// <summary>How long a layer is kept after the last scroll of its viewport.</summary>
        internal static TimeSpan Lifetime { get; set; } = TimeSpan.FromSeconds(10);

        private uint[] _pixels;
        private bool[] _valid;
        private int _tilesX;
        private int _tilesY;
        private int _validCount;

        private ScrollLayer(VisualResource owner, VisualResource parent, Rectangle viewport, Rectangle extent, bool vertical)
        {
            Owner = owner;
            Parent = parent;
            Viewport = viewport;
            Extent = extent;
            Vertical = vertical;
            _tilesX = (extent.Width + Tile - 1) / Tile;
            _tilesY = (extent.Height + Tile - 1) / Tile;
            _pixels = GC.AllocateUninitializedArray<uint>(extent.Width * extent.Height);
            _valid = new bool[_tilesX * _tilesY];
            LastScroll = Stopwatch.GetTimestamp();
            Created = LastScroll;
        }

        /// <summary>Gets the viewport and extent of the last layer created, and whether it was made for the wheel (tests and diagnostics).</summary>
        internal static (Rectangle Viewport, Rectangle Extent, bool ForWheel) LastCreated { get; private set; }

        /// <summary>Gets whether the layer was made for the wheel (<see cref="WheelMarginViewports"/>).</summary>
        internal bool ForWheel { get; private set; }

        /// <summary>Gets the <see cref="Stopwatch"/> timestamp of the layer's creation.</summary>
        internal long Created { get; }

        /// <summary>Gets whether a finger panned since this layer was made for the wheel: a layer with a finger's margin should replace it.</summary>
        internal bool ShouldWiden => ForWheel && global::WpfNt.Platform.Input.ScrollInput.LastTouchPan > Created;

        /// <summary>Gets the clipping visual of the viewport (a <c>ScrollContentPresenter</c>).</summary>
        internal VisualResource Owner { get; }

        /// <summary>Gets the visual whose children are the scrolled content (a panel, or the presenter itself).</summary>
        internal VisualResource Parent { get; }

        /// <summary>Gets the viewport: the whole device pixels inside the owner's clip.</summary>
        internal Rectangle Viewport { get; }

        /// <summary>Gets the content positions the layer covers.</summary>
        internal Rectangle Extent { get; private set; }

        /// <summary>Gets whether the margins are above and below the viewport (otherwise left and right).</summary>
        internal bool Vertical { get; }

        /// <summary>Gets the device position of content position (0, 0).</summary>
        internal int OffsetX { get; private set; }

        internal int OffsetY { get; private set; }

        /// <summary>Gets the children of <see cref="Parent"/> that do not scroll (seen unchanged while the others moved).</summary>
        internal HashSet<VisualResource> Static { get; } = new();

        /// <summary>Gets the <see cref="Stopwatch"/> timestamp of the last scroll of the content.</summary>
        internal long LastScroll { get; private set; }

        /// <summary>The direction of the last scroll (the side painted first).</summary>
        private int _directionX;
        private int _directionY;

        /// <summary>The measured cost of painting (Stopwatch ticks per pixel), for the size of the bands.</summary>
        private double _ticksPerPixel;

        /// <summary>Gets the bytes of the layer's pixels.</summary>
        internal long Bytes => (long)_pixels.Length * 4;

        /// <summary>Gets whether every tile is painted.</summary>
        internal bool IsComplete => _validCount == _valid.Length;

        /// <summary>
        /// Creates a layer for a viewport that just scrolled by (<paramref name="dx"/>, <paramref name="dy"/>), or null
        /// when even a small margin does not fit in <see cref="MaxBytes"/>.
        /// </summary>
        internal static ScrollLayer Create(VisualResource owner, VisualResource parent, Rectangle viewport, int dx, int dy)
        {
            bool vertical = dy != 0 || dx == 0;
            long across = vertical ? viewport.Width : viewport.Height;
            long along = vertical ? viewport.Height : viewport.Width;
            if (across <= 0 || along <= 0)
            {
                return null;
            }

            long fit = (MaxBytes / 4 / across) - along - Tile;
            bool wheel = global::WpfNt.Platform.Input.ScrollInput.IsWheel;
            long margin = Math.Min((long)(along * (wheel ? WheelMarginViewports : MarginViewports)), fit / 2);
            if (margin < Tile)
            {
                return null;
            }

            // Whole tiles along the axis it scrolls (it follows the viewport by whole tiles).
            int length = (int)((along + (2 * margin) + Tile - 1) / Tile * Tile);
            Rectangle extent = vertical
                ? new Rectangle(viewport.Left, viewport.Top - (int)margin, viewport.Width, length)
                : new Rectangle(viewport.Left - (int)margin, viewport.Top, length, viewport.Height);
            var layer = new ScrollLayer(owner, parent, viewport, extent, vertical) { ForWheel = wheel };
            LastCreated = (viewport, extent, wheel);
            layer._directionX = Math.Sign(dx);
            layer._directionY = Math.Sign(dy);
            return layer;
        }

        /// <summary>The content moved by whole device pixels (a scroll).</summary>
        internal void Move(int dx, int dy)
        {
            OffsetX += dx;
            OffsetY += dy;
            if (dx != 0 || dy != 0)
            {
                _directionX = Math.Sign(dx);
                _directionY = Math.Sign(dy);
                LastScroll = Stopwatch.GetTimestamp();
            }
        }

        /// <summary>
        /// Keeps the viewport in the middle of the layer: when it comes within half a margin of an end, the layer moves
        /// by whole tiles (what it holds of the new extent is kept, the rest is not painted).
        /// </summary>
        internal void Follow()
        {
            int viewStart = Vertical ? Viewport.Top - OffsetY : Viewport.Left - OffsetX;
            int viewLength = Vertical ? Viewport.Height : Viewport.Width;
            int start = Vertical ? Extent.Top : Extent.Left;
            int length = Vertical ? Extent.Height : Extent.Width;
            int margin = (length - viewLength) / 2;
            int before = viewStart - start, after = start + length - (viewStart + viewLength);
            if (margin < Tile || (before >= margin / 2 && after >= margin / 2))
            {
                return;
            }

            // The new start, centered on the viewport, in whole tiles from the current one.
            int shift = (viewStart - margin) - start;
            shift = shift / Tile * Tile;
            if (shift == 0)
            {
                return;
            }

            int lines = Vertical ? _tilesY : _tilesX;
            int moved = shift / Tile;
            if (Math.Abs(moved) >= lines)
            {
                InvalidateAll();
            }
            else if (Vertical)
            {
                // Rows of pixels and tiles move up (shift > 0) or down.
                int rows = Extent.Height - Math.Abs(shift);
                int width = Extent.Width;
                if (shift > 0)
                {
                    _pixels.AsSpan(shift * width, rows * width).CopyTo(_pixels.AsSpan(0, rows * width));
                }
                else
                {
                    _pixels.AsSpan(0, rows * width).CopyTo(_pixels.AsSpan(-shift * width, rows * width));
                }

                ShiftTiles(moved, true);
            }
            else
            {
                int columns = Extent.Width - Math.Abs(shift);
                for (int y = 0; y < Extent.Height; y++)
                {
                    Span<uint> row = _pixels.AsSpan(y * Extent.Width, Extent.Width);
                    if (shift > 0)
                    {
                        row.Slice(shift, columns).CopyTo(row);
                    }
                    else
                    {
                        row[..columns].CopyTo(row[-shift..]);
                    }
                }

                ShiftTiles(moved, false);
            }

            Extent = Vertical
                ? new Rectangle(Extent.X, Extent.Y + shift, Extent.Width, Extent.Height)
                : new Rectangle(Extent.X + shift, Extent.Y, Extent.Width, Extent.Height);
        }

        // Moves the validity of tiles by whole lines; lines that come in are not painted. The last line of the old extent
        // may be partial (the extent is not a whole number of tiles): it is not kept elsewhere.
        private void ShiftTiles(int lines, bool vertical)
        {
            var valid = new bool[_valid.Length];
            int count = 0;
            for (int y = 0; y < _tilesY; y++)
            {
                for (int x = 0; x < _tilesX; x++)
                {
                    int sy = vertical ? y + lines : y, sx = vertical ? x : x + lines;
                    if (sy < 0 || sy >= _tilesY || sx < 0 || sx >= _tilesX)
                    {
                        continue;
                    }

                    // A partial last line keeps only what lies in it in both extents.
                    bool partialSource = vertical ? sy == _tilesY - 1 && Extent.Height % Tile != 0 : sx == _tilesX - 1 && Extent.Width % Tile != 0;
                    bool partialTarget = vertical ? y == _tilesY - 1 && Extent.Height % Tile != 0 : x == _tilesX - 1 && Extent.Width % Tile != 0;
                    if (partialSource != partialTarget)
                    {
                        continue;
                    }

                    if (_valid[(sy * _tilesX) + sx])
                    {
                        valid[(y * _tilesX) + x] = true;
                        count++;
                    }
                }
            }

            _valid = valid;
            _validCount = count;
        }

        /// <summary>Whether the layer outlived its last scroll.</summary>
        internal bool Expired(long now) => now - LastScroll > Lifetime.TotalSeconds * Stopwatch.Frequency;

        /// <summary>Marks what a device rectangle covered at the given offset as not painted.</summary>
        internal void InvalidateDevice(Rect device, int offsetX, int offsetY)
        {
            if (device.IsEmpty)
            {
                return;
            }

            device.Offset(-offsetX, -offsetY);
            device.Intersect(new Rect(Extent.X, Extent.Y, Extent.Width, Extent.Height));
            if (device.IsEmpty)
            {
                return;
            }

            int x0 = Math.Max(0, ((int)Math.Floor(device.Left) - Extent.X) / Tile), y0 = Math.Max(0, ((int)Math.Floor(device.Top) - Extent.Y) / Tile);
            int x1 = Math.Min(_tilesX - 1, ((int)Math.Ceiling(device.Right) - 1 - Extent.X) / Tile), y1 = Math.Min(_tilesY - 1, ((int)Math.Ceiling(device.Bottom) - 1 - Extent.Y) / Tile);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    ref bool valid = ref _valid[(y * _tilesX) + x];
                    if (valid)
                    {
                        valid = false;
                        _validCount--;
                    }
                }
            }
        }

        /// <summary>Marks the whole layer as not painted.</summary>
        internal void InvalidateAll()
        {
            Array.Clear(_valid);
            _validCount = 0;
        }

        /// <summary>Whether the layer holds the content shown at a device rectangle now (all its tiles painted).</summary>
        internal bool Covers(Rectangle device)
        {
            Rectangle q = device;
            q.Offset(-OffsetX, -OffsetY);
            if (q.IsEmpty || !Extent.Contains(q))
            {
                return false;
            }

            int x0 = (q.Left - Extent.X) / Tile, y0 = (q.Top - Extent.Y) / Tile;
            int x1 = (q.Right - 1 - Extent.X) / Tile, y1 = (q.Bottom - 1 - Extent.Y) / Tile;
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (!_valid[(y * _tilesX) + x])
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Splits a device rectangle (a strip a scroll uncovered) into the parts the layer covers (<paramref name="covered"/>)
        /// and the others (<paramref name="other"/>), in runs of tiles along the scroll axis.
        /// </summary>
        internal void Split(Rectangle device, List<Rectangle> covered, List<Rect> other)
        {
            if (device.Width <= 0 || device.Height <= 0)
            {
                return;
            }

            if (Vertical)
            {
                int top = device.Top;
                while (top < device.Bottom)
                {
                    // To the end of this row of tiles.
                    int q = top - OffsetY - Extent.Y;
                    int end = Math.Min(device.Bottom, q < 0 ? top - q : q >= Extent.Height ? device.Bottom : top + (Tile - (q % Tile)));
                    var piece = Rectangle.FromLTRB(device.Left, top, device.Right, end);
                    Add(piece, Covers(piece), covered, other);
                    top = end;
                }
            }
            else
            {
                int left = device.Left;
                while (left < device.Right)
                {
                    int q = left - OffsetX - Extent.X;
                    int end = Math.Min(device.Right, q < 0 ? left - q : q >= Extent.Width ? device.Right : left + (Tile - (q % Tile)));
                    var piece = Rectangle.FromLTRB(left, device.Top, end, device.Bottom);
                    Add(piece, Covers(piece), covered, other);
                    left = end;
                }
            }

            static void Add(Rectangle piece, bool isCovered, List<Rectangle> covered, List<Rect> other)
            {
                if (isCovered)
                {
                    // Joined with the previous piece when adjacent.
                    if (covered.Count > 0 && covered[^1] is { } last &&
                        ((last.Left == piece.Left && last.Right == piece.Right && last.Bottom == piece.Top) ||
                         (last.Top == piece.Top && last.Bottom == piece.Bottom && last.Right == piece.Left)))
                    {
                        covered[^1] = Rectangle.Union(last, piece);
                    }
                    else
                    {
                        covered.Add(piece);
                    }
                }
                else
                {
                    other.Add(new Rect(piece.X, piece.Y, piece.Width, piece.Height));
                }
            }
        }

        /// <summary>Copies what the layer holds for a device rectangle (<see cref="Covers"/>) into a frame.</summary>
        internal void CopyTo(Span<uint> frame, int frameWidth, Rectangle device)
        {
            int qx = device.X - OffsetX - Extent.X, qy = device.Y - OffsetY - Extent.Y;
            for (int y = 0; y < device.Height; y++)
            {
                _pixels.AsSpan(((qy + y) * Extent.Width) + qx, device.Width).CopyTo(frame.Slice(((device.Y + y) * frameWidth) + device.X, device.Width));
            }
        }

        /// <summary>
        /// Chooses the next band to paint: whole rows (columns) of tiles not painted, the nearest to the viewport first, on
        /// the side the content last scrolled towards first; at most a viewport and about <paramref name="budgetTicks"/>
        /// of painting. Returns false when everything is painted.
        /// </summary>
        internal bool NextBand(long budgetTicks, out Rectangle band)
        {
            band = Rectangle.Empty;
            if (IsComplete)
            {
                return false;
            }

            int lines = Vertical ? _tilesY : _tilesX;
            int across = Vertical ? _tilesX : _tilesY;

            // The tile lines the viewport shows now, in the layer.
            int viewStart = Vertical ? Viewport.Top - OffsetY - Extent.Y : Viewport.Left - OffsetX - Extent.X;
            int viewEnd = viewStart + (Vertical ? Viewport.Height : Viewport.Width);
            int first = Math.Clamp(viewStart / Tile, 0, lines - 1), last = Math.Clamp((viewEnd - 1) / Tile, 0, lines - 1);
            int direction = Vertical ? _directionY : _directionX;

            // Content scrolling up (dy < 0) brings what is below into view: paint after the viewport first.
            int best = -1, bestScore = int.MaxValue;
            for (int line = 0; line < lines; line++)
            {
                if (LineValid(line, across))
                {
                    continue;
                }

                int distance = line < first ? first - line : line > last ? line - last : 0;
                bool ahead = (direction < 0 && line > last) || (direction > 0 && line < first);
                int score = (distance * 2) + (ahead || distance == 0 ? 0 : 1);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = line;
                }
            }

            if (best < 0)
            {
                return false;
            }

            // How many lines fit the budget (at least one), in the direction away from the viewport.
            int length = Vertical ? Extent.Width : Extent.Height;
            // At least two lines: a band walks the whole tree, a cost of its own whatever its size.
            int maxLines = _ticksPerPixel > 0 ? (int)Math.Clamp(budgetTicks / (_ticksPerPixel * length * Tile), 2, int.MaxValue) : 2;
            maxLines = Math.Min(maxLines, Math.Max(1, (Vertical ? Viewport.Height : Viewport.Width) / Tile));
            int step = best < first ? -1 : 1;
            int start = best, end = best;
            while (end - start + 1 < maxLines)
            {
                int next = (step > 0 ? end : start) + step;
                if (next < 0 || next >= lines || LineValid(next, across))
                {
                    break;
                }

                if (step > 0)
                {
                    end = next;
                }
                else
                {
                    start = next;
                }
            }

            int from = start * Tile, to = Math.Min((end + 1) * Tile, Vertical ? Extent.Height : Extent.Width);
            band = Vertical
                ? new Rectangle(Extent.X, Extent.Y + from, Extent.Width, to - from)
                : new Rectangle(Extent.X + from, Extent.Y, to - from, Extent.Height);
            return true;
        }

        private bool LineValid(int line, int across)
        {
            for (int i = 0; i < across; i++)
            {
                if (!_valid[Vertical ? (line * _tilesX) + i : (i * _tilesX) + line])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Stores a painted band: <paramref name="band"/> (content positions) was drawn at <paramref name="device"/> in
        /// <paramref name="frame"/>.
        /// </summary>
        internal void Store(ReadOnlySpan<uint> frame, int frameWidth, Rectangle band, Point device, long ticks)
        {
            int qx = band.X - Extent.X, qy = band.Y - Extent.Y;
            for (int y = 0; y < band.Height; y++)
            {
                frame.Slice(((device.Y + y) * frameWidth) + device.X, band.Width).CopyTo(_pixels.AsSpan(((qy + y) * Extent.Width) + qx, band.Width));
            }

            // Only tiles entirely inside the band are painted (bands are whole tiles but at the layer's last row/column).
            int x0 = qx / Tile, y0 = qy / Tile;
            int x1 = (qx + band.Width) / Tile, y1 = (qy + band.Height) / Tile;
            if (qx + band.Width == Extent.Width)
            {
                x1 = _tilesX;
            }

            if (qy + band.Height == Extent.Height)
            {
                y1 = _tilesY;
            }

            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    ref bool valid = ref _valid[(y * _tilesX) + x];
                    if (!valid)
                    {
                        valid = true;
                        _validCount++;
                    }
                }
            }

            // The cost estimate goes up at once and down slowly (one expensive band shrinks the next ones).
            double perPixel = ticks / (double)Math.Max(1, band.Width * band.Height);
            _ticksPerPixel = _ticksPerPixel <= 0 || perPixel > _ticksPerPixel ? perPixel : (_ticksPerPixel * 0.75) + (perPixel * 0.25);
        }

        /// <summary>
        /// Takes what the viewport shows in a complete frame into the layer where it is not painted: the tiles inside the
        /// viewport that nothing drawn over the content (<paramref name="over"/>, device rectangles) touches. Returns the
        /// pixels taken.
        /// </summary>
        internal long Absorb(ReadOnlySpan<uint> frame, int frameWidth, List<Rect> over)
        {
            if (IsComplete)
            {
                return 0;
            }

            long taken = 0;
            int qx0 = Viewport.Left - OffsetX - Extent.X, qy0 = Viewport.Top - OffsetY - Extent.Y;
            int qx1 = qx0 + Viewport.Width, qy1 = qy0 + Viewport.Height;
            int tx0 = Math.Max(0, (qx0 + Tile - 1) / Tile), ty0 = Math.Max(0, (qy0 + Tile - 1) / Tile);
            if (qx0 < 0)
            {
                tx0 = 0;
            }

            if (qy0 < 0)
            {
                ty0 = 0;
            }

            for (int ty = ty0; ty < _tilesY; ty++)
            {
                int top = ty * Tile, bottom = Math.Min(top + Tile, Extent.Height);
                if (top < qy0)
                {
                    continue;
                }

                if (bottom > qy1)
                {
                    break;
                }

                for (int tx = tx0; tx < _tilesX; tx++)
                {
                    int left = tx * Tile, right = Math.Min(left + Tile, Extent.Width);
                    if (left < qx0)
                    {
                        continue;
                    }

                    if (right > qx1)
                    {
                        break;
                    }

                    ref bool valid = ref _valid[(ty * _tilesX) + tx];
                    if (valid)
                    {
                        continue;
                    }

                    // The tile's device pixels.
                    var device = new Rect(left + Extent.X + OffsetX, top + Extent.Y + OffsetY, right - left, bottom - top);
                    bool covered = false;
                    foreach (Rect r in over)
                    {
                        if (r.IntersectsWith(device) && r.Width > 0 && r.Height > 0)
                        {
                            Rect i = Rect.Intersect(r, device);
                            if (i.Width > 0 && i.Height > 0)
                            {
                                covered = true;
                                break;
                            }
                        }
                    }

                    if (covered)
                    {
                        continue;
                    }

                    int dx = (int)device.X, dy = (int)device.Y;
                    for (int y = 0; y < bottom - top; y++)
                    {
                        frame.Slice(((dy + y) * frameWidth) + dx, right - left).CopyTo(_pixels.AsSpan(((top + y) * Extent.Width) + left, right - left));
                    }

                    valid = true;
                    _validCount++;
                    taken += (long)(right - left) * (bottom - top);
                }
            }

            return taken;
        }

        /// <summary>
        /// The translation that brings a band into the viewport: the band is drawn there with the scrolled children moved
        /// by it, and copied from there.
        /// </summary>
        internal Point BandShift(Rectangle band, out Point device)
        {
            device = Viewport.Location;
            return new Point(Viewport.X - (band.X + OffsetX), Viewport.Y - (band.Y + OffsetY));
        }
    }
}
