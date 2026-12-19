// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>Core Graphics images of BGRA pixels, and image conversions through <c>NSBitmapImageRep</c>.</summary>
internal static unsafe class MacImages
{
    /// <summary>
    /// A <c>CGImage</c> of 32-bit BGRA pixels that takes ownership of <paramref name="pixels"/> (allocated with
    /// <see cref="NativeMemory.Alloc(nuint)"/>, freed when Core Graphics releases the image); premultiplied alpha, or
    /// opaque pixels (alpha ignored). Returns a retained image, or zero.
    /// </summary>
    internal static nint CreateImageTakingMemory(void* pixels, int width, int height, bool premultiplied)
    {
        nuint size = (nuint)(width * height * 4);
        nint provider = ObjC.CGDataProviderCreateWithData(0, pixels, size, &FreePixels);
        if (provider == 0)
        {
            NativeMemory.Free(pixels);
            return 0;
        }

        uint info = AppKit.kCGBitmapByteOrder32Little | (premultiplied ? AppKit.kCGImageAlphaPremultipliedFirst : AppKit.kCGImageAlphaNoneSkipFirst);
        nint image = ObjC.CGImageCreate((nuint)width, (nuint)height, 8, 32, (nuint)(width * 4), ObjC.SrgbColorSpace, info, provider, null, 0, 0);
        ObjC.CGDataProviderRelease(provider);
        return image;
    }

    /// <summary>A <c>CGImage</c> with a copy of BGRA pixels (straight alpha is premultiplied); retained, or zero.</summary>
    internal static nint CreateImage(ReadOnlySpan<byte> pixels, int width, int height, int stride, bool premultiplied)
    {
        int row = width * 4;
        byte* copy = (byte*)NativeMemory.Alloc((nuint)(row * height));
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> source = pixels.Slice(y * stride, row);
            var target = new Span<byte>(copy + ((long)y * row), row);
            source.CopyTo(target);
            if (!premultiplied)
            {
                for (int x = 0; x < row; x += 4)
                {
                    int a = target[x + 3];
                    if (a != 255)
                    {
                        target[x] = (byte)((target[x] * a + 127) / 255);
                        target[x + 1] = (byte)((target[x + 1] * a + 127) / 255);
                        target[x + 2] = (byte)((target[x + 2] * a + 127) / 255);
                    }
                }
            }
        }

        return CreateImageTakingMemory(copy, width, height, premultiplied: true);
    }

    [UnmanagedCallersOnly]
    private static void FreePixels(nint info, void* data, nuint size) => NativeMemory.Free(data);

    /// <summary>PNG bytes of TIFF bytes (images other applications place), or null.</summary>
    internal static byte[]? TiffToPng(byte[] tiff)
    {
        nint rep = ObjC.Send(ObjC.Class("NSBitmapImageRep"), "imageRepWithData:", ObjC.NSData(tiff));
        if (rep == 0)
        {
            return null;
        }

        // NSBitmapImageFileTypePNG = 4.
        nint properties = ObjC.Send(ObjC.Class("NSDictionary"), "dictionary");
        return ObjC.ToBytes(ObjC.Send(rep, "representationUsingType:properties:", 4, properties));
    }

    /// <summary>An autoreleased <c>NSImage</c> of image bytes (PNG, TIFF, ...), or zero.</summary>
    internal static nint ImageFromData(byte[] data)
    {
        nint image = ObjC.Send(ObjC.Send(ObjC.Class("NSImage"), "alloc"), "initWithData:", ObjC.NSData(data));
        return ObjC.Autorelease(image);
    }
}
