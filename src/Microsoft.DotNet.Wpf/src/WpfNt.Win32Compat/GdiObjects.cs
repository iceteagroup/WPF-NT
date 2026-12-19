// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// GDI bitmaps, memory device contexts and icons on managed memory (docs/COMPATIBILITY.md, "GDI bitmaps"): what
/// applications do with GDI off screen, as editors that build cursors and drag images do: <c>CreateDIBSection</c>,
/// <c>CreateCompatibleBitmap</c>, <c>CreateBitmap</c>, <c>SelectObject</c> into a <c>CreateCompatibleDC</c>,
/// <c>BitBlt</c> between memory device contexts, <c>GetDIBits</c>/<c>SetDIBits</c>, <c>GetObject</c>,
/// <c>DeleteObject</c>; <c>CreateIconIndirect</c>/<c>GetIconInfo</c>/<c>DestroyIcon</c> (a cursor made so is shown by a
/// WPF <c>Cursor</c> made from its handle). Drawing on windows' device contexts does nothing: WPF NT draws windows.
/// Bitmaps are 1, 24 or 32 bits per pixel (other depths are stored as 32).
/// </summary>
internal static unsafe class GdiObjects
{
    private const long BitmapBase = 0x0B000000;
    private const long IconBase = 0x0C000000;
    private const long SystemCursorBase = 0x0C100000;
    private const long StockBase = 0x0F000000;

    /// <summary>The bitmap a memory device context has before one is selected into it (1 x 1, monochrome).</summary>
    internal static readonly IntPtr StockBitmap = (IntPtr)(StockBase + 0x100);

    private static readonly object s_lock = new();
    private static readonly Dictionary<IntPtr, Bitmap> s_bitmaps = new();
    private static readonly Dictionary<IntPtr, Icon> s_icons = new();
    private static readonly Dictionary<IntPtr, IntPtr> s_selected = new(); // memory DC -> bitmap
    private static long s_next;
    private static IntPtr s_cursor;

    /// <summary>A GDI bitmap: pixels in native memory (a DIB section's are the application's to write).</summary>
    internal sealed class Bitmap
    {
        public int Width;
        public int Height;
        public int BitCount;
        public int Stride;
        public bool TopDown;
        public bool IsDib;
        public byte* Bits;
        public uint[] Palette = [0xFF000000, 0xFFFFFFFF];

        public static Bitmap Create(int width, int height, int bitCount, bool topDown, bool dib, bool wordAligned = false)
        {
            bitCount = bitCount is 1 or 24 or 32 ? bitCount : 32;
            int bits = width * bitCount;
            int stride = wordAligned ? ((bits + 15) / 16) * 2 : ((bits + 31) / 32) * 4;
            var bitmap = new Bitmap { Width = width, Height = height, BitCount = bitCount, Stride = stride, TopDown = topDown, IsDib = dib };
            nuint size = (nuint)Math.Max(1, (long)stride * height);
            bitmap.Bits = (byte*)NativeMemory.AllocZeroed(size);
            return bitmap;
        }

        public byte* Row(int y) => Bits + ((long)(TopDown ? y : Height - 1 - y) * Stride);

        /// <summary>The pixel as 0xAARRGGBB (a 1-bit pixel through the palette; 24 bits opaque).</summary>
        public uint GetPixel(int x, int y)
        {
            byte* row = Row(y);
            switch (BitCount)
            {
                case 32:
                    return ((uint*)row)[x];
                case 24:
                    byte* p = row + (x * 3);
                    return 0xFF000000 | ((uint)p[2] << 16) | ((uint)p[1] << 8) | p[0];
                default:
                    return Palette[(row[x >> 3] >> (7 - (x & 7))) & 1];
            }
        }

