// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using WpfNt.Platform.Interop;
using static WpfNt.Win32Compat.Interop;

namespace WpfNt.Win32Compat;

/// <summary>
/// kernel32's real functions: process and thread ids, the performance counter, the power status, and the module
/// functions applications use to probe for optional Win32 features (<c>GetModuleHandle</c>/<c>LoadLibrary</c> +
/// <c>GetProcAddress</c>): a layer DLL is a pseudo module whose procedures are the layer's exports; everything else is
/// not found, so the application takes its fallback.
/// </summary>
internal static unsafe class Kernel32
{
    /// <summary>The pseudo handle of the main module (<c>GetModuleHandle(NULL)</c>, <c>hInstance</c>).</summary>
    internal static readonly IntPtr MainModule = (IntPtr)0x00400000;

    private const long ModuleBase = 0x7FFA0000;

    /// <summary>The pseudo module handle of a layer DLL (by name), or zero when the layer does not provide it.</summary>
    internal static IntPtr ModuleOf(string? name)
    {
        int index = Win32Compat.LibraryIndex(name);
        return index < 0 ? IntPtr.Zero : (IntPtr)(ModuleBase + ((long)index << 16));
    }

    /// <summary>The layer DLL of a pseudo module handle, or null.</summary>
    internal static string? LibraryOf(IntPtr module)
    {
        long offset = (long)module - ModuleBase;
        if (offset < 0 || (offset & 0xFFFF) != 0)
        {
            return null;
        }

        long index = offset >> 16;
        return index < Win32Compat.Libraries.Length ? Win32Compat.Libraries[index] : null;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetCurrentProcessId")]
    private static uint GetCurrentProcessId() => (uint)Environment.ProcessId;

    [UnmanagedCallersOnly(EntryPoint = "GetCurrentThreadId")]
    private static uint GetCurrentThreadId() => (uint)Win32Thread.CurrentThreadId;

    [UnmanagedCallersOnly(EntryPoint = "QueryPerformanceCounter")]
    private static int QueryPerformanceCounter(long* counter)
    {
        if (counter is null)
        {
            return 0;
        }

        *counter = Stopwatch.GetTimestamp();
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "QueryPerformanceFrequency")]
    private static int QueryPerformanceFrequency(long* frequency)
    {
        if (frequency is null)
        {
            return 0;
        }

        *frequency = Stopwatch.Frequency;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "GetTickCount")]
    private static uint GetTickCount() => (uint)Environment.TickCount;

    [UnmanagedCallersOnly(EntryPoint = "GetTickCount64")]
    private static ulong GetTickCount64() => (ulong)Environment.TickCount64;

    [UnmanagedCallersOnly(EntryPoint = "GetModuleHandleW")]
    private static IntPtr GetModuleHandleW(char* name)
    {
        try
        {
            return ModuleHandle(name is null, Utf16(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetModuleHandleA")]
    private static IntPtr GetModuleHandleA(byte* name)
    {
        try
        {
            return ModuleHandle(name is null, Utf8(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetModuleHandleAuto")]
    private static IntPtr GetModuleHandleAuto(byte* name)
    {
        try
        {
            return ModuleHandle(name is null, AutoString(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadLibraryAuto")]
    private static IntPtr LoadLibraryAuto(byte* name)
    {
        try
        {
            return ModuleHandle(false, AutoString(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadLibraryExAuto")]
    private static IntPtr LoadLibraryExAuto(byte* name, IntPtr file, uint flags)
    {
        try
        {
            return ModuleHandle(false, AutoString(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetModuleHandleExW")]
    private static int GetModuleHandleExW(uint flags, char* name, IntPtr* module)
    {
        try
        {
            const uint GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS = 0x4;
            IntPtr result = (flags & GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS) != 0 ? MainModule : ModuleHandle(name is null, Utf16(name));
            if (module is not null)
            {
                *module = result;
            }

            return result == IntPtr.Zero ? 0 : 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static IntPtr ModuleHandle(bool main, string? name)
    {
        if (main)
        {
            return MainModule;
        }

        IntPtr module = ModuleOf(name);
        if (module == IntPtr.Zero)
        {
            SetLastError(ERROR_MOD_NOT_FOUND);
        }

        return module;
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadLibraryW")]
    private static IntPtr LoadLibraryW(char* name)
    {
        try
        {
            return ModuleHandle(false, Utf16(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadLibraryA")]
    private static IntPtr LoadLibraryA(byte* name)
    {
        try
        {
            return ModuleHandle(false, Utf8(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadLibraryExW")]
    private static IntPtr LoadLibraryExW(char* name, IntPtr file, uint flags)
    {
        try
        {
            return ModuleHandle(false, Utf16(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "LoadLibraryExA")]
    private static IntPtr LoadLibraryExA(byte* name, IntPtr file, uint flags)
    {
        try
        {
            return ModuleHandle(false, Utf8(name));
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetProcAddress")]
    private static IntPtr GetProcAddress(IntPtr module, byte* procName)
    {
        try
        {
            // A name pointer below 64 K is an ordinal (MAKEINTRESOURCE).
            string? name = (nuint)procName < 0x10000 ? "#" + ((nuint)procName).ToString(CultureInfo.InvariantCulture) : Utf8(procName);
            return ProcAddress(module, name);
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    internal static IntPtr ProcAddress(IntPtr module, string? name)
    {
        int index = LibraryOf(module) is { } dll && name is not null ? NativeLayer.Find(dll, name) : -1;
        if (index < 0)
        {
            SetLastError(ERROR_PROC_NOT_FOUND);
            return IntPtr.Zero;
        }

        return NativeLayer.Address(index);
    }

    [UnmanagedCallersOnly(EntryPoint = "GetModuleFileNameW")]
    private static uint GetModuleFileNameW(IntPtr module, char* buffer, uint capacity)
    {
        try
        {
            return module == IntPtr.Zero || module == MainModule ? (uint)CopyUtf16(ProcessFile, buffer, (int)capacity) : 0;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "GetModuleFileNameA")]
    private static uint GetModuleFileNameA(IntPtr module, byte* buffer, uint capacity)
    {
        try
        {
            return module == IntPtr.Zero || module == MainModule ? (uint)CopyUtf8(ProcessFile, buffer, (int)capacity) : 0;
        }
        catch (Exception e)
        {
            return (uint)Failed(e);
        }
    }

    // The executable of the process (the dotnet host, or the application's own host).
    private static string ProcessFile => Environment.ProcessPath ?? string.Empty;

    [UnmanagedCallersOnly(EntryPoint = "GetSystemPowerStatus")]
    private static int GetSystemPowerStatus(byte* status)
    {
        try
        {
            if (status is null)
            {
                return 0;
            }

            PowerStatus power = ReadPowerStatus();
            status[0] = power.AcLine;
            status[1] = power.BatteryFlag;
            status[2] = power.BatteryPercent;
            status[3] = 0; // SystemStatusFlag: battery saver off
            ((uint*)status)[1] = uint.MaxValue; // BatteryLifeTime: unknown
            ((uint*)status)[2] = uint.MaxValue; // BatteryFullLifeTime: unknown
            return 1;
        }
        catch (Exception e)
        {
            return Failed(e);
        }
    }

    /// <summary><c>SYSTEM_POWER_STATUS</c>'s first three fields.</summary>
    internal readonly record struct PowerStatus(byte AcLine, byte BatteryFlag, byte BatteryPercent);

    /// <summary>The power status: Linux from <c>/sys/class/power_supply</c>; on AC power elsewhere and without batteries.</summary>
    internal static PowerStatus ReadPowerStatus(string root = "/sys/class/power_supply")
    {
        const byte NoBattery = 128, Charging = 8, High = 1, Low = 2, Critical = 4, Unknown = 255;
        if (!OperatingSystem.IsLinux() || !Directory.Exists(root))
        {
            return new PowerStatus(1, NoBattery, Unknown);
        }

        bool? online = null;
        int capacity = -1;
        bool charging = false;
        foreach (string supply in Directory.GetDirectories(root))
        {
            string type = ReadText(Path.Combine(supply, "type"));
            if (type == "Mains")
            {
                online = (online ?? false) || ReadText(Path.Combine(supply, "online")) == "1";
            }
            else if (type == "Battery" && int.TryParse(ReadText(Path.Combine(supply, "capacity")), NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent))
            {
                capacity = capacity < 0 ? percent : Math.Min(capacity, percent);
                charging |= ReadText(Path.Combine(supply, "status")) == "Charging";
            }
        }

        if (capacity < 0)
        {
            return new PowerStatus(online is false ? (byte)0 : (byte)1, NoBattery, Unknown);
        }

        byte flag = capacity > 66 ? High : capacity < 5 ? (byte)(Low | Critical) : capacity < 33 ? Low : (byte)0;
        if (charging)
        {
            flag |= Charging;
        }

        return new PowerStatus(online is null ? Unknown : online.Value ? (byte)1 : (byte)0, flag, (byte)Math.Clamp(capacity, 0, 100));
    }

    private static string ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
