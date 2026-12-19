// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Engine.Text.OpenType;
using System.Drawing.Engine.Text.OpenType.Hinting;
using MS.Internal.Text.TextInterface;

namespace MS.Internal.WpfNt.Rendering
{
    /// <summary>
    /// The rasterized glyphs of upright text (milcore keeps glyph bitmaps in its glyph cache, <c>CGlyphCache</c>): the
    /// subpixel coverage <see cref="GlyphRasterizer.RasterizeCoverage"/> computes for one glyph, keyed by everything it
    /// depends on: font face, glyph, em size and device scale (pixels per em, hinting size), simulations, hinting mode,
    /// grid-fitted or natural x, and the glyph's horizontal position within its pixel in steps of
    /// 1/<see cref="SubpixelSteps"/>. A run is drawn by adding up the coverage of its glyphs at their whole-pixel
    /// positions, which is what rasterizing the run's outlines at once gives where glyphs do not overlap; the
    /// glyphs are rasterized only the first time.
    /// </summary>
    /// <remarks>
    /// Bounded (least recently used entries are dropped above <see cref="Capacity"/> bytes, by default 16 MB, or
    /// <c>WPFNT_GLYPH_CACHE_MB</c>) and thread-safe: the composition thread and the UI thread (RenderTargetBitmap)
    /// draw text at the same time. Entries are immutable once added.
    /// </remarks>
    internal sealed class GlyphCache
    {
        /// <summary>
        /// Horizontal positions per pixel a glyph is rasterized at (DirectWrite's natural modes position glyphs to fractions
        /// of a pixel); <c>WPFNT_GLYPH_SUBPIXEL_STEPS</c> overrides it (measurements).
        /// </summary>
        internal static int SubpixelSteps { get; } = int.TryParse(Environment.GetEnvironmentVariable("WPFNT_GLYPH_SUBPIXEL_STEPS"), out int steps) && steps is >= 1 and <= 255 ? steps : 16;

        /// <summary>Gets whether grid-fitted text is drawn from the glyph cache (<c>WPFNT_GLYPH_CACHE=0</c> turns it off: comparisons).</summary>
        internal static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("WPFNT_GLYPH_CACHE") != "0";

        private readonly object _lock = new();
        private readonly Dictionary<Key, Entry> _entries = new();
        private Entry _newest;
        private Entry _oldest;
        private long _bytes;

        internal GlyphCache(long capacity) => Capacity = capacity;

        internal static GlyphCache Shared { get; } = new(DefaultCapacity());

        /// <summary>Gets the largest number of bytes of coverage kept.</summary>
        internal long Capacity { get; }

        internal int Count
        {
            get
            {
                lock (_lock)
                {
                    return _entries.Count;
                }
            }
        }

        private static long DefaultCapacity()
        {
            string text = Environment.GetEnvironmentVariable("WPFNT_GLYPH_CACHE_MB");
            return (long)((text is not null && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mb) && mb >= 0 ? mb : 16) * 1024 * 1024);
        }

        /// <summary>Returns the cached entry for a key, or null.</summary>
        internal Entry Find(in Key key)
        {
            lock (_lock)
            {
                if (!_entries.TryGetValue(key, out Entry entry))
                {
                    return null;
                }

                // Most recently used first.
                if (entry != _newest)
                {
                    Unlink(entry);
                    LinkNewest(entry);
                }

                return entry;
            }
        }

        /// <summary>Adds an entry (another thread may have added the same glyph meanwhile: the first one stays).</summary>
        internal Entry Add(in Key key, Entry entry)
        {
            long size = entry.Size;
            lock (_lock)
            {
                if (_entries.TryGetValue(key, out Entry existing))
                {
                    return existing;
                }

                if (size > Capacity)
                {
                    return entry;
                }

                _entries.Add(key, entry);
                entry.Key = key;
                LinkNewest(entry);
                _bytes += size;
                while (_bytes > Capacity && _oldest is not null)
                {
                    Entry old = _oldest;
                    Unlink(old);
                    _entries.Remove(old.Key);
                    _bytes -= old.Size;
                }

                global::WpfNt.Platform.Diagnostics.RenderStatistics.SetGlyphCacheBytes(_bytes);
                return entry;
            }
        }

        internal void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
                _newest = _oldest = null;
                _bytes = 0;
            }
        }

        private void LinkNewest(Entry entry)
        {
            entry.Older = _newest;
            entry.Newer = null;
            if (_newest is not null)
            {
                _newest.Newer = entry;
            }

            _newest = entry;
            _oldest ??= entry;
        }

        private void Unlink(Entry entry)
        {
            if (entry.Newer is not null)
            {
                entry.Newer.Older = entry.Older;
            }
            else
            {
                _newest = entry.Older;
            }

            if (entry.Older is not null)
            {
                entry.Older.Newer = entry.Newer;
            }
            else
            {
                _oldest = entry.Newer;
            }

            entry.Newer = entry.Older = null;
        }

        /// <summary>What a glyph's coverage depends on.</summary>
        internal readonly record struct Key(
            OpenTypeFace Face,
            ushort Glyph,
            float EmSize,
            float ScaleX,
            float ScaleY,
            FontSimulations Simulations,
            HintingMode Mode,
            bool FitX,
            byte Subpixel);

        /// <summary>
        /// A glyph's subpixel coverage (<see cref="GlyphRasterizer.Subpixels"/> bins per pixel, rows top to bottom) over
        /// <see cref="Bounds"/>, relative to the glyph's pen position rounded down to whole pixels; null coverage for
        /// a glyph without ink (a space).
        /// </summary>
        internal sealed class Entry
        {
            internal Entry(float[] coverage, Rectangle bounds)
            {
                Coverage = coverage;
                Bounds = bounds;
            }

            internal float[] Coverage { get; }

            internal Rectangle Bounds { get; }

            internal long Size => 64 + ((Coverage?.Length ?? 0) * sizeof(float));

            internal Key Key { get; set; }

            internal Entry Newer { get; set; }

            internal Entry Older { get; set; }
        }
    }
}
