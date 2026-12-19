// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Buffers.Binary;
using System.IO.Compression;

namespace WpfNt.Fidelity;

/// <summary>
/// A small PNG codec shared by the reference renderer (Microsoft's WPF on Windows) and the WPF NT side, so both write
/// and read the corpus images with the same code. Writes 8-bit RGB (opaque) or RGBA with per-row adaptive filtering;
/// reads non-interlaced 8-bit grayscale, RGB, palette, gray+alpha and RGBA images.
/// </summary>
public static class Png
{
    private static readonly byte[] s_signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>Writes straight (not premultiplied) BGRA pixels; the alpha channel is dropped when every pixel is opaque.</summary>
    public static void Write(string path, byte[] bgra, int width, int height)
    {
        bool opaque = true;
        for (int i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] != 255)
            {
                opaque = false;
                break;
            }
        }

        int channels = opaque ? 3 : 4;
        int stride = width * channels;
        var raw = new byte[height * (stride + 1)];
        var previous = new byte[stride];
        var current = new byte[stride];
        var candidate = new byte[stride];
        var best = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int s = (y * width + x) * 4;
                int d = x * channels;
                current[d] = bgra[s + 2];
                current[d + 1] = bgra[s + 1];
                current[d + 2] = bgra[s];
                if (!opaque)
                {
                    current[d + 3] = bgra[s + 3];
                }
            }

            // Adaptive filtering: the filter with the smallest sum of absolute (signed) residuals.
            long bestScore = long.MaxValue;
            byte bestFilter = 0;
            for (byte filter = 0; filter <= 4; filter++)
            {
                long score = 0;
                for (int i = 0; i < stride; i++)
                {
                    int a = i >= channels ? current[i - channels] : 0;
                    int b = y > 0 ? previous[i] : 0;
                    int c = i >= channels && y > 0 ? previous[i - channels] : 0;
                    int predictor = filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 };
                    byte value = (byte)(current[i] - predictor);
                    candidate[i] = value;
                    score += value < 128 ? value : 256 - value;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestFilter = filter;
                    Array.Copy(candidate, best, stride);
                }
            }

            int row = y * (stride + 1);
            raw[row] = bestFilter;
            Array.Copy(best, 0, raw, row + 1, stride);
            (previous, current) = (current, previous);
        }

        var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            z.Write(raw);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using FileStream file = File.Create(path);
        file.Write(s_signature);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = (byte)(opaque ? 2 : 6);
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    /// <summary>Reads a PNG into straight BGRA pixels.</summary>
    public static (byte[] Bgra, int Width, int Height) Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(s_signature))
        {
            throw new InvalidDataException($"{path}: not a PNG file.");
        }

        int width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
        byte[]? palette = null;
        byte[]? paletteAlpha = null;
        var idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= data.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            ReadOnlySpan<byte> body = data.AsSpan(pos + 8, length);
            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    bitDepth = body[8];
                    colorType = body[9];
                    interlace = body[12];
                    break;
                case "PLTE":
                    palette = body.ToArray();
                    break;
                case "tRNS":
                    paletteAlpha = body.ToArray();
                    break;
                case "IDAT":
                    idat.Write(body);
                    break;
            }

            pos += 12 + length;
            if (type == "IEND")
            {
                break;
            }
        }

        if (bitDepth != 8 || interlace != 0)
        {
            throw new NotSupportedException($"{path}: only 8-bit non-interlaced PNG files are supported.");
        }

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"{path}: color type {colorType}.") };
        int stride = width * channels;
        var raw = new byte[height * (stride + 1)];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            z.ReadExactly(raw);
        }

        var pixels = new byte[stride * height];
        var previous = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            int row = y * (stride + 1);
            byte filter = raw[row];
            var line = pixels.AsSpan(y * stride, stride);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= channels ? line[i - channels] : 0;
                int b = previous[i];
                int c = i >= channels ? previous[i - channels] : 0;
                int predictor = filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 };
                line[i] = (byte)(raw[row + 1 + i] + predictor);
            }

            line.CopyTo(previous);
        }

        var bgra = new byte[width * height * 4];
        for (int p = 0; p < width * height; p++)
        {
            int s = p * channels;
            byte r, g, b, alpha = 255;
            switch (colorType)
            {
                case 0: r = g = b = pixels[s]; break;
                case 4: r = g = b = pixels[s]; alpha = pixels[s + 1]; break;
                case 2: r = pixels[s]; g = pixels[s + 1]; b = pixels[s + 2]; break;
                case 6: r = pixels[s]; g = pixels[s + 1]; b = pixels[s + 2]; alpha = pixels[s + 3]; break;
                default:
                    int index = pixels[s];
                    r = palette![index * 3];
                    g = palette[index * 3 + 1];
                    b = palette[index * 3 + 2];
                    alpha = paletteAlpha != null && index < paletteAlpha.Length ? paletteAlpha[index] : (byte)255;
                    break;
            }

            bgra[p * 4] = b;
            bgra[p * 4 + 1] = g;
            bgra[p * 4 + 2] = r;
            bgra[p * 4 + 3] = alpha;
        }

        return (bgra, width, height);
    }

    /// <summary>Converts premultiplied BGRA (what RenderTargetBitmap produces) to straight BGRA.</summary>
    public static byte[] Unpremultiply(byte[] pbgra)
    {
        var result = new byte[pbgra.Length];
        for (int i = 0; i < pbgra.Length; i += 4)
        {
            byte a = pbgra[i + 3];
            result[i + 3] = a;
            for (int c = 0; c < 3; c++)
            {
                result[i + c] = a == 0 ? (byte)0 : (byte)Math.Min(255, (pbgra[i + c] * 255 + a / 2) / a);
            }
        }

        return result;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var buffer = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(buffer, crc);
        stream.Write(buffer);
    }

    private static uint[]? s_crcTable;

    private static uint Crc(uint crc, byte[] data)
    {
        uint[] table = s_crcTable ??= Enumerable.Range(0, 256).Select(n =>
        {
            uint c = (uint)n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            return c;
        }).ToArray();
        foreach (byte b in data)
        {
            crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }
}
