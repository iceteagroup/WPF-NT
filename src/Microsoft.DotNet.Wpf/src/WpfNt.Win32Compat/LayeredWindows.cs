// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WpfNt.Platform;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// What an application's own layered windows call (docs/COMPATIBILITY.md, "Layered windows"): ControlzEx's glow
/// windows (MahApps.Metro, Fluent.Ribbon) are four <c>WS_EX_LAYERED | WS_EX_TOOLWINDOW</c> popups made with
/// <c>CreateWindowEx</c> around a window, positioned with <c>BeginDeferWindowPos</c>/<c>DeferWindowPos</c>/
/// <c>EndDeferWindowPos</c>, drawn off screen with <c>AlphaBlend</c> and put on screen with
/// <c>UpdateLayeredWindow</c>. Outside Windows such a window is a window of <see cref="WindowClasses"/>: it has a
/// handle, a window procedure, a position and a size, and it is never shown (no platform window is created for it, so
/// there is nothing on screen or in the task bar). The calls succeed and keep the window's state; the drawing is done
/// for real on the memory device contexts' bitmaps.
/// </summary>
internal static unsafe class LayeredWindows
{
    // ---- BeginDeferWindowPos, DeferWindowPos, EndDeferWindowPos -----------------------------------------------

    private readonly record struct Position(IntPtr Window, int X, int Y, int Width, int Height, uint Flags);

    private static readonly object s_lock = new();
    private static readonly Dictionary<IntPtr, List<Position>> s_deferred = new();

    // HDWP values: their own range, between the GDI bitmaps (0x0B......) and icons (0x0C......) and the regions (0x0E......).
    private static long s_nextDeferred = 0x0D500000;

    private const int ERROR_INVALID_DWP_HANDLE = 1405;

    /// <summary><c>BeginDeferWindowPos</c>: a new, empty list of window positions.</summary>
    [UnmanagedCallersOnly(EntryPoint = "BeginDeferWindowPos")]
    private static IntPtr BeginDeferWindowPos(int count)
    {
        if (count < 0)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return IntPtr.Zero;
        }

        IntPtr handle = (IntPtr)Interlocked.Increment(ref s_nextDeferred);
        lock (s_lock)
        {
            s_deferred[handle] = new List<Position>(Math.Min(count, 64));
        }

