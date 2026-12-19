// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Sdl;

/// <summary>
/// Windows: SDL's windows are subclassed so that <c>WM_GETOBJECT</c> is answered with WPF's UI Automation provider of
/// the window's content (<see cref="PlatformAccessibility.Win32GetObject"/>, set by <c>WpfNt.Accessibility</c>), as
/// upstream's <c>HwndTarget</c> answers it: Narrator, Inspect and other UI Automation clients see the WPF tree.
/// </summary>
internal static unsafe partial class Win32Accessibility
{
    private const int GwlpWndProc = -4;
    private const uint WmGetObject = 0x003D;
    private const uint WmNcDestroy = 0x0082;

    private static readonly Dictionary<IntPtr, (IntPtr Previous, IPlatformWindowClient Client)> s_windows = new();

    /// <summary>Subclasses a window (UI thread).</summary>
    internal static void Attach(IntPtr hwnd, IPlatformWindowClient client)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero || s_windows.ContainsKey(hwnd))
        {
            return;
        }

        IntPtr procedure = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&WindowProcedure;
        IntPtr previous = SetWindowLongPtr(hwnd, GwlpWndProc, procedure);
        if (previous != IntPtr.Zero)
        {
            s_windows[hwnd] = (previous, client);
        }
    }

    /// <summary>Restores a window's procedure before it is destroyed (UI thread).</summary>
    internal static void Detach(IntPtr hwnd)
    {
        if (s_windows.Remove(hwnd, out (IntPtr Previous, IPlatformWindowClient Client) entry))
        {
            SetWindowLongPtr(hwnd, GwlpWndProc, entry.Previous);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static IntPtr WindowProcedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (!s_windows.TryGetValue(hwnd, out (IntPtr Previous, IPlatformWindowClient Client) entry))
        {
            return DefWindowProc(hwnd, message, wParam, lParam);
        }

        if (message == WmGetObject && PlatformAccessibility.Win32GetObject is { } getObject)
        {
            try
            {
                IntPtr result = getObject(entry.Client, hwnd, wParam, lParam);
                if (result != IntPtr.Zero)
                {
                    return result;
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("WPF NT: WM_GETOBJECT failed: " + e.Message);
            }
        }
        else if (message == WmNcDestroy)
        {
            s_windows.Remove(hwnd);
            SetWindowLongPtr(hwnd, GwlpWndProc, entry.Previous);
        }

        return CallWindowProc(entry.Previous, hwnd, message, wParam, lParam);
    }

    private static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, index, value) : SetWindowLong32(hwnd, index, value);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial IntPtr SetWindowLong32(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static partial IntPtr CallWindowProc(IntPtr previous, IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static partial IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
