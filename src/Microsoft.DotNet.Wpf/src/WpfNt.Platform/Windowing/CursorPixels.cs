// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace WpfNt.Platform.Windowing;

/// <summary>An image of a cursor: premultiplied BGRA pixels (top-down rows without padding) and its hot spot.</summary>
internal sealed record CursorBitmap(int Width, int Height, int HotspotX, int HotspotY, byte[] Pixels);

/// <summary>
/// A decoded cursor file: its frames (each with the sizes the file has; a static cursor has one frame), and the
/// animation's steps (the frame each shows and for how long).
/// </summary>
internal sealed record DecodedCursor(IReadOnlyList<IReadOnlyList<CursorBitmap>> Frames, int[] Sequence, int[] DurationsMs)
{
    /// <summary>Gets whether the cursor is animated (more than one step).</summary>
    internal bool Animated => Sequence.Length > 1;

    /// <summary>The image of a frame nearest a size in pixels (the next larger one, else the largest).</summary>
    internal CursorBitmap Pick(int frame, int pixels)
    {
        IReadOnlyList<CursorBitmap> sizes = Frames[Math.Clamp(frame, 0, Frames.Count - 1)];
        CursorBitmap? best = null;
        foreach (CursorBitmap image in sizes)
        {
            bool better = best is null
                || (image.Width >= pixels && (best.Width < pixels || image.Width < best.Width))
                || (image.Width < pixels && best.Width < pixels && image.Width > best.Width);
            if (better)
            {
                best = image;
            }
        }

        return best!;
    }

    /// <summary>The size of the cursor at 96 DPI: of the frames' sizes the one nearest 32 pixels (Windows' cursor size).</summary>
    internal int NominalSize
    {
        get
        {
            int nominal = 0;
            foreach (CursorBitmap image in Frames[0])
            {
                if (nominal == 0 || Math.Abs(image.Width - 32) < Math.Abs(nominal - 32))
                {
                    nominal = image.Width;
                }
            }

            return Math.Max(1, nominal);
        }
    }
}

