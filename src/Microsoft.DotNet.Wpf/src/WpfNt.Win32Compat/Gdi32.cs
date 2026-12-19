// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using WpfNt.Platform;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>gdi32's real functions: the device capabilities of WPF NT's pseudo device contexts (screens and DPI); bitmaps in <see cref="GdiObjects"/>.</summary>
internal static unsafe class Gdi32
{
    [UnmanagedCallersOnly(EntryPoint = "GetDeviceCaps")]
    private static int GetDeviceCaps(IntPtr hdc, int index)
    {
        try
        {
            return DeviceCaps(hdc, index);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// <c>GetDeviceCaps</c> of a pseudo device context (<see cref="Win32Handles.CreateDeviceContext"/>): its window's
    /// screen, or the primary screen for the screen's context and any other handle.
    /// </summary>
    internal static int DeviceCaps(IntPtr hdc, int index)
    {
        Win32Handles.TryGetDeviceContext(hdc, out IntPtr hwnd);
        Win32Window? window = Window(hwnd);
        Screen screen = ScreenOf(window);
        int dpi = Dpi(window?.Scale ?? screen.Scale);
        return index switch
        {
            2 => 1, // TECHNOLOGY: DT_RASDISPLAY
            4 => (int)Math.Round(screen.Bounds.Width * 25.4 / dpi), // HORZSIZE (mm)
            6 => (int)Math.Round(screen.Bounds.Height * 25.4 / dpi), // VERTSIZE (mm)
            8 or 118 => screen.Bounds.Width, // HORZRES, DESKTOPHORZRES
            10 or 117 => screen.Bounds.Height, // VERTRES, DESKTOPVERTRES
            12 => 32, // BITSPIXEL
            14 => 1, // PLANES
            24 => -1, // NUMCOLORS: more than 8 bits per pixel
            88 or 90 => dpi, // LOGPIXELSX, LOGPIXELSY
            108 => 24, // COLORRES
            116 => 60, // VREFRESH
            _ => 0,
        };
    }

    /// <summary><c>CreateCompatibleDC</c>: a memory device context (its window's screen), with the stock 1 x 1 bitmap (GdiObjects).</summary>
    [UnmanagedCallersOnly(EntryPoint = "CreateCompatibleDC")]
    private static IntPtr CreateCompatibleDC(IntPtr hdc)
    {
        Win32Handles.TryGetDeviceContext(hdc, out IntPtr hwnd);
        IntPtr memory = Win32Handles.CreateDeviceContext(hwnd);
        GdiObjects.OnMemoryDCCreated(memory);
        return memory;
    }

    [UnmanagedCallersOnly(EntryPoint = "DeleteDC")]
    private static int DeleteDC(IntPtr hdc)
    {
        GdiObjects.OnDCDeleted(hdc);
        return Win32Handles.ReleaseDeviceContext(hdc) ? 1 : 0;
    }
}
