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

/// <summary>The real functions of shcore, dwmapi, imm32, shell32 and ntdll.</summary>
internal static unsafe partial class Shell
{
    // ---- shcore -------------------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "GetDpiForMonitor")]
    private static int GetDpiForMonitor(IntPtr monitor, int type, uint* dpiX, uint* dpiY)
    {
        try
        {
            return DpiForMonitor(monitor, dpiX, dpiY);
        }
        catch (Exception e)
        {
            Failed(e);
            return E_INVALIDARG;
        }
    }

    /// <summary><c>GetDpiForMonitor</c>: 96 times the screen's scale for every type (effective, angular, raw).</summary>
    internal static int DpiForMonitor(IntPtr monitor, uint* dpiX, uint* dpiY)
    {
        IReadOnlyList<Screen> screens = Screens;
        int index = Win32Handles.ScreenIndexFromMonitor(monitor, screens);
        if (index < 0 || dpiX is null || dpiY is null)
        {
            return E_INVALIDARG;
        }

        *dpiX = *dpiY = (uint)Dpi(screens[index].Scale);
        return S_OK;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetScaleFactorForMonitor")]
    private static int GetScaleFactorForMonitor(IntPtr monitor, int* scale)
    {
        try
        {
            IReadOnlyList<Screen> screens = Screens;
            int index = Win32Handles.ScreenIndexFromMonitor(monitor, screens);
            if (index < 0 || scale is null)
            {
                return E_INVALIDARG;
            }

            *scale = (int)Math.Round(screens[index].Scale * 100);
            return S_OK;
        }
        catch (Exception e)
        {
            Failed(e);
            return E_INVALIDARG;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetProcessDpiAwareness")]
    private static int GetProcessDpiAwareness(IntPtr process, int* awareness)
    {
        if (awareness is null)
        {
            return E_INVALIDARG;
        }

        *awareness = 2; // PROCESS_PER_MONITOR_DPI_AWARE
        return S_OK;
    }

    // ---- dwmapi -------------------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "DwmIsCompositionEnabled")]
    private static int DwmIsCompositionEnabled(int* enabled)
    {
        if (enabled is null)
        {
            return E_INVALIDARG;
        }

        *enabled = 1;
        return S_OK;
    }

    [UnmanagedCallersOnly(EntryPoint = "DwmGetWindowAttribute")]
    private static int DwmGetWindowAttribute(IntPtr hwnd, uint attribute, void* value, uint size)
    {
        try
        {
            if (Window(hwnd) is not { } window)
            {
                return E_HANDLE;
            }

            switch (attribute)
            {
                case 9 when size >= 16 && value is not null: // DWMWA_EXTENDED_FRAME_BOUNDS
                    *(RECT*)value = new RECT(window.FrameBounds);
                    return S_OK;
                case 14 when size >= 4 && value is not null: // DWMWA_CLOAKED
                    *(int*)value = 0;
                    return S_OK;
                default:
                    return E_INVALIDARG;
            }
        }
        catch (Exception e)
        {
            Failed(e);
            return E_INVALIDARG;
        }
    }

    // ---- shell32 ------------------------------------------------------------------------------------------------

    [UnmanagedCallersOnly(EntryPoint = "IsUserAnAdmin")]
    private static int IsUserAnAdmin()
    {
        try
        {
            return IsRoot() ? 1 : 0;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary>
    /// Whether the process runs as root (effective user id 0): Unix's administrator. <c>WPFNT_WIN32COMPAT_ADMIN=0</c> or
    /// <c>1</c> overrides it (containers often run as root; applications warn or behave differently as administrator).
    /// </summary>
    internal static bool IsRoot() => Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_ADMIN") switch
    {
        "0" => false,
        "1" => true,
        _ => !OperatingSystem.IsWindows() && geteuid() == 0,
    };

    [LibraryImport("libc")]
    private static partial uint geteuid();

    // ---- ntdll --------------------------------------------------------------------------------------------------

    /// <summary>The Windows version the layer reports: Windows 10 22H2 (docs/COMPATIBILITY.md says why).</summary>
    internal const int MajorVersion = 10, MinorVersion = 0, BuildNumber = 19045;

    [UnmanagedCallersOnly(EntryPoint = "RtlGetVersion")]
    private static int RtlGetVersion(byte* info)
    {
        if (info is null)
        {
            return unchecked((int)0xC000000D); // STATUS_INVALID_PARAMETER
        }

        // OSVERSIONINFOW (276 bytes) or OSVERSIONINFOEXW (284 bytes); nothing is written past the size the caller states.
        // Callers declare other layouts too: ControlzEx's RTL_OSVERSIONINFOEX marshals szCSDVersion as 128 ANSI
        // characters (152 bytes), and clearing 276 bytes there overwrote the caller's stack (MahApps.Metro windows crashed).
        uint size = *(uint*)info;
        if (size < 20)
        {
            return unchecked((int)0xC000000D); // STATUS_INVALID_PARAMETER: not even the version numbers fit
        }

        new Span<byte>(info + 4, (int)Math.Min(size, 284u) - 4).Clear();
        ((uint*)info)[1] = MajorVersion;
        ((uint*)info)[2] = MinorVersion;
        ((uint*)info)[3] = BuildNumber;
        ((uint*)info)[4] = 2; // VER_PLATFORM_WIN32_NT
        if (size >= 284)
        {
            info[282] = 1; // wProductType: VER_NT_WORKSTATION
            *(ushort*)(info + 280) = 0x100; // wSuiteMask: VER_SUITE_SINGLEUSERTS
        }

        return 0; // STATUS_SUCCESS
    }
}