/// <summary>
/// Decodes the pixels of Windows cursor files (<c>.cur</c>, <c>.ico</c>, animated <c>.ani</c>) for the backends that
/// draw cursors themselves (Wayland): DIB images of 1, 4, 8, 24 and 32 bits with their AND masks, and PNG images; an
/// animation's <c>seq </c> and <c>rate</c> chunks (pure logic).
/// </summary>
internal static class CursorPixels
{
    /// <summary>Decodes a cursor file, or returns null when it is not one or holds images that cannot be decoded.</summary>
    internal static DecodedCursor? Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("ACON"u8))
        {
            return DecodeAnimated(data);
        }

        List<CursorBitmap>? images = DecodeIcons(data);
        return images is { Count: > 0 } ? new DecodedCursor([images], [0], [0]) : null;
    }

    private static List<CursorBitmap>? DecodeIcons(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(data) != 0)
        {
            return null;
        }

        int type = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        if (type is not (1 or 2) || count == 0 || data.Length < 6 + (count * 16))
        {
            return null;
        }

        var images = new List<CursorBitmap>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = data.Slice(6 + (i * 16), 16);
            int width = entry[0] == 0 ? 256 : entry[0];
            int height = entry[1] == 0 ? 256 : entry[1];
            int size = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            if (size <= 0 || offset < 6 || (long)offset + size > data.Length)
            {
                return null;
            }

            int hotX = type == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]) : width / 2;
            int hotY = type == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]) : height / 2;
            ReadOnlySpan<byte> image = data.Slice(offset, size);
            (byte[] Pixels, int Width, int Height)? decoded = image.Length >= 8 && image[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A])
                ? FromPng(image)
                : DecodeDib(image);
            if (decoded is not { } bitmap)
            {
                return null;
            }

            images.Add(new CursorBitmap(bitmap.Width, bitmap.Height, Math.Clamp(hotX, 0, bitmap.Width - 1), Math.Clamp(hotY, 0, bitmap.Height - 1), bitmap.Pixels));
        }

        return images;
    }

    private static (byte[] Pixels, int Width, int Height)? FromPng(ReadOnlySpan<byte> png)
    {
        if (PngImage.Decode(png) is not (byte[] rgba, int width, int height))
        {
            return null;
        }

        return (BgraImage.FromRgba(rgba), width, height);
    }

    /// <summary>
    /// An icon's DIB (a <c>BITMAPINFOHEADER</c> of twice the image's height: the XOR image, then the 1-bit AND mask) as
    /// premultiplied BGRA. A 32-bit image uses its alpha unless all of it is zero; the others are opaque where the mask
    /// is clear. Pixels the mask makes "inverted" (mask set, color not black) cannot be shown: they are black.
    /// </summary>
    internal static (byte[] Pixels, int Width, int Height)? DecodeDib(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40)
        {
            return null;
        }

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
        int width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(dib[8..]) / 2;
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(dib[16..]);
        int colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(dib[32..]);
        if (headerSize < 40 || width <= 0 || height <= 0 || width > 1024 || height > 1024 || bits is not (1 or 4 or 8 or 24 or 32) || compression is not (0 or 3))
        {
            return null;
        }

        int paletteCount = bits <= 8 ? (colorsUsed > 0 ? Math.Min(colorsUsed, 1 << bits) : 1 << bits) : 0;
        int paletteOffset = headerSize + (compression == 3 && headerSize == 40 ? 12 : 0);
        int xorOffset = paletteOffset + (paletteCount * 4);
        int xorStride = ((width * bits) + 31) / 32 * 4;
        int andStride = (width + 31) / 32 * 4;
        int andOffset = xorOffset + (xorStride * height);
        if ((long)xorOffset + ((long)xorStride * height) > dib.Length)
        {
            return null;
        }

        bool hasMask = (long)andOffset + ((long)andStride * height) <= dib.Length;
        bool useAlpha = false;
        if (bits == 32)
        {
            for (int y = 0; y < height && !useAlpha; y++)
            {
                ReadOnlySpan<byte> row = dib.Slice(xorOffset + (y * xorStride), width * 4);
                for (int x = 0; x < width; x++)
                {
                    if (row[(x * 4) + 3] != 0)
                    {
                        useAlpha = true;
                        break;
                    }
                }
            }
        }

        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            // Bottom-up rows.
            ReadOnlySpan<byte> row = dib.Slice(xorOffset + ((height - 1 - y) * xorStride), xorStride);
            ReadOnlySpan<byte> mask = hasMask ? dib.Slice(andOffset + ((height - 1 - y) * andStride), andStride) : default;
            for (int x = 0; x < width; x++)
            {
                byte b, g, r, a = 255;
                switch (bits)
                {
                    case 32:
                        b = row[x * 4];
                        g = row[(x * 4) + 1];
                        r = row[(x * 4) + 2];
                        if (useAlpha)
                        {
                            a = row[(x * 4) + 3];
                        }

                        break;
                    case 24:
                        b = row[x * 3];
                        g = row[(x * 3) + 1];
                        r = row[(x * 3) + 2];
                        break;
                    default:
                        int index = bits switch
                        {
                            8 => row[x],
                            4 => (row[x / 2] >> (x % 2 == 0 ? 4 : 0)) & 0xF,
                            _ => (row[x / 8] >> (7 - (x % 8))) & 1,
                        };
                        if (index >= paletteCount)
                        {
                            index = 0;
                        }

                        ReadOnlySpan<byte> color = dib.Slice(paletteOffset + (index * 4), 4);
                        (b, g, r) = (color[0], color[1], color[2]);
                        break;
                }

                if (!useAlpha && hasMask && ((mask[x / 8] >> (7 - (x % 8))) & 1) != 0)
                {
                    // Transparent where the color is black; an inverted pixel otherwise, shown black.
                    bool inverted = (b | g | r) != 0;
                    (b, g, r, a) = inverted ? ((byte)0, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)0);
                }

                int o = ((y * width) + x) * 4;
                pixels[o] = (byte)(b * a / 255);
                pixels[o + 1] = (byte)(g * a / 255);
                pixels[o + 2] = (byte)(r * a / 255);
                pixels[o + 3] = a;
            }
        }

        return (pixels, width, height);
    }

    // RIFF 'ACON': 'anih', optional 'rate' (jiffies per step) and 'seq ' (frame per step), LIST 'fram' of 'icon' chunks.
    private static DecodedCursor? DecodeAnimated(ReadOnlySpan<byte> data)
    {
        int end = (int)Math.Min(data.Length, 8L + BinaryPrimitives.ReadUInt32LittleEndian(data[4..]));
        int frameCount = 0, steps = 0, defaultRate = 0;
        bool header = false;
        int[]? rates = null, sequence = null;
        var frames = new List<IReadOnlyList<CursorBitmap>>();
        int position = 12;
        while (position + 8 <= end)
        {
            ReadOnlySpan<byte> id = data.Slice(position, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(data[(position + 4)..]);
            int body = position + 8;
            if (size < 0 || body + size > end)
            {
                return null;
            }

            if (id.SequenceEqual("anih"u8) && size >= 36)
            {
                header = true;
                frameCount = BinaryPrimitives.ReadInt32LittleEndian(data[(body + 4)..]);
                steps = BinaryPrimitives.ReadInt32LittleEndian(data[(body + 8)..]);
                defaultRate = BinaryPrimitives.ReadInt32LittleEndian(data[(body + 28)..]);
            }
            else if (id.SequenceEqual("rate"u8))
            {
                rates = ReadInts(data.Slice(body, size));
            }
            else if (id.SequenceEqual("seq "u8))
            {
                sequence = ReadInts(data.Slice(body, size));
            }
            else if (id.SequenceEqual("LIST"u8) && size >= 4 && data.Slice(body, 4).SequenceEqual("fram"u8))
            {
                int item = body + 4;
                int listEnd = body + size;
                while (item + 8 <= listEnd)
                {
                    int itemSize = BinaryPrimitives.ReadInt32LittleEndian(data[(item + 4)..]);
                    if (itemSize < 0 || item + 8 + itemSize > listEnd)
                    {
                        return null;
                    }

                    if (data.Slice(item, 4).SequenceEqual("icon"u8))
                    {
                        if (DecodeIcons(data.Slice(item + 8, itemSize)) is not { Count: > 0 } icon)
                        {
                            return null;
                        }

                        frames.Add(icon);
                    }

                    item += 8 + itemSize + (itemSize & 1);
                }
            }

            position = body + size + (size & 1);
        }

        if (!header || frameCount <= 0 || frames.Count != frameCount)
        {
            return null;
        }

        steps = Math.Max(1, steps);
        int[] order = new int[steps];
        int[] durations = new int[steps];
        for (int i = 0; i < steps; i++)
        {
            order[i] = sequence is not null && i < sequence.Length ? Math.Clamp(sequence[i], 0, frames.Count - 1) : i % frames.Count;
            int jiffies = rates is not null && i < rates.Length && rates[i] > 0 ? rates[i] : defaultRate;
            durations[i] = Math.Max(1, jiffies) * 1000 / 60;
        }

        return new DecodedCursor(frames, order, durations);
    }

    private static int[] ReadInts(ReadOnlySpan<byte> data)
    {
        int[] values = new int[data.Length / 4];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = BinaryPrimitives.ReadInt32LittleEndian(data[(i * 4)..]);
        }

        return values;
    }
}

