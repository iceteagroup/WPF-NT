// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace MS.Internal.WpfNt.Imaging
{
    /// <summary>
    /// The WIC pixel formats WPF uses (the values of <c>PixelFormats</c>): GUIDs, bits per pixel and channel layouts.
    /// The last byte of each WIC GUID is the <see cref="PixelFormatEnum"/> value.
    /// </summary>
    internal static class WicPixelFormats
    {
        internal static Guid Bgra32 { get; } = FromEnum(PixelFormatEnum.Bgra32);

        internal static Guid Pbgra32 { get; } = FromEnum(PixelFormatEnum.Pbgra32);

        internal static Guid Bgr32 { get; } = FromEnum(PixelFormatEnum.Bgr32);

        /// <summary>Returns the WIC GUID of a WPF pixel format.</summary>
        internal static Guid FromEnum(PixelFormatEnum format) =>
            new(0x6fddc324, 0x4e03, 0x4bfe, 0xb1, 0x85, 0x3d, 0x77, 0x76, 0x8d, 0xc9, (byte)format);

        /// <summary>Returns the WPF pixel format of a WIC GUID, or <see cref="PixelFormatEnum.Default"/> if it is not one.</summary>
        internal static PixelFormatEnum ToEnum(Guid guid)
        {
            Span<byte> bytes = stackalloc byte[16];
            guid.TryWriteBytes(bytes);
            byte last = bytes[15];
            return last is > 0 and <= 0x1C && FromEnum((PixelFormatEnum)last) == guid && Info((PixelFormatEnum)last).BitsPerPixel > 0
                ? (PixelFormatEnum)last
                : PixelFormatEnum.Default;
        }

        /// <summary>Gets the description of a WPF pixel format (bits per pixel 0 for unknown formats).</summary>
        internal static PixelFormatInfo Info(PixelFormatEnum format) => format switch
        {
            PixelFormatEnum.Indexed1 => new(1, PixelFlags.Indexed, Channels(1)),
            PixelFormatEnum.Indexed2 => new(2, PixelFlags.Indexed, Channels(2)),
            PixelFormatEnum.Indexed4 => new(4, PixelFlags.Indexed, Channels(4)),
            PixelFormatEnum.Indexed8 => new(8, PixelFlags.Indexed, Channels(8)),
            PixelFormatEnum.BlackWhite => new(1, PixelFlags.Gray, Channels(1)),
            PixelFormatEnum.Gray2 => new(2, PixelFlags.Gray, Channels(2)),
            PixelFormatEnum.Gray4 => new(4, PixelFlags.Gray, Channels(4)),
            PixelFormatEnum.Gray8 => new(8, PixelFlags.Gray, Channels(8)),
            PixelFormatEnum.Gray16 => new(16, PixelFlags.Gray, Channels(16)),
            PixelFormatEnum.Gray32Float => new(32, PixelFlags.Gray | PixelFlags.Linear, Channels(32)),
            PixelFormatEnum.Bgr555 => new(16, PixelFlags.None, Channels(5, 5, 5)),
            PixelFormatEnum.Bgr565 => new(16, PixelFlags.None, Channels(5, 6, 5)),
            PixelFormatEnum.Bgr24 or PixelFormatEnum.Rgb24 => new(24, PixelFlags.None, Channels(8, 8, 8)),
            PixelFormatEnum.Bgr32 => new(32, PixelFlags.None, Channels(8, 8, 8)),
            PixelFormatEnum.Bgra32 => new(32, PixelFlags.Alpha, Channels(8, 8, 8, 8)),
            PixelFormatEnum.Pbgra32 => new(32, PixelFlags.Alpha | PixelFlags.Premultiplied, Channels(8, 8, 8, 8)),
            PixelFormatEnum.Bgr101010 => new(32, PixelFlags.None, Channels(10, 10, 10)),
            PixelFormatEnum.Rgb48 => new(48, PixelFlags.None, Channels(16, 16, 16)),
            PixelFormatEnum.Rgba64 => new(64, PixelFlags.Alpha, Channels(16, 16, 16, 16)),
            PixelFormatEnum.Prgba64 => new(64, PixelFlags.Alpha | PixelFlags.Premultiplied, Channels(16, 16, 16, 16)),
            PixelFormatEnum.Rgb128Float => new(128, PixelFlags.Linear, Channels(32, 32, 32)),
            PixelFormatEnum.Rgba128Float => new(128, PixelFlags.Alpha | PixelFlags.Linear, Channels(32, 32, 32, 32)),
            PixelFormatEnum.Prgba128Float => new(128, PixelFlags.Alpha | PixelFlags.Premultiplied | PixelFlags.Linear, Channels(32, 32, 32, 32)),
            PixelFormatEnum.Cmyk32 => new(32, PixelFlags.None, Channels(8, 8, 8, 8)),
            _ => new(0, PixelFlags.None, Array.Empty<(int, int)>()),
        };

        /// <summary>Gets the description of a WIC pixel format GUID.</summary>
        internal static PixelFormatInfo Info(Guid format) => Info(ToEnum(format));

        /// <summary>Returns a channel's mask (WIC <c>IWICPixelFormatInfo::GetChannelMask</c>): little-endian bytes of one pixel.</summary>
        internal static byte[] ChannelMask(PixelFormatInfo info, int channel)
        {
            var mask = new byte[(info.BitsPerPixel + 7) / 8];
            (int offset, int bits) = info.Channels[channel];
            for (int bit = offset; bit < offset + bits; bit++)
            {
                mask[bit / 8] |= (byte)(1 << (bit % 8));
            }

            return mask;
        }

        private static (int Offset, int Bits)[] Channels(params int[] bits)
        {
            var channels = new (int, int)[bits.Length];
            int offset = 0;
            for (int i = 0; i < bits.Length; i++)
            {
                channels[i] = (offset, bits[i]);
                offset += bits[i];
            }

            return channels;
        }
    }

    [Flags]
    internal enum PixelFlags
    {
        None = 0,
        Alpha = 1,
        Premultiplied = 2,
        Indexed = 4,
        Gray = 8,
        Linear = 16,
    }

    /// <summary>A pixel format: bits per pixel, flags and the bit ranges of its channels (in memory order).</summary>
    internal readonly record struct PixelFormatInfo(int BitsPerPixel, PixelFlags Flags, (int Offset, int Bits)[] Channels)
    {
        internal bool HasAlpha => (Flags & PixelFlags.Alpha) != 0;

        internal bool IsIndexed => (Flags & PixelFlags.Indexed) != 0;

        /// <summary>Gets the stride WIC uses for a width: rows padded to 4 bytes.</summary>
        internal int Stride(int width) => checked(((width * BitsPerPixel) + 31) / 32 * 4);
    }
}
