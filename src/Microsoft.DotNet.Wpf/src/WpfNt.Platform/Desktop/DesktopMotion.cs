// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace WpfNt.Platform.Desktop;

/// <summary>
/// The user's reduced-motion setting read from the operating system, for backends that do not get it from their
/// toolkit (SDL3 has no API for it): Windows' client-area animations (<c>SPI_GETCLIENTAREAANIMATION</c>), macOS's
/// "Reduce motion" (<c>NSWorkspace.accessibilityDisplayShouldReduceMotion</c>), and on Linux GNOME's animations switch:
/// XSETTINGS <c>Gtk/EnableAnimations</c> where an X display has a settings manager (also XWayland under GNOME), else
/// <c>gsettings get org.gnome.desktop.interface enable-animations</c>. Read once, then again at most every few seconds
/// in the background (a change applies to animations started afterwards).
/// </summary>
internal static class DesktopMotion
{
    private static readonly TimeSpan s_refresh = TimeSpan.FromSeconds(5);
    private static int s_state = -1;
    private static long s_readAt;
    private static int s_refreshing;

    /// <summary>The sources of the setting (tests replace them).</summary>
    internal static Func<bool?> Windows { get; set; } = ReadWindows;

    internal static Func<bool?> MacOS { get; set; } = ReadMacOS;

    internal static Func<IReadOnlyDictionary<string, object>?> XSettingsSource { get; set; } = () => XSettings.Read();

    internal static Func<string?> GSettingsSource { get; set; } = ReadGSettings;

    /// <summary>Gets whether the user asked for reduced motion (false when the system does not tell).</summary>
    internal static bool ReduceMotion
    {
        get
        {
            long now = Stopwatch.GetTimestamp();
            int state = Volatile.Read(ref s_state);
            if (state < 0)
            {
                Update();
                return Volatile.Read(ref s_state) == 1;
            }

            if (Stopwatch.GetElapsedTime(Interlocked.Read(ref s_readAt), now) > s_refresh && Interlocked.Exchange(ref s_refreshing, 1) == 0)
            {
                Task.Run(() =>
                {
                    try
                    {
                        Update();
                    }
                    finally
                    {
                        Volatile.Write(ref s_refreshing, 0);
                    }
                });
            }

            return state == 1;
        }
    }

    /// <summary>Reads the setting now (and caches it).</summary>
    internal static void Update()
    {
        bool reduce = Resolve(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD());
        Volatile.Write(ref s_state, reduce ? 1 : 0);
        Interlocked.Exchange(ref s_readAt, Stopwatch.GetTimestamp());
    }

    /// <summary>Forgets the cached setting (tests).</summary>
    internal static void Reset() => Volatile.Write(ref s_state, -1);

    /// <summary>The setting on an operating system, from its sources (null: the source does not tell).</summary>
    internal static bool Resolve(bool windows, bool macOS, bool unix)
    {
        try
        {
            if (windows)
            {
                return Windows() ?? false;
            }

            if (macOS)
            {
                return MacOS() ?? false;
            }

            if (unix)
            {
                return FromXSettings(XSettingsSource()) ?? FromGSettings(GSettingsSource()) ?? false;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception or System.IO.IOException)
        {
        }

        return false;
    }

    /// <summary>Reduced motion from XSETTINGS: <c>Gtk/EnableAnimations</c> 0; null when the manager does not publish it.</summary>
    internal static bool? FromXSettings(IReadOnlyDictionary<string, object>? values) =>
        values is not null && values.TryGetValue("Gtk/EnableAnimations", out object? value) && value is int enabled ? enabled == 0 : null;

    /// <summary>Reduced motion from <c>gsettings get org.gnome.desktop.interface enable-animations</c>'s output; null when it is not a boolean.</summary>
    internal static bool? FromGSettings(string? output) => output?.Trim() switch
    {
        "false" => true,
        "true" => false,
        _ => null,
    };

    private static string? ReadGSettings()
    {
        var start = new ProcessStartInfo("gsettings")
        {
            ArgumentList = { "get", "org.gnome.desktop.interface", "enable-animations" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        try
        {
            using Process? process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            Task<string> output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(2000))
            {
                process.Kill();
                return null;
            }

            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No gsettings (not GNOME).
            return null;
        }
    }

    private static unsafe bool? ReadWindows()
    {
        if (!NativeLibrary.TryLoad("user32.dll", out IntPtr user32))
        {
            return null;
        }

        var spi = (delegate* unmanaged[Stdcall]<uint, uint, void*, uint, int>)NativeLibrary.GetExport(user32, "SystemParametersInfoW");
        int enabled = 1;
        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        return spi(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0) != 0 ? enabled == 0 : null;
    }

    private static unsafe bool? ReadMacOS()
    {
        if (!NativeLibrary.TryLoad("/usr/lib/libobjc.A.dylib", out IntPtr objc))
        {
            return null;
        }

        var getClass = (delegate* unmanaged<byte*, IntPtr>)NativeLibrary.GetExport(objc, "objc_getClass");
        var selector = (delegate* unmanaged<byte*, IntPtr>)NativeLibrary.GetExport(objc, "sel_registerName");
        IntPtr send = NativeLibrary.GetExport(objc, "objc_msgSend");
        IntPtr workspaceClass, shared, should;
        fixed (byte* name = "NSWorkspace\0"u8)
        {
            workspaceClass = getClass(name);
        }

        fixed (byte* name = "sharedWorkspace\0"u8)
        {
            shared = selector(name);
        }

        fixed (byte* name = "accessibilityDisplayShouldReduceMotion\0"u8)
        {
            should = selector(name);
        }

        if (workspaceClass == IntPtr.Zero)
        {
            // AppKit not loaded.
            return null;
        }

        IntPtr workspace = ((delegate* unmanaged<IntPtr, IntPtr, IntPtr>)send)(workspaceClass, shared);
        return workspace == IntPtr.Zero ? null : ((delegate* unmanaged<IntPtr, IntPtr, byte>)send)(workspace, should) != 0;
    }
}