/// <summary>32-bit BGRA images of the backends (cursors, icons, drag images): conversion and scaling (pure logic).</summary>
internal static class BgraImage
{
    /// <summary>8-bit RGBA (not premultiplied, as PNG) as premultiplied BGRA.</summary>
    internal static byte[] FromRgba(ReadOnlySpan<byte> rgba)
    {
        byte[] bgra = new byte[rgba.Length / 4 * 4];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            bgra[i] = (byte)(rgba[i + 2] * a / 255);
            bgra[i + 1] = (byte)(rgba[i + 1] * a / 255);
            bgra[i + 2] = (byte)(rgba[i] * a / 255);
            bgra[i + 3] = (byte)a;
        }

        return bgra;
    }

    /// <summary>Straight (not premultiplied) BGRA as premultiplied BGRA.</summary>
    internal static byte[] Premultiply(ReadOnlySpan<byte> bgra)
    {
        byte[] result = new byte[bgra.Length / 4 * 4];
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            result[i] = (byte)(bgra[i] * a / 255);
            result[i + 1] = (byte)(bgra[i + 1] * a / 255);
            result[i + 2] = (byte)(bgra[i + 2] * a / 255);
            result[i + 3] = (byte)a;
        }

        return result;
    }

    /// <summary>
    /// Scales a premultiplied image: each target pixel averages the source pixels it covers (smaller), or takes the
    /// nearest one (larger, which keeps cursors and icons sharp).
    /// </summary>
    internal static byte[] Scale(ReadOnlySpan<byte> source, int width, int height, int targetWidth, int targetHeight)
    {
        if (targetWidth == width && targetHeight == height)
        {
            return source[..(width * height * 4)].ToArray();
        }

        byte[] target = new byte[targetWidth * targetHeight * 4];
        for (int ty = 0; ty < targetHeight; ty++)
        {
            int y0 = ty * height / targetHeight;
            int y1 = Math.Max(y0 + 1, (ty + 1) * height / targetHeight);
            for (int tx = 0; tx < targetWidth; tx++)
            {
                int x0 = tx * width / targetWidth;
                int x1 = Math.Max(x0 + 1, (tx + 1) * width / targetWidth);
                int b = 0, g = 0, r = 0, a = 0, n = 0;
                for (int y = y0; y < y1 && y < height; y++)
                {
                    for (int x = x0; x < x1 && x < width; x++)
                    {
                        int s = ((y * width) + x) * 4;
                        b += source[s];
                        g += source[s + 1];
                        r += source[s + 2];
                        a += source[s + 3];
                        n++;
                    }
                }

                int t = ((ty * targetWidth) + tx) * 4;
                n = Math.Max(1, n);
                target[t] = (byte)(b / n);
                target[t + 1] = (byte)(g / n);
                target[t + 2] = (byte)(r / n);
                target[t + 3] = (byte)(a / n);
            }
        }

        return target;
    }

    /// <summary>An image centered on a transparent square of its larger side (icons must be square on Wayland).</summary>
    internal static (byte[] Pixels, int Size) Square(ReadOnlySpan<byte> source, int width, int height)
    {
        int size = Math.Max(width, height);
        if (width == height)
        {
            return (source[..(width * height * 4)].ToArray(), size);
        }

        byte[] square = new byte[size * size * 4];
        int left = (size - width) / 2, top = (size - height) / 2;
        for (int y = 0; y < height; y++)
        {
            source.Slice(y * width * 4, width * 4).CopyTo(square.AsSpan((((top + y) * size) + left) * 4));
        }

        return (square, size);
    }
}
