// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Browser;

/// <summary>
/// How a present splits a dirty rectangle into bands for the canvas (<c>BrowserWindow.Present</c>):
/// each band is converted to RGBA into one buffer shared by every window, then put on the canvas at its place. A window
/// keeps no RGBA copy of its surface: WebAssembly memory never shrinks, so a full-size copy per window (8 MB at
/// 1920x1080) would stay allocated after the window closed or shrank. Pure arithmetic, tested headless
/// (WpfNt.Modern.Tests links this file).
/// </summary>
internal static class PresentBands
{
    /// <summary>The most bytes a band takes (and the shared buffer, unless one row is wider).</summary>
    internal const int MaxBytes = 1 << 20;

    /// <summary>
    /// The rows of each band of a rectangle <paramref name="width"/> pixels wide (4 bytes each): as many as fit
    /// <paramref name="maxBytes"/>, at least one, at most <paramref name="height"/>.
    /// </summary>
    internal static int RowsPerBand(int width, int height, int maxBytes = MaxBytes) =>
        width <= 0 || height <= 0 ? 0 : Math.Clamp(maxBytes / (width * 4), 1, height);

    /// <summary>
    /// The size the shared buffer must have for bands of <paramref name="needed"/> bytes when it has
    /// <paramref name="current"/>: unchanged when it is large enough; otherwise at least the band, and doubled towards
    /// <see cref="MaxBytes"/> so that a few growing rectangles do not reallocate it each time.
    /// </summary>
    internal static int BufferBytes(int current, int needed) =>
        current >= needed ? current : Math.Max(needed, Math.Min(MaxBytes, current * 2));

    /// <summary>
    /// Converts the rectangle (<paramref name="x"/>, <paramref name="y"/>, <paramref name="w"/>, <paramref name="h"/>)
    /// of a frame (<paramref name="stride"/> bytes per row) band by band into <paramref name="band"/> (each band's rows
    /// packed, <c>w * 4</c> bytes each) with <paramref name="convert"/> (a source row, its target, the pixels) and hands
    /// each band to <paramref name="put"/> (its first row in the frame, its rows). Returns the number of bands.
    /// </summary>
    internal static unsafe int Convert<TPut>(byte* frame, int stride, int x, int y, int w, int h, byte* band, int bandBytes,
        delegate*<uint*, uint*, int, void> convert, ref TPut put)
        where TPut : struct, IBandTarget
    {
        int rows = RowsPerBand(w, h, bandBytes);
        if (rows == 0 || (long)rows * w * 4 > bandBytes)
        {
            return 0;
        }

        int count = 0;
        for (int top = 0; top < h; top += rows)
        {
            int n = Math.Min(rows, h - top);
            for (int row = 0; row < n; row++)
            {
                convert((uint*)(frame + ((nint)(y + top + row) * stride) + (x * 4)), (uint*)(band + ((nint)row * w * 4)), w);
            }

            put.Put(y + top, n);
            count++;
        }

        return count;
    }
}

/// <summary>Where <see cref="PresentBands.Convert"/> puts each converted band (a struct: no allocation per present).</summary>
internal interface IBandTarget
{
    /// <summary>A band is converted: its first row in the frame, its rows.</summary>
    void Put(int top, int rows);
}
