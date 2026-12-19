// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace WpfNt.Platform.Windowing;

/// <summary>
/// A cursor loaded from a cursor file (WPF's <c>new Cursor(stream)</c> and <c>new Cursor(fileName)</c>): the bytes of a
/// Windows cursor (<c>.cur</c>, or an <c>.ico</c> whose center is the hot spot) or animated cursor (<c>.ani</c>).
/// Platforms that show it create their cursor from <see cref="Data"/>; the file is checked when the object is created.
/// </summary>
public sealed class PlatformCursorImage
{
    /// <summary>Creates a cursor from a file's bytes; throws <see cref="ArgumentException"/> when they are not a cursor.</summary>
    /// <param name="data">The file's bytes.</param>
    /// <param name="scaleWithDpi">Whether the cursor is shown at the system's cursor size for the DPI (WPF's <c>scaleWithDpi</c>).</param>
    public PlatformCursorImage(byte[] data, bool scaleWithDpi)
    {
        ArgumentNullException.ThrowIfNull(data);
        Info = CursorFile.Describe(data) ?? throw new ArgumentException("The data is not a cursor (.cur, .ico or .ani).", nameof(data));
        Data = data;
        ScaleWithDpi = scaleWithDpi;
    }

    /// <summary>Gets the file's bytes.</summary>
    public byte[] Data { get; }

    /// <summary>Gets whether the cursor is shown at the system's cursor size for the DPI.</summary>
    public bool ScaleWithDpi { get; }

    /// <summary>Gets what the file holds.</summary>
    public CursorFileInfo Info { get; }
}

/// <summary>An image of a cursor file: its size and hot spot.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="HotspotX">The hot spot's horizontal position.</param>
/// <param name="HotspotY">The hot spot's vertical position.</param>
/// <param name="Png">Whether the image is stored as PNG (else as a DIB with its mask).</param>
public readonly record struct CursorFrameInfo(int Width, int Height, int HotspotX, int HotspotY, bool Png);

/// <summary>What a cursor file holds.</summary>
/// <param name="Animated">Whether it is an animated cursor (<c>.ani</c>).</param>
/// <param name="Frames">
/// The images: for a static cursor its sizes (the system picks one), for an animated cursor the first image of each
/// frame.
/// </param>
/// <param name="Steps">The number of steps of the animation (1 for a static cursor).</param>
/// <param name="DefaultRate">The time a step is shown, in jiffies (1/60 second); 0 for a static cursor.</param>
public sealed record CursorFileInfo(bool Animated, IReadOnlyList<CursorFrameInfo> Frames, int Steps, int DefaultRate);

/// <summary>Reads the structure of Windows cursor files (<c>.cur</c>, <c>.ico</c>, <c>.ani</c>) without decoding their pixels.</summary>
public static class CursorFile
{
    /// <summary>Describes a cursor file, or returns null when the bytes are not one.</summary>
    public static CursorFileInfo? Describe(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("ACON"u8))
        {
            return DescribeAnimated(data);
        }

        List<CursorFrameInfo>? images = DescribeIcons(data);
        return images is { Count: > 0 } ? new CursorFileInfo(false, images, 1, 0) : null;
    }

    // ICONDIR (type 1: icon, 2: cursor) and its ICONDIRENTRYs; a cursor entry holds the hot spot where an icon entry
    // has its planes and bit count, and an icon's hot spot is its center.
    private static List<CursorFrameInfo>? DescribeIcons(ReadOnlySpan<byte> data)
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

        var images = new List<CursorFrameInfo>(count);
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

            bool png = size >= 8 && data.Slice(offset, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
            if (!png && (size < 40 || BinaryPrimitives.ReadInt32LittleEndian(data[offset..]) < 12))
            {
                return null;
            }

            int hotX = type == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]) : width / 2;
            int hotY = type == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]) : height / 2;
            images.Add(new CursorFrameInfo(width, height, hotX, hotY, png));
        }

        return images;
    }

    // RIFF 'ACON': 'anih' (the header), optional 'rate' and 'seq ' chunks, and LIST 'fram' with one 'icon' chunk (an
    // icon or cursor file) per frame.
    private static CursorFileInfo? DescribeAnimated(ReadOnlySpan<byte> data)
    {
        int end = (int)Math.Min(data.Length, 8L + BinaryPrimitives.ReadUInt32LittleEndian(data[4..]));
        int frames = 0, steps = 0, rate = 0;
        bool header = false;
        var images = new List<CursorFrameInfo>();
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
                frames = BinaryPrimitives.ReadInt32LittleEndian(data[(body + 4)..]);
                steps = BinaryPrimitives.ReadInt32LittleEndian(data[(body + 8)..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(data[(body + 28)..]);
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
                        if (DescribeIcons(data.Slice(item + 8, itemSize)) is not { Count: > 0 } icon)
                        {
                            return null;
                        }

                        images.Add(icon[0]);
                    }

                    item += 8 + itemSize + (itemSize & 1);
                }
            }

            position = body + size + (size & 1);
        }

        if (!header || frames <= 0 || images.Count != frames)
        {
            return null;
        }

        return new CursorFileInfo(true, images, Math.Max(steps, 1), rate);
    }
}
