// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.Browser;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The browser backend's present in bands (<see cref="PresentBands"/>, docs/WASM.md "Pixels"): a dirty rectangle is
/// converted to RGBA band by band, each at most 1 MB, into one buffer that every window shares, and each band is put on
/// the canvas at its rows; every row is converted once, into its place in its band.
/// </summary>
public sealed unsafe class BrowserBandsTests : ModernTest
{
    private struct Recorder : IBandTarget
    {
        public List<(int Top, int Rows, uint[] Pixels)> Bands;
        public byte* Buffer;
        public int Width;

        public void Put(int top, int rows)
        {
            var pixels = new uint[rows * Width];
            new ReadOnlySpan<uint>(Buffer, pixels.Length).CopyTo(pixels);
            Bands.Add((top, rows, pixels));
        }
    }

    // BGRA to RGBA, as the opaque windows' conversion.
    private static void Swap(uint* s, uint* t, int count)
    {
        for (int i = 0; i < count; i++)
        {
            uint v = s[i];
            t[i] = (v & 0xFF00FF00u) | ((v >> 16) & 0xFFu) | ((v & 0xFFu) << 16);
        }
    }

    [Test]
    public void RowsPerBand_AtMostAMegabyte_AtLeastARow()
    {
        Equal(1 << 20, PresentBands.MaxBytes);
        Equal(136, PresentBands.RowsPerBand(1920, 1080));   // 1920 * 4 * 136 = 1 044 480 bytes
        Equal(1080, PresentBands.RowsPerBand(100, 1080));
        Equal(1, PresentBands.RowsPerBand(300000, 10));      // a row wider than a band: one row at a time
        Equal(0, PresentBands.RowsPerBand(0, 10));
        True(PresentBands.RowsPerBand(1920, 1080) * 1920 * 4 <= PresentBands.MaxBytes);

        // The shared buffer grows to what a band needs, doubling towards 1 MB, and never shrinks.
        Equal(4000, PresentBands.BufferBytes(0, 4000));
        Equal(8000, PresentBands.BufferBytes(4000, 6000));
        Equal(1 << 20, PresentBands.BufferBytes(1 << 19, (1 << 19) + 1));
        Equal(2_000_000, PresentBands.BufferBytes(1 << 20, 2_000_000));
        Equal(1 << 20, PresentBands.BufferBytes(1 << 20, 100));
    }

    [Test]
    public void Convert_EveryRowOnce_InItsBand_AtItsPlace()
    {
        const int width = 700, height = 500, stride = width * 4 + 64;
        byte[] frame = new byte[stride * height];
        fixed (byte* f = frame)
        {
            for (int y = 0; y < height; y++)
            {
                uint* row = (uint*)(f + (y * stride));
                for (int x = 0; x < width; x++)
                {
                    row[x] = 0xFF000000u | ((uint)(x & 0xFF) << 8) | (uint)(y & 0xFF) | ((uint)(y >> 8) << 16);
                }
            }

            // A dirty rectangle of 600 x 450 at (50, 30), in bands of at most 256 KB (109 rows).
            int bandBytes = 256 * 1024;
            byte* band = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)bandBytes);
            try
            {
                var recorder = new Recorder { Bands = new(), Buffer = band, Width = 600 };
                int count = PresentBands.Convert(f, stride, 50, 30, 600, 450, band, bandBytes, &Swap, ref recorder);
                int rows = PresentBands.RowsPerBand(600, 450, bandBytes);
                Equal(109, rows);
                Equal(5, count);
                Equal(count, recorder.Bands.Count);
                int next = 30;
                foreach ((int top, int n, uint[] pixels) in recorder.Bands)
                {
                    Equal(next, top);
                    True(n * 600 * 4 <= bandBytes, "a band fits the buffer");
                    for (int r = 0; r < n; r++)
                    {
                        int y = top + r;
                        foreach (int x in new[] { 50, 51, 300, 649 })
                        {
                            uint bgra = 0xFF000000u | ((uint)(x & 0xFF) << 8) | (uint)(y & 0xFF) | ((uint)(y >> 8) << 16);
                            uint rgba = (bgra & 0xFF00FF00u) | ((bgra >> 16) & 0xFFu) | ((bgra & 0xFFu) << 16);
                            Equal(rgba, pixels[(r * 600) + (x - 50)]);
                        }
                    }

                    next += n;
                }

                Equal(480, next);
            }
            finally
            {
                System.Runtime.InteropServices.NativeMemory.Free(band);
            }
        }
    }
}
