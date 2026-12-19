// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The Windows clipboard's data formats, encoded and decoded in managed code (tested without Windows): CF_HTML
/// ("HTML Format"), CF_HDROP's <c>DROPFILES</c>, and images as device-independent bitmaps (CF_DIB, CF_DIBV5) next to
/// PNG.
/// </summary>
internal static class ClipboardFormats
{
    private const string HtmlHeader = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
    private const string HtmlPrefix = "<html>\r\n<body>\r\n<!--StartFragment-->";
    private const string HtmlSuffix = "<!--EndFragment-->\r\n</body>\r\n</html>";

    private static readonly uint[] s_crcTable = CrcTable();

    /// <summary>Encodes HTML as CF_HTML (UTF-8 with the byte offsets of the document and the fragment), null-terminated.</summary>
    internal static byte[] EncodeHtml(string html)
    {
        int headerLength = Encoding.UTF8.GetByteCount(string.Format(CultureInfo.InvariantCulture, HtmlHeader, 0, 0, 0, 0));
        int startHtml = headerLength;
        int startFragment = startHtml + Encoding.UTF8.GetByteCount(HtmlPrefix);
        int endFragment = startFragment + Encoding.UTF8.GetByteCount(html);
        int endHtml = endFragment + Encoding.UTF8.GetByteCount(HtmlSuffix);
        string text = string.Format(CultureInfo.InvariantCulture, HtmlHeader, startHtml, endHtml, startFragment, endFragment) + HtmlPrefix + html + HtmlSuffix;
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    /// <summary>Decodes CF_HTML: the fragment (else the document) between the header's byte offsets.</summary>
    internal static string? DecodeHtml(ReadOnlySpan<byte> data)
    {
        int nul = data.IndexOf((byte)0);
        if (nul >= 0)
        {
            data = data[..nul];
        }

        if (data.IsEmpty)
        {
            return null;
        }

        string header = Encoding.UTF8.GetString(data[..Math.Min(data.Length, 400)]);
        int start = Offset(header, "StartFragment:");
        int end = Offset(header, "EndFragment:");
        if (start < 0 || end < start || end > data.Length)
        {
            start = Offset(header, "StartHTML:");
            end = Offset(header, "EndHTML:");
        }

        if (start >= 0 && end >= start && end <= data.Length)
        {
            return Encoding.UTF8.GetString(data[start..end]);
        }

        // Not CF_HTML: the markup as it is.
        string text = Encoding.UTF8.GetString(data);
        int markup = text.IndexOf('<');
        return markup >= 0 ? text[markup..] : text;
    }

    /// <summary>Encodes file paths as CF_HDROP's <c>DROPFILES</c> (wide names, double-null terminated).</summary>
    internal static byte[] EncodeFileDrop(IReadOnlyList<string> files)
    {
        const int HeaderSize = 20;
        int chars = 1;
        foreach (string file in files)
        {
            chars += file.Length + 1;
        }

        byte[] data = new byte[HeaderSize + (chars * 2)];
        BinaryPrimitives.WriteInt32LittleEndian(data, HeaderSize); // pFiles
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), 1); // fWide
        int offset = HeaderSize;
        foreach (string file in files)
        {
            Encoding.Unicode.GetBytes(file, data.AsSpan(offset));
            offset += (file.Length + 1) * 2;
        }