        return handle;
    }

    /// <summary>
    /// <c>DeferWindowPos</c>: adds a window's new position to the list (a window listed twice keeps its last entry's
    /// place in the order, as the calls were made). Returns the list's handle; an unknown window fails and, as on
    /// Windows, ends the list.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "DeferWindowPos")]
    private static IntPtr DeferWindowPos(IntPtr deferred, IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags)
    {
        lock (s_lock)
        {
            if (!s_deferred.TryGetValue(deferred, out List<Position>? list))
            {
                SetLastError(ERROR_INVALID_DWP_HANDLE);
                return IntPtr.Zero;
            }

            if (Window(hwnd) is null)
            {
                s_deferred.Remove(deferred);
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return IntPtr.Zero;
            }

            list.Add(new Position(hwnd, x, y, width, height, flags));
            return deferred;
        }
    }

    /// <summary><c>EndDeferWindowPos</c>: applies the list, each entry as one <c>SetWindowPos</c>, in the order given.</summary>
    [UnmanagedCallersOnly(EntryPoint = "EndDeferWindowPos")]
    private static int EndDeferWindowPos(IntPtr deferred)
    {
        try
        {
            List<Position>? list;
            lock (s_lock)
            {
                if (!s_deferred.Remove(deferred, out list))
                {
                    SetLastError(ERROR_INVALID_DWP_HANDLE);
                    return 0;
                }
            }

            foreach (Position p in list)
            {
                // A window destroyed since it was listed is skipped.
                if (Window(p.Window) is not null)
                {
                    User32.SetPosition(p.Window, p.X, p.Y, p.Width, p.Height, p.Flags);
                }
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // ---- UpdateLayeredWindow, SetLayeredWindowAttributes --------------------------------------------------------

    private const uint LWA_ALPHA = 0x2;

    /// <summary>
    /// <c>UpdateLayeredWindow</c> on a window made with <c>CreateWindowEx</c>: the window takes the position and size
    /// given and the call succeeds; the bitmap is not shown (such windows are never on screen). Any other window fails
    /// as a window without <c>WS_EX_LAYERED</c> does on Windows (<c>ERROR_INVALID_PARAMETER</c>): WPF NT draws its
    /// own windows.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "UpdateLayeredWindow")]
    private static int UpdateLayeredWindow(IntPtr hwnd, IntPtr destination, POINT* position, POINT* size, IntPtr source, POINT* sourcePosition,
        uint colorKey, uint* blend, uint flags)
    {
        try
        {
            if (Window(hwnd) is not WindowClasses.ClassWindow window)
            {
                SetLastError(Window(hwnd) is null ? ERROR_INVALID_WINDOW_HANDLE : ERROR_INVALID_PARAMETER);
                return 0;
            }

            window.SetBounds(
                position is null ? null : position->X,
                position is null ? null : position->Y,
                size is null ? null : size->X,
                size is null ? null : size->Y);
            SetLastError(ERROR_SUCCESS);
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>SetLayeredWindowAttributes</c>: <c>LWA_ALPHA</c> on a WPF NT window sets the platform window's opacity where
    /// the platform has one (<c>IPlatformWindow.SetOpacity</c>); a color key is accepted without effect. Succeeds for
    /// every window.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "SetLayeredWindowAttributes")]
    private static int SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                SetLastError(ERROR_INVALID_WINDOW_HANDLE);
                return 0;
            }

            if ((flags & LWA_ALPHA) != 0)
            {
                window.PlatformWindow?.SetOpacity(alpha / 255.0);
            }

            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    // ---- msimg32: AlphaBlend; gdi32: GetPixel ---------------------------------------------------------------------

    private const byte AC_SRC_ALPHA = 1;

    /// <summary>
    /// msimg32's <c>AlphaBlend</c> between the bitmaps of memory device contexts: the source rectangle, stretched to
    /// the destination rectangle (nearest pixel), blended over the destination with the constant alpha and, with
    /// <c>AC_SRC_ALPHA</c>, the source's own premultiplied alpha. A window's device context draws nothing; succeeds.
    /// The <c>BLENDFUNCTION</c> arrives by value: BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat from the low byte.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "AlphaBlend")]
    private static int AlphaBlend(IntPtr hdc, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth,
        int sourceHeight, uint blend)
    {
        try
        {
            return Blend(hdc, x, y, width, height, source, sourceX, sourceY, sourceWidth, sourceHeight, (byte)(blend >> 16), (byte)(blend >> 24)) ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static bool Blend(IntPtr hdc, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth,
        int sourceHeight, byte constantAlpha, byte alphaFormat)
    {
        if (!Win32Handles.TryGetDeviceContext(hdc, out _) || !Win32Handles.TryGetDeviceContext(source, out _)
            || width < 0 || height < 0 || sourceWidth < 0 || sourceHeight < 0)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return false;
        }

        if (GdiObjects.SelectedBitmapOf(hdc) is not { } target || GdiObjects.SelectedBitmapOf(source) is not { } from)
        {
            return true;
        }

        // As GDI: a source rectangle outside the source bitmap fails.
        if (sourceX < 0 || sourceY < 0 || sourceX + sourceWidth > from.Width || sourceY + sourceHeight > from.Height)
        {
            SetLastError(ERROR_INVALID_PARAMETER);
            return false;
        }

        bool sourceAlpha = (alphaFormat & AC_SRC_ALPHA) != 0 && from.BitCount == 32;
        for (int row = 0; row < height; row++)
        {
            int ty = y + row;
            if (ty < 0 || ty >= target.Height)
            {
                continue;
            }

            int sy = sourceY + (int)((long)row * sourceHeight / height);
            for (int column = 0; column < width; column++)
            {
                int tx = x + column;
                if (tx < 0 || tx >= target.Width)
                {
                    continue;
                }

                int sx = sourceX + (int)((long)column * sourceWidth / width);
                uint s = from.GetPixel(sx, sy), d = target.GetPixel(tx, ty);

                // The source's channels scaled by the constant alpha; what is left of the destination is 255 minus the
                // source's (scaled) alpha, or minus the constant alpha when the source has none.
                uint sa = Scale(sourceAlpha ? s >> 24 : 255, constantAlpha);
                uint keep = 255 - sa;
                uint a = (sourceAlpha ? sa : Scale(s >> 24, constantAlpha)) + Scale(d >> 24, keep);
                uint r = Scale((s >> 16) & 0xFF, constantAlpha) + Scale((d >> 16) & 0xFF, keep);
                uint g = Scale((s >> 8) & 0xFF, constantAlpha) + Scale((d >> 8) & 0xFF, keep);
                uint b = Scale(s & 0xFF, constantAlpha) + Scale(d & 0xFF, keep);
                target.SetPixel(tx, ty, (Math.Min(a, 255) << 24) | (Math.Min(r, 255) << 16) | (Math.Min(g, 255) << 8) | Math.Min(b, 255));
            }
        }

        return true;
    }

    private static uint Scale(uint value, uint alpha) => ((value * alpha) + 127) / 255;

    private const uint CLR_INVALID = 0xFFFFFFFF;

    /// <summary>
    /// <c>GetPixel</c>: the pixel of a memory device context's bitmap as a <c>COLORREF</c> (0x00BBGGRR);
    /// <c>CLR_INVALID</c> outside it and for a window's or the screen's device context (the screen cannot be read).
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "GetPixel")]
    private static uint GetPixel(IntPtr hdc, int x, int y)
    {
        if (GdiObjects.SelectedBitmapOf(hdc) is not { } bitmap || x < 0 || y < 0 || x >= bitmap.Width || y >= bitmap.Height)
        {
            return CLR_INVALID;
        }

        uint c = bitmap.GetPixel(x, y);
        return ((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF);
    }
}
