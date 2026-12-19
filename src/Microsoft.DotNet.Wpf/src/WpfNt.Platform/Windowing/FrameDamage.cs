// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace WpfNt.Platform.Windowing;

/// <summary>
/// Partial presentation for surfaces (<see cref="IPlatformSurface.Present(ReadOnlySpan{byte}, int, int, int, ReadOnlySpan{PixelRect})"/>):
/// the areas presented frames changed since the surface last showed its copy, so it copies and shows only those.
/// Not thread-safe: surfaces use it under their frame lock.
/// </summary>
public sealed class FrameDamage
{
    /// <summary>The most rectangles kept; more are replaced by their bounding box.</summary>
    private const int MaxRectangles = 8;

    private readonly List<PixelRect> _rects = new();

    /// <summary>Gets whether the whole frame changed (the initial state).</summary>
    public bool IsAll { get; private set; } = true;

    /// <summary>Gets the rectangles that changed (when not <see cref="IsAll"/>).</summary>
    public IReadOnlyList<PixelRect> Rects => _rects;

    /// <summary>Gets the bounding box of the changes, or the whole frame.</summary>
    public PixelRect Bounds(int width, int height)
    {
        if (IsAll || _rects.Count == 0)
        {
            return IsAll ? new PixelRect(0, 0, width, height) : default;
        }

        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach (PixelRect r in _rects)
        {
            left = Math.Min(left, r.X);
            top = Math.Min(top, r.Y);
            right = Math.Max(right, r.Right);
            bottom = Math.Max(bottom, r.Bottom);
        }

        return new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>Records that the whole frame changed.</summary>
    public void AddAll()
    {
        IsAll = true;
        _rects.Clear();
    }

    /// <summary>Records the dirty rectangles of a frame (empty: the whole frame), clipped to its size.</summary>
    public void Add(ReadOnlySpan<PixelRect> dirty, int width, int height)
    {
        if (dirty.IsEmpty)
        {
            AddAll();
            return;
        }

        if (IsAll)
        {
            return;
        }

        foreach (PixelRect rect in dirty)
        {
            PixelRect r = Clip(rect, width, height);
            if (r.Width > 0 && r.Height > 0)
            {
                _rects.Add(r);
            }
        }

        if (_rects.Count > MaxRectangles)
        {
            PixelRect bounds = Bounds(width, height);
            _rects.Clear();
            _rects.Add(bounds);
        }
    }

    /// <summary>Forgets the changes (the surface showed them).</summary>
    public void Clear()
    {
        IsAll = false;
        _rects.Clear();
    }

    /// <summary>Clips a rectangle to a frame.</summary>
    public static PixelRect Clip(PixelRect rect, int width, int height)
    {
        int left = Math.Max(0, rect.X), top = Math.Max(0, rect.Y);
        int right = Math.Min(width, rect.Right), bottom = Math.Min(height, rect.Bottom);
        return right > left && bottom > top ? new PixelRect(left, top, right - left, bottom - top) : default;
    }

    /// <summary>
    /// Copies a frame of 32-bit pixels into a buffer of the same size: only the dirty rectangles, or all of it when
    /// <paramref name="dirty"/> is empty.
    /// </summary>
    public static void Copy(ReadOnlySpan<byte> pixels, int stride, Span<byte> target, int targetStride, int width, int height, ReadOnlySpan<PixelRect> dirty)
    {
        if (dirty.IsEmpty)
        {
            int row = width * 4;
            if (stride == row && targetStride == row)
            {
                pixels[..(row * height)].CopyTo(target);
                return;
            }

            for (int y = 0; y < height; y++)
            {
                pixels.Slice(y * stride, row).CopyTo(target.Slice(y * targetStride, row));
            }

            return;
        }

        foreach (PixelRect rect in dirty)
        {
            PixelRect r = Clip(rect, width, height);
            for (int y = r.Y; y < r.Bottom; y++)
            {
                pixels.Slice((y * stride) + (r.X * 4), r.Width * 4).CopyTo(target.Slice((y * targetStride) + (r.X * 4), r.Width * 4));
            }
        }
    }
}
