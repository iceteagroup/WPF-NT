// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// Window icons and cursors from WPF NT's images: <c>Window.Icon</c> becomes the window's big and small icons
/// (<c>WM_SETICON</c>) at the sizes of the window's DPI, cursor files (<c>new Cursor(stream)</c>) become cursors
/// (<c>LoadImage</c>, animated ones included).
/// </summary>
internal static unsafe class WindowsIcons
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PlatformCursorImage, CursorHandle> s_cursors = new();

    /// <summary>
    /// Scales 32-bit BGRA pixels (not premultiplied, top-down) to a square icon of <paramref name="size"/> pixels: the
    /// image keeps its aspect ratio, centered, and is averaged over the source pixels each target pixel covers (weighted
    /// by alpha, so transparent pixels do not darken the edges).
    /// </summary>
    internal static byte[] Scale(ReadOnlySpan<byte> pixels, int width, int height, int size)
    {
        var result = new byte[size * size * 4];
        if (width <= 0 || height <= 0 || size <= 0)
        {
            return result;
        }

        double factor = Math.Min((double)size / width, (double)size / height);
        double scaledWidth = width * factor, scaledHeight = height * factor;
        double offsetX = (size - scaledWidth) / 2, offsetY = (size - scaledHeight) / 2;
        for (int ty = 0; ty < size; ty++)
        {
            // The source rectangle the target pixel covers.
            double sy0 = (ty - offsetY) / factor, sy1 = (ty + 1 - offsetY) / factor;
            if (sy1 <= 0 || sy0 >= height)
            {
                continue;
            }

            for (int tx = 0; tx < size; tx++)
            {
                double sx0 = (tx - offsetX) / factor, sx1 = (tx + 1 - offsetX) / factor;
                if (sx1 <= 0 || sx0 >= width)
                {
                    continue;
                }

                double b = 0, g = 0, r = 0, a = 0, area = 0;
                for (int sy = Math.Max(0, (int)Math.Floor(sy0)); sy < Math.Min(height, (int)Math.Ceiling(sy1)); sy++)
                {
                    double hy = Math.Min(sy + 1, sy1) - Math.Max(sy, sy0);
                    for (int sx = Math.Max(0, (int)Math.Floor(sx0)); sx < Math.Min(width, (int)Math.Ceiling(sx1)); sx++)
                    {
                        double w = (Math.Min(sx + 1, sx1) - Math.Max(sx, sx0)) * hy;
                        int i = ((sy * width) + sx) * 4;
                        double alpha = pixels[i + 3] / 255.0;
                        b += pixels[i] * alpha * w;
                        g += pixels[i + 1] * alpha * w;
                        r += pixels[i + 2] * alpha * w;
                        a += alpha * w;
                        area += w;
                    }
                }

                // The target pixel's coverage: partly outside the image counts as transparent.
                double full = (Math.Min(tx + 1, offsetX + scaledWidth) - Math.Max(tx, offsetX)) * (Math.Min(ty + 1, offsetY + scaledHeight) - Math.Max(ty, offsetY));
                if (area <= 0 || a <= 0)
                {
                    continue;
                }

                int o = ((ty * size) + tx) * 4;
                result[o] = (byte)Math.Clamp(Math.Round(b / a), 0, 255);
                result[o + 1] = (byte)Math.Clamp(Math.Round(g / a), 0, 255);
                result[o + 2] = (byte)Math.Clamp(Math.Round(r / a), 0, 255);
                result[o + 3] = (byte)Math.Clamp(Math.Round(255 * a / area * Math.Clamp(full, 0, 1)), 0, 255);
            }
        }

        return result;
    }

    /// <summary>Creates an icon (<c>CreateIconIndirect</c>) from square BGRA pixels with alpha.</summary>
    internal static IntPtr CreateIcon(byte[] pixels, int size)
    {
        var header = new Win32.BITMAPINFOHEADER
        {
            BiSize = (uint)sizeof(Win32.BITMAPINFOHEADER),
            BiWidth = size,
            BiHeight = -size,
            BiPlanes = 1,
            BiBitCount = 32,
        };
        void* bits;
        IntPtr color = Win32.CreateDIBSection(IntPtr.Zero, &header, Win32.DIB_RGB_COLORS, &bits, IntPtr.Zero, 0);
        if (color == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        pixels.AsSpan(0, size * size * 4).CopyTo(new Span<byte>(bits, size * size * 4));

        // With an alpha channel the mask is not used for drawing, but must be there (all zero: opaque).
        IntPtr mask = Win32.CreateBitmap(size, size, 1, 1, null);
        var info = new Win32.ICONINFO { FIcon = 1, HbmMask = mask, HbmColor = color };
        IntPtr icon = Win32.CreateIconIndirect(&info);
        Win32.DeleteObject(color);
        Win32.DeleteObject(mask);
        return icon;
    }

    /// <summary>
    /// Gets the cursor of a cursor file (created once per <see cref="PlatformCursorImage"/>): <c>LoadImage</c> reads it
    /// from a temporary file as WPF's <c>Cursor</c> does on Win32, so animated cursors animate. Zero when Windows cannot
    /// load it.
    /// </summary>
    internal static IntPtr Cursor(PlatformCursorImage image)
    {
        if (s_cursors.TryGetValue(image, out CursorHandle? cached))
        {
            return cached.Handle;
        }

        IntPtr handle = IntPtr.Zero;
        string path = Path.Combine(Path.GetTempPath(), "wpfnt-cursor-" + Guid.NewGuid().ToString("N") + (image.Info.Animated ? ".ani" : ".cur"));
        try
        {
            File.WriteAllBytes(path, image.Data);
            handle = Win32.LoadImage(IntPtr.Zero, path, Win32.IMAGE_CURSOR, 0, 0, Win32.LR_LOADFROMFILE | (image.ScaleWithDpi ? Win32.LR_DEFAULTSIZE : 0));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        s_cursors.AddOrUpdate(image, new CursorHandle(handle));
        return handle;
    }

    /// <summary>The icon sizes of a DPI: big (<c>SM_CXICON</c>) and small (<c>SM_CXSMICON</c>).</summary>
    internal static (int Big, int Small) IconSizes(uint dpi)
    {
        int big = Win32.GetSystemMetricsForDpi(Win32.SM_CXICON, dpi);
        int small = Win32.GetSystemMetricsForDpi(Win32.SM_CXSMICON, dpi);
        return (big > 0 ? big : (int)Math.Round(32 * dpi / 96.0), small > 0 ? small : (int)Math.Round(16 * dpi / 96.0));
    }

    // Destroys a loaded cursor with its image.
    private sealed class CursorHandle
    {
        internal CursorHandle(IntPtr handle) => Handle = handle;

        ~CursorHandle()
        {
            // Not while it may be the current cursor: cursors loaded from files are few and live with their image.
            if (Handle != IntPtr.Zero && Win32.GetCursor() != Handle)
            {
                Win32.DestroyCursor(Handle);
            }
        }

        internal IntPtr Handle { get; }
    }
}

/// <summary>A window's icons from <c>Window.Icon</c>, destroyed with the window or when the icon changes.</summary>
internal sealed class WindowIcon : IDisposable
{
    private readonly List<IntPtr> _icons = new();

    internal IntPtr Big { get; private set; }

    internal IntPtr Small { get; private set; }

    /// <summary>Creates the big and small icons of an image for a DPI.</summary>
    internal static WindowIcon Create(ReadOnlySpan<byte> pixels, int width, int height, uint dpi)
    {
        var icon = new WindowIcon();
        (int big, int small) = WindowsIcons.IconSizes(dpi);
        icon.Big = WindowsIcons.CreateIcon(WindowsIcons.Scale(pixels, width, height, big), big);
        icon.Small = small == big ? icon.Big : WindowsIcons.CreateIcon(WindowsIcons.Scale(pixels, width, height, small), small);
        icon._icons.Add(icon.Big);
        if (icon.Small != icon.Big)
        {
            icon._icons.Add(icon.Small);
        }

        return icon;
    }

    public void Dispose()
    {
        foreach (IntPtr handle in _icons)
        {
            if (handle != IntPtr.Zero)
            {
                Win32.DestroyIcon(handle);
            }
        }

        _icons.Clear();
    }
}