        public void SetPixel(int x, int y, uint color)
        {
            byte* row = Row(y);
            switch (BitCount)
            {
                case 32:
                    ((uint*)row)[x] = color;
                    break;
                case 24:
                    byte* p = row + (x * 3);
                    p[0] = (byte)color;
                    p[1] = (byte)(color >> 8);
                    p[2] = (byte)(color >> 16);
                    break;
                default:
                    // To monochrome: the palette's colors map to their bit, others by brightness (light: 1).
                    uint rgb = color & 0xFFFFFF;
                    bool one = rgb == (Palette[1] & 0xFFFFFF) || (rgb != (Palette[0] & 0xFFFFFF) && Luminance(color) >= 128);
                    byte mask = (byte)(0x80 >> (x & 7));
                    row[x >> 3] = one ? (byte)(row[x >> 3] | mask) : (byte)(row[x >> 3] & ~mask);
                    break;
            }
        }

        public void Free()
        {
            if (Bits is not null)
            {
                NativeMemory.Free(Bits);
                Bits = null;
            }
        }
    }

    /// <summary>An icon or cursor: straight (not premultiplied) BGRA pixels, top-down, and the hot spot.</summary>
    internal sealed class Icon
    {
        public int Width;
        public int Height;
        public int HotspotX;
        public int HotspotY;
        public bool IsIcon;
        public uint[] Pixels = [];
    }

    private static int Luminance(uint c) => (int)((((c >> 16) & 0xFF) * 299) + (((c >> 8) & 0xFF) * 587) + ((c & 0xFF) * 114)) / 1000;

    private static IntPtr NextHandle(long baseValue) => (IntPtr)(baseValue + Interlocked.Increment(ref s_next));

    internal static Bitmap? BitmapOf(IntPtr handle)
    {
        lock (s_lock)
        {
            return s_bitmaps.TryGetValue(handle, out Bitmap? bitmap) ? bitmap : null;
        }
    }

    internal static IntPtr Add(Bitmap bitmap)
    {
        IntPtr handle = NextHandle(BitmapBase);
        lock (s_lock)
        {
            s_bitmaps[handle] = bitmap;
        }

        return handle;
    }

    internal static Bitmap? SelectedBitmapOf(IntPtr hdc) => SelectedBitmap(hdc);

    private static Bitmap? SelectedBitmap(IntPtr hdc)
    {
        lock (s_lock)
        {
            return s_selected.TryGetValue(hdc, out IntPtr handle) && s_bitmaps.TryGetValue(handle, out Bitmap? bitmap) ? bitmap : null;
        }
    }

    // ---- Bitmaps -------------------------------------------------------------------------------------------------

    // BITMAPINFOHEADER { DWORD biSize; LONG biWidth; LONG biHeight; WORD biPlanes; WORD biBitCount; DWORD biCompression;
    //   DWORD biSizeImage; LONG biXPelsPerMeter; LONG biYPelsPerMeter; DWORD biClrUsed; DWORD biClrImportant; } then the colors.
    private static (int Width, int Height, int BitCount, bool TopDown) ReadHeader(byte* info) =>
        (*(int*)(info + 4), Math.Abs(*(int*)(info + 8)), *(ushort*)(info + 14), *(int*)(info + 8) < 0);

    private static uint[]? ReadPalette(byte* info, int bitCount)
    {
        if (bitCount != 1)
        {
            return null;
        }

        int headerSize = *(int*)info;
        uint* colors = (uint*)(info + headerSize);
        return [0xFF000000 | (colors[0] & 0xFFFFFF), 0xFF000000 | (colors[1] & 0xFFFFFF)];
    }

