// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace WpfNt.Platform.Desktop;

/// <summary>
/// Whether the computer runs on external (AC) power, read from the operating system for
/// <see cref="ISystemSettings.IsOnExternalPower"/> (WPF's <c>SystemParameters.PowerLineStatus</c>, which Windows reads
/// with <c>GetSystemPowerStatus</c>): on Linux the power supplies of <c>/sys/class/power_supply</c>, on macOS IOKit's
/// providing power source (<c>IOPSGetProvidingPowerSourceType</c>). Elsewhere, and whenever the system does not tell,
/// null.
/// </summary>
internal static class PowerSupply
{
    /// <summary>The power supply folder (tests point it elsewhere).</summary>
    internal static string LinuxPowerSupplyRoot { get; set; } = "/sys/class/power_supply";

    /// <summary>Reads the current state: true on external power, false on battery, null when unknown.</summary>
    internal static bool? IsOnExternalPower()
    {
        try
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
            {
                return ReadLinux(LinuxPowerSupplyRoot);
            }

            if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
            {
                return ReadMacOS();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
        }

        return null;
    }

    /// <summary>
    /// Linux: any mains (or USB) supply that is online means external power; batteries that discharge with no supply
    /// online mean battery power. A computer without any power supply entry (a desktop, a container) is on external
    /// power, as Windows reports a desktop.
    /// </summary>
    internal static bool? ReadLinux(string root)
    {
        if (!Directory.Exists(root))
        {
            return true;
        }

        bool sawSupply = false;
        bool sawBattery = false;
        bool batteryDischarging = false;
        foreach (string entry in Directory.EnumerateDirectories(root))
        {
            string? type = ReadValue(entry, "type");
            if (type is null)
            {
                continue;
            }

            if (type.Equals("Battery", StringComparison.OrdinalIgnoreCase))
            {
                // Peripheral batteries (mice, keyboards) have "scope" Device; only the system's batteries count.
                if (string.Equals(ReadValue(entry, "scope"), "Device", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                sawBattery = true;
                batteryDischarging |= string.Equals(ReadValue(entry, "status"), "Discharging", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (type.Equals("Mains", StringComparison.OrdinalIgnoreCase) || type.StartsWith("USB", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(ReadValue(entry, "scope"), "Device", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                sawSupply = true;
                if (ReadValue(entry, "online") == "1")
                {
                    return true;
                }
            }
        }

        if (sawBattery)
        {
            return batteryDischarging || sawSupply ? false : null;
        }

        return sawSupply ? false : true;
    }

    private static string? ReadValue(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(IOKit)]
    private static extern IntPtr IOPSCopyPowerSourcesInfo();

    [DllImport(IOKit)]
    private static extern IntPtr IOPSGetProvidingPowerSourceType(IntPtr snapshot);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);

    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFStringGetCString(IntPtr theString, byte[] buffer, nint bufferSize, uint encoding);

    /// <summary>macOS: "AC Power" or "Battery Power" (or "Off Line", UPS) as IOKit names the providing source.</summary>
    private static bool? ReadMacOS()
    {
        IntPtr snapshot = IOPSCopyPowerSourcesInfo();
        if (snapshot == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            IntPtr type = IOPSGetProvidingPowerSourceType(snapshot); // not owned
            byte[] buffer = new byte[64];
            const uint kCFStringEncodingUTF8 = 0x08000100;
            if (type == IntPtr.Zero || !CFStringGetCString(type, buffer, buffer.Length, kCFStringEncodingUTF8))
            {
                return null;
            }

            string name = System.Text.Encoding.UTF8.GetString(buffer, 0, Math.Max(0, Array.IndexOf(buffer, (byte)0)));
            return name switch
            {
                "AC Power" => true,
                "Battery Power" or "UPS Power" => false,
                _ => null,
            };
        }
        finally
        {
            CFRelease(snapshot);
        }
    }
}