        return data;
    }

    /// <summary>Decodes CF_HDROP's <c>DROPFILES</c>.</summary>
    internal static List<string> DecodeFileDrop(ReadOnlySpan<byte> data)
    {
        var files = new List<string>();
        if (data.Length < 20)
        {
            return files;
        }

        int offset = BinaryPrimitives.ReadInt32LittleEndian(data);
        bool wide = BinaryPrimitives.ReadInt32LittleEndian(data[16..]) != 0;
        if (offset < 0 || offset > data.Length)
        {
            return files;
        }

        ReadOnlySpan<byte> names = data[offset..];
        if (wide)
        {
            string all = Encoding.Unicode.GetString(names[..(names.Length & ~1)]);
            foreach (string name in all.Split('\0'))
            {
                if (name.Length == 0)
                {
                    break;
                }

                files.Add(name);
            }
        }
        else
        {
            int start = 0;
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i] == 0)
                {
                    if (i == start)
                    {
                        break;
                    }

                    files.Add(Encoding.Default.GetString(names[start..i]));
                    start = i + 1;
                }
            }
        }

        return files;
    }

    /// <summary>
    /// Converts a packed device-independent bitmap (CF_DIB, CF_DIBV5: a <c>BITMAPINFOHEADER</c> or
    /// <c>BITMAPV5HEADER</c> followed by the pixels) of 24 or 32 bits per pixel to PNG; null for other formats. A 32-bit
    /// bitmap whose alpha is zero everywhere (most CF_DIB writers) is opaque.
    /// </summary>
    internal static byte[]? DibToPng(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40)
        {
            return null;
        }

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
        int width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(dib[8..]);
        int bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(dib[16..]);
        int colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(dib[32..]);
        bool topDown = rawHeight < 0;
        int height = Math.Abs(rawHeight);
        if (headerSize < 40 || width <= 0 || height <= 0 || (bitCount != 24 && bitCount != 32) || (compression != 0 && compression != 3) || (long)width * height > 1 << 28)
        {
            return null;
        }

        // Channel masks: BI_BITFIELDS puts them after a 40-byte header, or in a V4/V5 header.
        uint red = 0x00FF0000, green = 0x0000FF00, blue = 0x000000FF, alpha = 0xFF000000;
        int offset = headerSize + (colorsUsed * 4);
        if (compression == 3)
        {
            ReadOnlySpan<byte> masks = dib[40..];
            if (masks.Length < 12)
            {
                return null;
            }

            red = BinaryPrimitives.ReadUInt32LittleEndian(masks);
            green = BinaryPrimitives.ReadUInt32LittleEndian(masks[4..]);
            blue = BinaryPrimitives.ReadUInt32LittleEndian(masks[8..]);
            alpha = headerSize >= 56 && masks.Length >= 16 ? BinaryPrimitives.ReadUInt32LittleEndian(masks[12..]) : 0;
            if (headerSize == 40)
            {
                offset += 12;
            }
        }

        int stride = ((width * bitCount) + 31) / 32 * 4;
        if (offset < 0 || (long)offset + ((long)stride * height) > dib.Length)
        {
            return null;
        }

        byte[] rgba = new byte[width * height * 4];
        bool anyAlpha = false;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = dib.Slice(offset + ((topDown ? y : height - 1 - y) * stride), stride);
            for (int x = 0; x < width; x++)
            {
                int o = ((y * width) + x) * 4;
                if (bitCount == 24)
                {
                    rgba[o] = row[(x * 3) + 2];
                    rgba[o + 1] = row[(x * 3) + 1];
                    rgba[o + 2] = row[x * 3];
                    rgba[o + 3] = 255;
                }
                else
                {
                    uint pixel = BinaryPrimitives.ReadUInt32LittleEndian(row[(x * 4)..]);
                    rgba[o] = Channel(pixel, red);
                    rgba[o + 1] = Channel(pixel, green);
                    rgba[o + 2] = Channel(pixel, blue);
                    rgba[o + 3] = alpha == 0 ? (byte)255 : Channel(pixel, alpha);
                    anyAlpha |= alpha != 0 && rgba[o + 3] != 0;
                }
            }
        }

        if (bitCount == 32 && alpha != 0 && !anyAlpha)
        {
            for (int i = 3; i < rgba.Length; i += 4)
            {
                rgba[i] = 255;
            }
        }

        return EncodePng(rgba, width, height);
    }

    /// <summary>
    /// Converts a PNG image (8 bits per channel, RGB or RGBA, not interlaced: what WPF NT encodes) to a packed CF_DIBV5
    /// (32 bits per pixel, bottom-up, straight alpha); null for other PNG images.
    /// </summary>
    internal static byte[]? PngToDibV5(ReadOnlySpan<byte> png)
    {
        if (DecodePng(png) is not (byte[] rgba, int width, int height))
        {
            return null;
        }

        const int HeaderSize = 124;
        byte[] dib = new byte[HeaderSize + (width * height * 4)];
        Span<byte> h = dib;
        BinaryPrimitives.WriteInt32LittleEndian(h, HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(h[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(h[8..], height);
        BinaryPrimitives.WriteUInt16LittleEndian(h[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h[14..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], 3); // BI_BITFIELDS
        BinaryPrimitives.WriteInt32LittleEndian(h[20..], width * height * 4);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(h[44..], 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(h[48..], 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(h[52..], 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(h[56..], 0x73524742); // LCS_sRGB
        BinaryPrimitives.WriteInt32LittleEndian(h[108..], 4); // LCS_GM_IMAGES
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = dib.AsSpan(HeaderSize + ((height - 1 - y) * width * 4), width * 4);
            for (int x = 0; x < width; x++)
            {
                int s = ((y * width) + x) * 4;
                row[x * 4] = rgba[s + 2];
                row[(x * 4) + 1] = rgba[s + 1];
                row[(x * 4) + 2] = rgba[s];
                row[(x * 4) + 3] = rgba[s + 3];
            }
        }

        return dib;
    }

    /// <summary>
    /// A CF_DIBV5 of <see cref="PngToDibV5"/> as a packed CF_DIB (a <c>BITMAPINFOHEADER</c>, 32 bits per pixel,
    /// <c>BI_RGB</c>), which more applications read.
    /// </summary>
    internal static byte[] DibV5ToDib(ReadOnlySpan<byte> dibV5)
    {
        const int V5Size = 124, Size = 40;
        byte[] dib = new byte[Size + dibV5.Length - V5Size];
        dibV5[..Size].CopyTo(dib);
        BinaryPrimitives.WriteInt32LittleEndian(dib, Size);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(16), 0); // BI_RGB
        dibV5[V5Size..].CopyTo(dib.AsSpan(Size));
        return dib;
    }

    /// <summary>Encodes 8-bit RGBA pixels as PNG.</summary>
    internal static byte[] EncodePng(byte[] rgba, int width, int height)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(output, "IHDR", ihdr);
        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                for (int y = 0; y < height; y++)
                {
                    zlib.WriteByte(0);
                    zlib.Write(rgba, y * width * 4, width * 4);
                }
            }

            WriteChunk(output, "IDAT", compressed.ToArray());
        }

        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    /// <summary>Decodes a PNG image of 8-bit RGB or RGBA (not interlaced) to RGBA; null for other images.</summary>
    internal static (byte[] Rgba, int Width, int Height)? DecodePng(ReadOnlySpan<byte> png) => PngImage.Decode(png);

    private static byte Channel(uint pixel, uint mask)
    {
        if (mask == 0)
        {
            return 0;
        }

        int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        uint max = mask >> shift;
        uint value = (pixel & mask) >> shift;
        return max == 255 ? (byte)value : (byte)(value * 255 / max);
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(length, crc);
        output.Write(length);
    }

    private static uint Crc(uint crc, byte[] data)
    {
        foreach (byte b in data)
        {
            crc = s_crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] CrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static int Offset(string header, string key)
    {
        int index = header.IndexOf(key, StringComparison.Ordinal);
        if (index < 0)
        {
            return -1;
        }

        index += key.Length;
        int end = index;
        while (end < header.Length && char.IsDigit(header[end]))
        {
            end++;
        }

        return int.TryParse(header.AsSpan(index, end - index), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : -1;
    }
}
