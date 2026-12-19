// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// Row conversions between the WPF pixel formats, through straight (non-premultiplied) 8-bit sRGB ARGB
    /// (0xAARRGGBB). Integer formats are sRGB-encoded (16-bit channels scale), float formats are linear scRGB.
    /// Sub-byte formats pack the first pixel in the high bits, as WIC does.
    /// </summary>
    internal static class WicPixelConverter
    {
        private static readonly float[] s_srgbToLinear = CreateSrgbToLinear();
        private static readonly byte[] s_linearToSrgb = CreateLinearToSrgb();

        /// <summary>Reads <paramref name="destination"/>.Length pixels starting at pixel <paramref name="x"/> of a row.</summary>
        internal static void ReadRow(PixelFormatEnum format, ReadOnlySpan<byte> row, int x, uint[] palette, Span<uint> destination)
        {
            int count = destination.Length;
            switch (format)
            {
                case PixelFormatEnum.Indexed1:
                case PixelFormatEnum.Indexed2:
                case PixelFormatEnum.Indexed4:
                case PixelFormatEnum.Indexed8:
                {
                    int bpp = WicPixelFormats.Info(format).BitsPerPixel;
                    for (int i = 0; i < count; i++)
                    {
                        int index = ReadBits(row, x + i, bpp);
                        destination[i] = palette is not null && index < palette.Length ? palette[index] : 0xFF000000;
                    }

                    break;
                }

                case PixelFormatEnum.BlackWhite:
                case PixelFormatEnum.Gray2:
                case PixelFormatEnum.Gray4:
                {
                    int bpp = WicPixelFormats.Info(format).BitsPerPixel;
                    int max = (1 << bpp) - 1;
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = Gray((byte)(ReadBits(row, x + i, bpp) * 255 / max));
                    }

                    break;
                }

                case PixelFormatEnum.Gray8:
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = Gray(row[x + i]);
                    }

                    break;

                case PixelFormatEnum.Gray16:
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = Gray((byte)From16(BinaryPrimitives.ReadUInt16LittleEndian(row[((x + i) * 2)..])));
                    }

                    break;

                case PixelFormatEnum.Gray32Float:
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = Gray((byte)ToSrgb(BinaryPrimitives.ReadSingleLittleEndian(row[((x + i) * 4)..])));
                    }

                    break;

                case PixelFormatEnum.Bgr555:
                case PixelFormatEnum.Bgr565:
                {
                    bool g6 = format == PixelFormatEnum.Bgr565;
                    for (int i = 0; i < count; i++)
                    {
                        int v = BinaryPrimitives.ReadUInt16LittleEndian(row[((x + i) * 2)..]);
                        int b = v & 0x1F;
                        int g = g6 ? (v >> 5) & 0x3F : (v >> 5) & 0x1F;
                        int r = g6 ? (v >> 11) & 0x1F : (v >> 10) & 0x1F;
                        destination[i] = Argb(255, (r * 255 + 15) / 31, g6 ? (g * 255 + 31) / 63 : (g * 255 + 15) / 31, (b * 255 + 15) / 31);
                    }

                    break;
                }

                case PixelFormatEnum.Bgr24:
                    for (int i = 0; i < count; i++)
                    {
                        int o = (x + i) * 3;
                        destination[i] = Argb(255, row[o + 2], row[o + 1], row[o]);
                    }

                    break;

                case PixelFormatEnum.Rgb24:
                    for (int i = 0; i < count; i++)
                    {
                        int o = (x + i) * 3;
                        destination[i] = Argb(255, row[o], row[o + 1], row[o + 2]);
                    }

                    break;

                case PixelFormatEnum.Bgr32:
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = BinaryPrimitives.ReadUInt32LittleEndian(row[((x + i) * 4)..]) | 0xFF000000;
                    }

                    break;

                case PixelFormatEnum.Bgra32:
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = BinaryPrimitives.ReadUInt32LittleEndian(row[((x + i) * 4)..]);
                    }

                    break;

                case PixelFormatEnum.Pbgra32:
                    for (int i = 0; i < count; i++)
                    {
                        destination[i] = Unpremultiply(BinaryPrimitives.ReadUInt32LittleEndian(row[((x + i) * 4)..]));
                    }

                    break;

                case PixelFormatEnum.Bgr101010:
                    for (int i = 0; i < count; i++)
                    {
                        uint v = BinaryPrimitives.ReadUInt32LittleEndian(row[((x + i) * 4)..]);
                        destination[i] = Argb(255, (int)(((v >> 20) & 0x3FF) * 255 + 511) / 1023, (int)(((v >> 10) & 0x3FF) * 255 + 511) / 1023, (int)((v & 0x3FF) * 255 + 511) / 1023);
                    }

                    break;

                case PixelFormatEnum.Rgb48:
                case PixelFormatEnum.Rgba64:
                case PixelFormatEnum.Prgba64:
                {
                    int size = format == PixelFormatEnum.Rgb48 ? 6 : 8;
                    for (int i = 0; i < count; i++)
                    {
                        ReadOnlySpan<byte> p = row[((x + i) * size)..];
                        int r = BinaryPrimitives.ReadUInt16LittleEndian(p);
                        int g = BinaryPrimitives.ReadUInt16LittleEndian(p[2..]);
                        int b = BinaryPrimitives.ReadUInt16LittleEndian(p[4..]);
                        int a = size == 8 ? BinaryPrimitives.ReadUInt16LittleEndian(p[6..]) : 65535;
                        if (format == PixelFormatEnum.Prgba64 && a is > 0 and < 65535)
                        {
                            r = Math.Min(65535, r * 65535 / a);
                            g = Math.Min(65535, g * 65535 / a);
                            b = Math.Min(65535, b * 65535 / a);
                        }

                        destination[i] = Argb(From16(a), From16(r), From16(g), From16(b));
                    }

                    break;
                }

                case PixelFormatEnum.Rgb128Float:
                case PixelFormatEnum.Rgba128Float:
                case PixelFormatEnum.Prgba128Float:
                    for (int i = 0; i < count; i++)
                    {
                        ReadOnlySpan<byte> p = row[((x + i) * 16)..];
                        float r = BinaryPrimitives.ReadSingleLittleEndian(p);
                        float g = BinaryPrimitives.ReadSingleLittleEndian(p[4..]);
                        float b = BinaryPrimitives.ReadSingleLittleEndian(p[8..]);
                        float a = format == PixelFormatEnum.Rgb128Float ? 1 : BinaryPrimitives.ReadSingleLittleEndian(p[12..]);
                        if (format == PixelFormatEnum.Prgba128Float && a > 0)
                        {
                            r /= a;
                            g /= a;
                            b /= a;
                        }

                        destination[i] = Argb((int)Math.Round(Math.Clamp(a, 0, 1) * 255), ToSrgb(r), ToSrgb(g), ToSrgb(b));
                    }

                    break;

                case PixelFormatEnum.Cmyk32:
                    for (int i = 0; i < count; i++)
                    {
                        int o = (x + i) * 4;
                        int k = 255 - row[o + 3];
                        destination[i] = Argb(255, (255 - row[o]) * k / 255, (255 - row[o + 1]) * k / 255, (255 - row[o + 2]) * k / 255);
                    }

                    break;

                default:
                    throw new NotSupportedException($"WPF NT: pixel format {format} is not supported.");
            }
        }

        /// <summary>Writes straight ARGB pixels to a row in <paramref name="format"/>, starting at pixel 0.</summary>
        internal static void WriteRow(PixelFormatEnum format, ReadOnlySpan<uint> source, Span<byte> row, WicPalette palette)
        {
            int count = source.Length;
            switch (format)
            {
                case PixelFormatEnum.Indexed1:
                case PixelFormatEnum.Indexed2:
                case PixelFormatEnum.Indexed4:
                case PixelFormatEnum.Indexed8:
                {
                    int bpp = WicPixelFormats.Info(format).BitsPerPixel;
                    uint last = 0;
                    int lastIndex = -1;
                    for (int i = 0; i < count; i++)
                    {
                        if (lastIndex < 0 || source[i] != last)
                        {
                            last = source[i];
                            lastIndex = palette is null ? 0 : palette.Nearest(last);
                        }

                        WriteBits(row, i, bpp, lastIndex);
                    }

                    break;
                }

                case PixelFormatEnum.BlackWhite:
                case PixelFormatEnum.Gray2:
                case PixelFormatEnum.Gray4:
                {
                    int bpp = WicPixelFormats.Info(format).BitsPerPixel;
                    int max = (1 << bpp) - 1;
                    for (int i = 0; i < count; i++)
                    {
                        WriteBits(row, i, bpp, (Luma(source[i]) * max + 127) / 255);
                    }

                    break;
                }

                case PixelFormatEnum.Gray8:
                    for (int i = 0; i < count; i++)
                    {
                        row[i] = (byte)Luma(source[i]);
                    }

                    break;

                case PixelFormatEnum.Gray16:
                    for (int i = 0; i < count; i++)
                    {
                        BinaryPrimitives.WriteUInt16LittleEndian(row[(i * 2)..], (ushort)(Luma(source[i]) * 257));
                    }

                    break;

                case PixelFormatEnum.Gray32Float:
                    for (int i = 0; i < count; i++)
                    {
                        BinaryPrimitives.WriteSingleLittleEndian(row[(i * 4)..], s_srgbToLinear[Luma(source[i])]);
                    }

                    break;

                case PixelFormatEnum.Bgr555:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        int v = (int)((((c >> 19) & 0x1F) << 10) | (((c >> 11) & 0x1F) << 5) | ((c >> 3) & 0x1F));
                        BinaryPrimitives.WriteUInt16LittleEndian(row[(i * 2)..], (ushort)v);
                    }

                    break;

                case PixelFormatEnum.Bgr565:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        int v = (int)((((c >> 19) & 0x1F) << 11) | (((c >> 10) & 0x3F) << 5) | ((c >> 3) & 0x1F));
                        BinaryPrimitives.WriteUInt16LittleEndian(row[(i * 2)..], (ushort)v);
                    }

                    break;

                case PixelFormatEnum.Bgr24:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        row[i * 3] = (byte)c;
                        row[(i * 3) + 1] = (byte)(c >> 8);
                        row[(i * 3) + 2] = (byte)(c >> 16);
                    }

                    break;

                case PixelFormatEnum.Rgb24:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        row[i * 3] = (byte)(c >> 16);
                        row[(i * 3) + 1] = (byte)(c >> 8);
                        row[(i * 3) + 2] = (byte)c;
                    }

                    break;

                case PixelFormatEnum.Bgr32:
                    for (int i = 0; i < count; i++)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(i * 4)..], source[i] | 0xFF000000);
                    }

                    break;

                case PixelFormatEnum.Bgra32:
                    for (int i = 0; i < count; i++)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(i * 4)..], source[i]);
                    }

                    break;

                case PixelFormatEnum.Pbgra32:
                    for (int i = 0; i < count; i++)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(i * 4)..], Premultiply(source[i]));
                    }

                    break;

                case PixelFormatEnum.Bgr101010:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        uint v = (To10((c >> 16) & 0xFF) << 20) | (To10((c >> 8) & 0xFF) << 10) | To10(c & 0xFF);
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(i * 4)..], v);
                    }

                    break;

                case PixelFormatEnum.Rgb48:
                case PixelFormatEnum.Rgba64:
                case PixelFormatEnum.Prgba64:
                {
                    int size = format == PixelFormatEnum.Rgb48 ? 6 : 8;
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        int a = (int)(c >> 24) * 257;
                        int r = (int)((c >> 16) & 0xFF) * 257;
                        int g = (int)((c >> 8) & 0xFF) * 257;
                        int b = (int)(c & 0xFF) * 257;
                        if (format == PixelFormatEnum.Prgba64)
                        {
                            r = (r * a + 32767) / 65535;
                            g = (g * a + 32767) / 65535;
                            b = (b * a + 32767) / 65535;
                        }

                        Span<byte> p = row[(i * size)..];
                        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)r);
                        BinaryPrimitives.WriteUInt16LittleEndian(p[2..], (ushort)g);
                        BinaryPrimitives.WriteUInt16LittleEndian(p[4..], (ushort)b);
                        if (size == 8)
                        {
                            BinaryPrimitives.WriteUInt16LittleEndian(p[6..], (ushort)a);
                        }
                    }

                    break;
                }

                case PixelFormatEnum.Rgb128Float:
                case PixelFormatEnum.Rgba128Float:
                case PixelFormatEnum.Prgba128Float:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        float a = format == PixelFormatEnum.Rgb128Float ? 1 : (c >> 24) / 255f;
                        float scale = format == PixelFormatEnum.Prgba128Float ? a : 1;
                        Span<byte> p = row[(i * 16)..];
                        BinaryPrimitives.WriteSingleLittleEndian(p, s_srgbToLinear[(c >> 16) & 0xFF] * scale);
                        BinaryPrimitives.WriteSingleLittleEndian(p[4..], s_srgbToLinear[(c >> 8) & 0xFF] * scale);
                        BinaryPrimitives.WriteSingleLittleEndian(p[8..], s_srgbToLinear[c & 0xFF] * scale);
                        BinaryPrimitives.WriteSingleLittleEndian(p[12..], a);
                    }

                    break;

                case PixelFormatEnum.Cmyk32:
                    for (int i = 0; i < count; i++)
                    {
                        uint c = source[i];
                        int r = (int)((c >> 16) & 0xFF), g = (int)((c >> 8) & 0xFF), b = (int)(c & 0xFF);
                        int max = Math.Max(r, Math.Max(g, b));
                        int k = 255 - max;
                        int o = i * 4;
                        row[o] = (byte)(max == 0 ? 0 : (max - r) * 255 / max);
                        row[o + 1] = (byte)(max == 0 ? 0 : (max - g) * 255 / max);
                        row[o + 2] = (byte)(max == 0 ? 0 : (max - b) * 255 / max);
                        row[o + 3] = (byte)k;
                    }

                    break;

                default:
                    throw new NotSupportedException($"WPF NT: pixel format {format} is not supported.");
            }
        }

        /// <summary>
        /// Reads pixels as premultiplied 0xAARRGGBB (the renderer's texel format) without the straight round trip for
        /// premultiplied sources.
        /// </summary>
        internal static void ReadRowPremultiplied(PixelFormatEnum format, ReadOnlySpan<byte> row, int x, uint[] palette, Span<uint> destination)
        {
            if (format == PixelFormatEnum.Pbgra32)
            {
                for (int i = 0; i < destination.Length; i++)
                {
                    destination[i] = BinaryPrimitives.ReadUInt32LittleEndian(row[((x + i) * 4)..]);
                }

                return;
            }

            ReadRow(format, row, x, palette, destination);
            for (int i = 0; i < destination.Length; i++)
            {
                destination[i] = Premultiply(destination[i]);
            }
        }

        /// <summary>Copies <paramref name="bitCount"/> bits per row from a bit offset of the source to one of the destination.</summary>
        internal static unsafe void CopyBits(byte* destination, long destinationStride, long destinationBitOffset, byte* source, long sourceStride, long sourceBitOffset, int height, long bitCount)
        {
            for (int y = 0; y < height; y++)
            {
                byte* d = destination + (y * destinationStride);
                byte* s = source + (y * sourceStride);
                if (destinationBitOffset % 8 == 0 && sourceBitOffset % 8 == 0)
                {
                    long bytes = bitCount / 8;
                    Buffer.MemoryCopy(s + (sourceBitOffset / 8), d + (destinationBitOffset / 8), bytes, bytes);
                    int rest = (int)(bitCount % 8);
                    if (rest != 0)
                    {
                        byte mask = (byte)(0xFF << (8 - rest));
                        byte* db = d + (destinationBitOffset / 8) + bytes;
                        *db = (byte)((*db & ~mask) | (s[(sourceBitOffset / 8) + bytes] & mask));
                    }

                    continue;
                }

                for (long i = 0; i < bitCount; i++)
                {
                    long sb = sourceBitOffset + i;
                    long db = destinationBitOffset + i;
                    int bit = (s[sb >> 3] >> (7 - (int)(sb & 7))) & 1;
                    byte* target = d + (db >> 3);
                    int shift = 7 - (int)(db & 7);
                    *target = (byte)((*target & ~(1 << shift)) | (bit << shift));
                }
            }
        }

        internal static uint Premultiply(uint argb)
        {
            uint a = argb >> 24;
            if (a == 255)
            {
                return argb;
            }

            if (a == 0)
            {
                return 0;
            }

            uint r = ((((argb >> 16) & 0xFF) * a) + 127) / 255;
            uint g = ((((argb >> 8) & 0xFF) * a) + 127) / 255;
            uint b = (((argb & 0xFF) * a) + 127) / 255;
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        internal static uint Unpremultiply(uint argb)
        {
            uint a = argb >> 24;
            if (a == 255)
            {
                return argb;
            }

            if (a == 0)
            {
                return 0;
            }

            uint r = Math.Min(255, ((((argb >> 16) & 0xFF) * 255) + (a / 2)) / a);
            uint g = Math.Min(255, ((((argb >> 8) & 0xFF) * 255) + (a / 2)) / a);
            uint b = Math.Min(255, (((argb & 0xFF) * 255) + (a / 2)) / a);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        private static int ReadBits(ReadOnlySpan<byte> row, int pixel, int bpp)
        {
            if (bpp == 8)
            {
                return row[pixel];
            }

            int bit = pixel * bpp;
            int shift = 8 - bpp - (bit & 7);
            return (row[bit >> 3] >> shift) & ((1 << bpp) - 1);
        }

        private static void WriteBits(Span<byte> row, int pixel, int bpp, int value)
        {
            if (bpp == 8)
            {
                row[pixel] = (byte)value;
                return;
            }

            int bit = pixel * bpp;
            int shift = 8 - bpp - (bit & 7);
            int mask = ((1 << bpp) - 1) << shift;
            row[bit >> 3] = (byte)((row[bit >> 3] & ~mask) | ((value << shift) & mask));
        }

        private static uint Argb(int a, int r, int g, int b) => ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | (uint)b;

        private static uint Gray(byte v) => 0xFF000000 | ((uint)v << 16) | ((uint)v << 8) | v;

        private static int Luma(uint c) => (int)(((((c >> 16) & 0xFF) * 6966) + (((c >> 8) & 0xFF) * 23436) + ((c & 0xFF) * 2366) + 16384) >> 15);

        private static int From16(int v) => (v + 128) / 257;

        private static uint To10(uint v) => ((v * 1023) + 127) / 255;

        private static int ToSrgb(float linear)
        {
            if (!(linear > 0))
            {
                return 0;
            }

            return linear >= 1 ? 255 : s_linearToSrgb[(int)(linear * 4095 + 0.5f)];
        }

        private static float[] CreateSrgbToLinear()
        {
            var table = new float[256];
            for (int i = 0; i < 256; i++)
            {
                table[i] = (float)ColorConversion.SrgbToLinear(i / 255.0);
            }

            return table;
        }

        private static byte[] CreateLinearToSrgb()
        {
            var table = new byte[4096];
            for (int i = 0; i < table.Length; i++)
            {
                table[i] = (byte)Math.Round(ColorConversion.LinearToSrgb(i / 4095.0) * 255);
            }

            return table;
        }
    }
}