    /// <summary><c>CreateDIBSection(HDC, BITMAPINFO*, usage, void** bits, HANDLE section, DWORD offset)</c>.</summary>
    [UnmanagedCallersOnly(EntryPoint = "CreateDIBSection")]
    private static IntPtr CreateDIBSection(IntPtr hdc, byte* info, uint usage, void** bits, IntPtr section, uint offset)
    {
        try
        {
            if (info is null)
            {
                SetLastError(ERROR_INVALID_PARAMETER);
                return IntPtr.Zero;
            }

            (int width, int height, int bitCount, bool topDown) = ReadHeader(info);
            if (width <= 0 || height <= 0 || section != IntPtr.Zero)
            {
                SetLastError(ERROR_INVALID_PARAMETER);
                return IntPtr.Zero;
            }

            Bitmap bitmap = Bitmap.Create(width, height, bitCount, topDown, dib: true);
            if (ReadPalette(info, bitmap.BitCount) is { } palette)
            {
                bitmap.Palette = palette;
            }

            if (bits is not null)
            {
                *bits = bitmap.Bits;
            }

            return Add(bitmap);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "CreateCompatibleBitmap")]
    private static IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height)
    {
        try
        {
            // A memory DC's compatible bitmap has its bitmap's format (monochrome for a new DC), a window's is 32 bits.
            int bitCount = SelectedBitmap(hdc) is { } selected ? selected.BitCount : Win32Handles.TryGetDeviceContext(hdc, out _) && IsMemoryDC(hdc) ? 1 : 32;
            return Add(Bitmap.Create(Math.Max(1, width), Math.Max(1, height), bitCount, topDown: true, dib: false));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary><c>CreateBitmap(width, height, planes, bitsPerPixel, bits)</c>: a device-dependent bitmap (rows word-aligned).</summary>
    [UnmanagedCallersOnly(EntryPoint = "CreateBitmap")]
    private static IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, byte* bits)
    {
        try
        {
            if (width <= 0 || height <= 0)
            {
                return IntPtr.Zero;
            }

            Bitmap bitmap = Bitmap.Create(width, height, (int)bitCount, topDown: true, dib: false, wordAligned: true);
            if (bits is not null && (int)bitCount == bitmap.BitCount)
            {
                Buffer.MemoryCopy(bits, bitmap.Bits, (long)bitmap.Stride * height, (long)bitmap.Stride * height);
            }

            return Add(bitmap);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // Memory DCs: the ones CreateCompatibleDC made (they get the stock bitmap).
    private static readonly HashSet<IntPtr> s_memoryDCs = new();

    internal static void OnMemoryDCCreated(IntPtr hdc)
    {
        lock (s_lock)
        {
            s_memoryDCs.Add(hdc);
        }
    }

    internal static void OnDCDeleted(IntPtr hdc)
    {
        lock (s_lock)
        {
            s_memoryDCs.Remove(hdc);
            s_selected.Remove(hdc);
        }
    }

    private static bool IsMemoryDC(IntPtr hdc)
    {
        lock (s_lock)
        {
            return s_memoryDCs.Contains(hdc);
        }
    }

    /// <summary>
    /// <c>SelectObject</c>: a bitmap into a memory device context (returns the one it replaces); fonts, pens and
    /// brushes are accepted and a stock object of the kind returned (WPF NT does no GDI drawing).
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "SelectObject")]
    private static IntPtr SelectObject(IntPtr hdc, IntPtr obj)
    {
        try
        {
            if (!Win32Handles.TryGetDeviceContext(hdc, out _) || obj == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            lock (s_lock)
            {
                if (s_bitmaps.ContainsKey(obj) || obj == StockBitmap)
                {
                    IntPtr previous = s_selected.TryGetValue(hdc, out IntPtr selected) ? selected : StockBitmap;
                    if (obj == StockBitmap)
                    {
                        s_selected.Remove(hdc);
                    }
                    else
                    {
                        s_selected[hdc] = obj;
                    }

                    return previous;
                }
            }

            // Regions return SIMPLEREGION; other objects a stock object.
            return (long)obj == 0x0E000001 ? (IntPtr)2 : (IntPtr)(StockBase + 1);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetStockObject")]
    private static IntPtr GetStockObject(int index) => index is >= 0 and <= 19 ? (IntPtr)(StockBase + 1 + index) : IntPtr.Zero;

    [UnmanagedCallersOnly(EntryPoint = "GetCurrentObject")]
    private static IntPtr GetCurrentObject(IntPtr hdc, uint type)
    {
        const uint OBJ_BITMAP = 7;
        if (type == OBJ_BITMAP)
        {
            lock (s_lock)
            {
                return s_selected.TryGetValue(hdc, out IntPtr selected) ? selected : StockBitmap;
            }
        }

        return (IntPtr)(StockBase + 1);
    }

    [UnmanagedCallersOnly(EntryPoint = "DeleteObject")]
    private static int DeleteObject(IntPtr obj)
    {
        lock (s_lock)
        {
            if (s_bitmaps.TryGetValue(obj, out Bitmap? bitmap))
            {
                // A bitmap selected into a device context cannot be deleted (as GDI).
                if (s_selected.ContainsValue(obj))
                {
                    return 0;
                }

                s_bitmaps.Remove(obj);
                bitmap.Free();
            }
        }

        return 1;
    }

    private const uint SRCCOPY = 0x00CC0020;
    private const uint SRCPAINT = 0x00EE0086;
    private const uint SRCAND = 0x008800C6;
    private const uint SRCINVERT = 0x00660046;
    private const uint NOTSRCCOPY = 0x00330008;
    private const uint DSTINVERT = 0x00550009;
    private const uint BLACKNESS = 0x00000042;
    private const uint WHITENESS = 0x00FF0062;
    private const uint CAPTUREBLT = 0x40000000;

    /// <summary>
    /// <c>BitBlt</c> between the bitmaps of memory device contexts: SRCCOPY, SRCPAINT, SRCAND, SRCINVERT, NOTSRCCOPY,
    /// DSTINVERT, BLACKNESS, WHITENESS (the other raster operations copy). A window's device context draws nothing
    /// (WPF NT draws windows); succeeds.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "BitBlt")]
    private static int BitBlt(IntPtr hdc, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint rop)
    {
        try
        {
            return Blt(hdc, x, y, width, height, source, sourceX, sourceY, rop & ~CAPTUREBLT) ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static bool Blt(IntPtr hdc, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint rop)
    {
        if (!Win32Handles.TryGetDeviceContext(hdc, out _))
        {
            return false;
        }

        if (SelectedBitmap(hdc) is not { } target)
        {
            return true;
        }

        Bitmap? from = rop is BLACKNESS or WHITENESS or DSTINVERT ? null : SelectedBitmap(source);
        if (from is null && rop is not (BLACKNESS or WHITENESS or DSTINVERT))
        {
            return Win32Handles.TryGetDeviceContext(source, out _);
        }

        for (int row = 0; row < height; row++)
        {
            int ty = y + row, sy = sourceY + row;
            if (ty < 0 || ty >= target.Height || (from is not null && (sy < 0 || sy >= from.Height)))
            {
                continue;
            }

            for (int column = 0; column < width; column++)
            {
                int tx = x + column, sx = sourceX + column;
                if (tx < 0 || tx >= target.Width || (from is not null && (sx < 0 || sx >= from.Width)))
                {
                    continue;
                }

                uint s = from?.GetPixel(sx, sy) ?? 0;
                uint d = rop is SRCCOPY or NOTSRCCOPY or BLACKNESS or WHITENESS ? 0 : target.GetPixel(tx, ty);
                uint result = rop switch
                {
                    SRCPAINT => s | d,
                    SRCAND => s & d,
                    SRCINVERT => (s ^ d) | 0xFF000000 & (s | d),
                    NOTSRCCOPY => ~s & 0x00FFFFFF | (s & 0xFF000000),
                    DSTINVERT => ~d & 0x00FFFFFF | (d & 0xFF000000),
                    BLACKNESS => 0xFF000000,
                    WHITENESS => 0xFFFFFFFF,
                    _ => s,
                };
                target.SetPixel(tx, ty, result);
            }
        }

        return true;
    }

    /// <summary>
    /// <c>GetObject</c> of a bitmap: BITMAP (32 bytes), or DIBSECTION (104 bytes) for a DIB section when the buffer
    /// takes it; no buffer: the size. Other objects: 0.
    /// </summary>
    internal static int GetObject(IntPtr obj, int size, byte* buffer)
    {
        if (BitmapOf(obj) is not { } bitmap)
        {
            return 0;
        }

        const int BitmapSize = 32, DibSectionSize = 104;
        int needed = bitmap.IsDib && size >= DibSectionSize ? DibSectionSize : BitmapSize;
        if (buffer is null)
        {
            return needed;
        }

        if (size < BitmapSize)
        {
            return 0;
        }

        new Span<byte>(buffer, needed).Clear();

        // BITMAP { LONG bmType; LONG bmWidth; LONG bmHeight; LONG bmWidthBytes; WORD bmPlanes; WORD bmBitsPixel; LPVOID bmBits; }
        *(int*)(buffer + 4) = bitmap.Width;
        *(int*)(buffer + 8) = bitmap.Height;
        *(int*)(buffer + 12) = bitmap.Stride;
        *(ushort*)(buffer + 16) = 1;
        *(ushort*)(buffer + 18) = (ushort)bitmap.BitCount;
        *(IntPtr*)(buffer + 24) = bitmap.IsDib ? (IntPtr)bitmap.Bits : IntPtr.Zero;
        if (needed == DibSectionSize)
        {
            // DIBSECTION { BITMAP dsBm; BITMAPINFOHEADER dsBmih; DWORD dsBitfields[3]; HANDLE dshSection; DWORD dsOffset; }
            byte* header = buffer + 32;
            *(int*)header = 40;
            *(int*)(header + 4) = bitmap.Width;
            *(int*)(header + 8) = bitmap.TopDown ? -bitmap.Height : bitmap.Height;
            *(ushort*)(header + 12) = 1;
            *(ushort*)(header + 14) = (ushort)bitmap.BitCount;
            *(int*)(header + 20) = bitmap.Stride * bitmap.Height;
        }

        return needed;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetObjectAuto")]
    private static int GetObjectAuto(IntPtr obj, int size, byte* buffer) => GetObject(obj, size, buffer);

    [UnmanagedCallersOnly(EntryPoint = "GetObjectW")]
    private static int GetObjectW(IntPtr obj, int size, byte* buffer) => GetObject(obj, size, buffer);

    [UnmanagedCallersOnly(EntryPoint = "GetObjectA")]
    private static int GetObjectA(IntPtr obj, int size, byte* buffer) => GetObject(obj, size, buffer);

    /// <summary>
    /// <c>GetDIBits(HDC, HBITMAP, start, lines, bits, BITMAPINFO*, usage)</c>: no bits: fills the header (the bitmap's
    /// size and depth, bottom-up); else copies the scan lines in the header's format (1, 24 or 32 bits; the sign of
    /// biHeight orders the rows). Returns the lines copied.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "GetDIBits")]
    private static int GetDIBits(IntPtr hdc, IntPtr obj, uint start, uint lines, byte* bits, byte* info, uint usage)
    {
        try
        {
            if (info is null || BitmapOf(obj) is not { } bitmap)
            {
                return 0;
            }

            if (bits is null)
            {
                int bitCount = *(ushort*)(info + 14);
                if (bitCount == 0)
                {
                    bitCount = bitmap.BitCount;
                }

                *(int*)(info + 4) = bitmap.Width;
                *(int*)(info + 8) = bitmap.Height;
                *(ushort*)(info + 12) = 1;
                *(ushort*)(info + 14) = (ushort)bitCount;
                *(int*)(info + 16) = 0;
                *(int*)(info + 20) = (((bitmap.Width * bitCount) + 31) / 32) * 4 * bitmap.Height;
                if (bitCount == 1 && *(int*)info >= 40)
                {
                    uint* colors = (uint*)(info + *(int*)info);
                    colors[0] = bitmap.Palette[0] & 0xFFFFFF;
                    colors[1] = bitmap.Palette[1] & 0xFFFFFF;
                }

                return bitmap.Height;
            }

            (int width, int height, int depth, bool topDown) = ReadHeader(info);
            Bitmap view = View(bits, width > 0 ? width : bitmap.Width, height > 0 ? height : bitmap.Height, depth, topDown);
            if (view.BitCount == 1 && *(int*)info >= 40)
            {
                uint* colors = (uint*)(info + *(int*)info);
                colors[0] = bitmap.Palette[0] & 0xFFFFFF;
                colors[1] = bitmap.Palette[1] & 0xFFFFFF;
            }

            return CopyLines(bitmap, view, (int)start, (int)lines);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary><c>SetDIBits(HDC, HBITMAP, start, lines, bits, BITMAPINFO*, usage)</c>: copies scan lines into the bitmap.</summary>
    [UnmanagedCallersOnly(EntryPoint = "SetDIBits")]
    private static int SetDIBits(IntPtr hdc, IntPtr obj, uint start, uint lines, byte* bits, byte* info, uint usage)
    {
        try
        {
            if (info is null || bits is null || BitmapOf(obj) is not { } bitmap)
            {
                return 0;
            }

            (int width, int height, int depth, bool topDown) = ReadHeader(info);
            Bitmap view = View(bits, width, height, depth, topDown);
            if (ReadPalette(info, view.BitCount) is { } palette)
            {
                view.Palette = palette;
            }

            return CopyLines(view, bitmap, (int)start, (int)lines);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // A bitmap over an application's buffer (not owned).
    private static Bitmap View(byte* bits, int width, int height, int bitCount, bool topDown)
    {
        bitCount = bitCount is 1 or 24 or 32 ? bitCount : 32;
        return new Bitmap { Width = width, Height = height, BitCount = bitCount, Stride = (((width * bitCount) + 31) / 32) * 4, TopDown = topDown, Bits = bits };
    }

    // Copies the scan lines start..start+lines (counted from the bottom, as DIB scan lines are) between two bitmaps.
    private static int CopyLines(Bitmap from, Bitmap to, int start, int lines)
    {
        int width = Math.Min(from.Width, to.Width);
        int height = Math.Min(from.Height, to.Height);
        int copied = 0;
        for (int line = start; line < start + lines && line < height; line++)
        {
            int fy = from.Height - 1 - line, ty = to.Height - 1 - line;
            for (int x = 0; x < width; x++)
            {
                to.SetPixel(x, ty, from.GetPixel(x, fy));
            }

            copied++;
        }

        return copied;
    }

    // ---- Icons and cursors ---------------------------------------------------------------------------------------

    // ICONINFO { BOOL fIcon; DWORD xHotspot; DWORD yHotspot; HBITMAP hbmMask; HBITMAP hbmColor; } (32 bytes on 64 bits)

    /// <summary>
    /// <c>CreateIconIndirect(ICONINFO*)</c>: an icon or cursor from a color bitmap (its alpha, else the mask's
    /// transparency) or a monochrome mask (AND over XOR halves). The cursor's image is registered with WPF NT, so a WPF
    /// <c>Cursor</c> made from the handle shows it.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "CreateIconIndirect")]
    private static IntPtr CreateIconIndirect(byte* info)
    {
        try
        {
            if (info is null)
            {
                return IntPtr.Zero;
            }

            bool isIcon = *(int*)info != 0;
            Bitmap? mask = BitmapOf(*(IntPtr*)(info + 16));
            Bitmap? color = BitmapOf(*(IntPtr*)(info + 24));
            if (mask is null && color is null)
            {
                SetLastError(ERROR_INVALID_PARAMETER);
                return IntPtr.Zero;
            }

            Icon icon = MakeIcon(mask, color);
            icon.IsIcon = isIcon;
            icon.HotspotX = isIcon ? icon.Width / 2 : *(int*)(info + 4);
            icon.HotspotY = isIcon ? icon.Height / 2 : *(int*)(info + 8);
            IntPtr handle = NextHandle(IconBase);
            lock (s_lock)
            {
                s_icons[handle] = icon;
            }

            Win32Handles.SetCursorImage(handle, CursorFile(icon));
            return handle;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static Icon MakeIcon(Bitmap? mask, Bitmap? color)
    {
        int width = color?.Width ?? mask!.Width;
        int height = color?.Height ?? mask!.Height / 2;
        var icon = new Icon { Width = width, Height = height, Pixels = new uint[width * height] };
        bool alpha = false;
        if (color is { BitCount: 32 })
        {
            for (int y = 0; y < height && !alpha; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if ((color.GetPixel(x, y) & 0xFF000000) != 0)
                    {
                        alpha = true;
                        break;
                    }
                }
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                uint pixel;
                if (color is not null)
                {
                    uint c = color.GetPixel(x, y);
                    bool transparent = mask is not null && x < mask.Width && y < mask.Height && (mask.GetPixel(x, y) & 0xFFFFFF) != 0;
                    pixel = alpha ? c : transparent ? 0 : (c | 0xFF000000);
                }
                else
                {
                    // Monochrome: AND (top half) and XOR (bottom half). AND 1 + XOR 1 inverts the screen: black here.
                    bool and = (mask!.GetPixel(x, y) & 0xFFFFFF) != 0;
                    bool xor = (mask.GetPixel(x, y + height) & 0xFFFFFF) != 0;
                    pixel = and && !xor ? 0 : xor && !and ? 0xFFFFFFFF : 0xFF000000;
                }

                icon.Pixels[(y * width) + x] = pixel;
            }
        }

        return icon;
    }

    /// <summary>The <c>.cur</c> file of an icon: one 32-bit DIB image with its AND mask, and the hot spot.</summary>
    internal static byte[] CursorFile(Icon icon)
    {
        int w = icon.Width, h = icon.Height;
        int maskStride = ((w + 31) / 32) * 4;
        int imageSize = 40 + (w * h * 4) + (maskStride * h);
        var file = new byte[6 + 16 + imageSize];
        Span<byte> s = file;
        BinaryPrimitives.WriteUInt16LittleEndian(s[2..], 2); // cursor
        BinaryPrimitives.WriteUInt16LittleEndian(s[4..], 1);
        s[6] = (byte)(w >= 256 ? 0 : w);
        s[7] = (byte)(h >= 256 ? 0 : h);
        BinaryPrimitives.WriteUInt16LittleEndian(s[10..], (ushort)icon.HotspotX);
        BinaryPrimitives.WriteUInt16LittleEndian(s[12..], (ushort)icon.HotspotY);
        BinaryPrimitives.WriteInt32LittleEndian(s[14..], imageSize);
        BinaryPrimitives.WriteInt32LittleEndian(s[18..], 22);
        Span<byte> image = s[22..];
        BinaryPrimitives.WriteInt32LittleEndian(image, 40);
        BinaryPrimitives.WriteInt32LittleEndian(image[4..], w);
        BinaryPrimitives.WriteInt32LittleEndian(image[8..], h * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(image[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image[14..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(image[20..], (w * h * 4) + (maskStride * h));
        int pixels = 40, masks = 40 + (w * h * 4);
        for (int y = 0; y < h; y++)
        {
            int row = h - 1 - y; // bottom-up
            for (int x = 0; x < w; x++)
            {
                uint p = icon.Pixels[(y * w) + x];
                BinaryPrimitives.WriteUInt32LittleEndian(image[(pixels + (((row * w) + x) * 4))..], p);
                if ((p >> 24) == 0)
                {
                    image[masks + (row * maskStride) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }

        return file;
    }

    internal static Icon? IconOf(IntPtr handle)
    {
        lock (s_lock)
        {
            return s_icons.TryGetValue(handle, out Icon? icon) ? icon : null;
        }
    }

    /// <summary><c>GetIconInfo(HICON, ICONINFO*)</c>: new copies of the icon's bitmaps (32-bit color, monochrome mask) and the hot spot.</summary>
    [UnmanagedCallersOnly(EntryPoint = "GetIconInfo")]
    private static int GetIconInfo(IntPtr handle, byte* info)
    {
        try
        {
            if (info is null || IconOf(handle) is not { } icon)
            {
                SetLastError(ERROR_INVALID_PARAMETER);
                return 0;
            }

            Bitmap color = Bitmap.Create(icon.Width, icon.Height, 32, topDown: false, dib: true);
            Bitmap mask = Bitmap.Create(icon.Width, icon.Height, 1, topDown: true, dib: false, wordAligned: true);
            for (int y = 0; y < icon.Height; y++)
            {
                for (int x = 0; x < icon.Width; x++)
                {
                    uint p = icon.Pixels[(y * icon.Width) + x];
                    color.SetPixel(x, y, p);
                    mask.SetPixel(x, y, (p >> 24) == 0 ? 0xFFFFFFFF : 0xFF000000);
                }
            }

            *(int*)info = icon.IsIcon ? 1 : 0;
            *(int*)(info + 4) = icon.HotspotX;
            *(int*)(info + 8) = icon.HotspotY;
            *(IntPtr*)(info + 16) = Add(mask);
            *(IntPtr*)(info + 24) = Add(color);
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "DestroyIcon")]
    private static int DestroyIcon(IntPtr handle) => Destroy(handle);

    [UnmanagedCallersOnly(EntryPoint = "DestroyCursor")]
    private static int DestroyCursor(IntPtr handle) => Destroy(handle);

    private static int Destroy(IntPtr handle)
    {
        lock (s_lock)
        {
            if (!s_icons.Remove(handle))
            {
                return 1;
            }
        }

        Win32Handles.SetCursorImage(handle, null);
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "CopyIcon")]
    private static IntPtr CopyIcon(IntPtr handle)
    {
        if (IconOf(handle) is not { } icon)
        {
            return IntPtr.Zero;
        }

        var copy = new Icon { Width = icon.Width, Height = icon.Height, HotspotX = icon.HotspotX, HotspotY = icon.HotspotY, IsIcon = icon.IsIcon, Pixels = (uint[])icon.Pixels.Clone() };
        IntPtr result = NextHandle(IconBase);
        lock (s_lock)
        {
            s_icons[result] = copy;
        }

        Win32Handles.SetCursorImage(result, CursorFile(copy));
        return result;
    }

    /// <summary>
    /// <c>LoadCursor(NULL, IDC_*)</c>: a handle of a system cursor (IDC_ARROW 32512 to IDC_HELP 32651); a cursor of a
    /// module's resources does not exist (zero).
    /// </summary>
    internal static IntPtr LoadSystemCursor(IntPtr module, IntPtr name)
    {
        long id = (long)name;
        if (module == IntPtr.Zero && id is >= 32512 and <= 32651)
        {
            return (IntPtr)(SystemCursorBase + id);
        }

        SetLastError(1813); // ERROR_RESOURCE_TYPE_NOT_FOUND
        return IntPtr.Zero;
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadCursor")]
    private static IntPtr LoadCursor(IntPtr module, IntPtr name) => LoadSystemCursor(module, name);

    [UnmanagedCallersOnly(EntryPoint = "LoadCursorW")]
    private static IntPtr LoadCursorW(IntPtr module, IntPtr name) => LoadSystemCursor(module, name);

    [UnmanagedCallersOnly(EntryPoint = "LoadCursorA")]
    private static IntPtr LoadCursorA(IntPtr module, IntPtr name) => LoadSystemCursor(module, name);

    /// <summary>
    /// <c>SetCursor</c>: remembers the cursor (<c>GetCursor</c>) and returns the previous one. WPF sets the pointer's
    /// cursor itself (<c>Mouse.OverrideCursor</c>, <c>FrameworkElement.Cursor</c>), at the pointer's next move.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "SetCursor")]
    private static IntPtr SetCursor(IntPtr cursor) => Interlocked.Exchange(ref s_cursor, cursor);

    [UnmanagedCallersOnly(EntryPoint = "GetCursor")]
    private static IntPtr GetCursor() => Volatile.Read(ref s_cursor);
}
