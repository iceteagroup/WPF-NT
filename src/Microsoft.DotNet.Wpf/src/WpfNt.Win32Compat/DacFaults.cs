// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace WpfNt.Win32Compat;

/// <summary>
/// Turns faults in the runtime's data access library (<c>libmscordaccore</c>, the DAC) into failed calls once an
/// application loads ClrMD, docs/COMPATIBILITY.md "In-process ClrMD". Windows applications inspect running .NET
/// processes with ClrMD without stopping them (LINQPad tracks its running queries so: <c>DataTarget.AttachToProcess(pid,
/// suspend: false)</c>, then the stacks of their threads, again and again). The DAC then reads memory that changes
/// while it is read, follows a pointer that is no longer what it was, and dereferences null. On Windows each DAC entry
/// point catches that access violation and returns a failure; on Linux the same code is a SIGSEGV in native code,
/// which ends the inspecting process. The native library (<c>native/dacfault.c</c>) puts a SIGSEGV handler in front
/// of the runtime's that rewrites such a fault into the C++ exception the DAC's entry points catch
/// (<c>std::bad_alloc</c>: they return <c>E_OUTOFMEMORY</c>); every other fault reaches the runtime's handler
/// unchanged. This class resolves what the freestanding native code needs from libc, libgcc and libstdc++.
/// <c>WPFNT_WIN32COMPAT_DAC_FAULTS=0</c> turns it off. Linux x64 and arm64.
/// </summary>
internal static unsafe class DacFaults
{
    /// <summary>
    /// The <see cref="AppContext"/> data that says what the layer does with faults in the DAC, for diagnostics and for
    /// tests that do not reference this assembly (tests/WPF-NT/Apps/ClrMdProbe).
    /// </summary>
    internal const string StatusData = "WpfNt.Win32Compat.DacFaults";

    /// <summary>The <see cref="AppContext"/> data with a <c>Func&lt;long&gt;</c> that counts the faults turned into failed calls.</summary>
    internal const string RecoveredData = "WpfNt.Win32Compat.DacFaults.Recovered";

    private static int s_installed;
    private static delegate* unmanaged<int, nint> s_count;

    /// <summary>The layout of <c>struct dacfault_imports</c> in native/dacfault.c.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Imports
    {
        public IntPtr SigAction;
        public IntPtr DlAddr;
        public IntPtr UnwindBacktrace;
        public IntPtr UnwindGetIP;
        public IntPtr UnwindGetCFA;
        public IntPtr UnwindGetGR;
        public IntPtr UnwindGetLanguageSpecificData;
        public IntPtr UnwindGetRegionStart;
        public IntPtr CxaAllocateException;
        public IntPtr CxaThrow;
        public IntPtr BadAllocTypeInfo;
        public IntPtr BadAllocVTable;
        public IntPtr BadAllocDestructor;
        public IntPtr LibcFunction;
    }

    /// <summary>What the layer does with faults in the DAC ("turned into failed calls", or why not).</summary>
    internal static string? Status { get; private set; }

    /// <summary>Faults turned into failed calls so far.</summary>
    internal static long Recovered => s_count is null ? 0 : s_count(0);

    /// <summary>Faults in the DAC the handler could not turn into a failed call (the process ended with them).</summary>
    internal static long NotRecovered => s_count is null ? 0 : s_count(1);

    /// <summary>Installs the handler (once); returns whether faults in the DAC are handled.</summary>
    internal static bool Install()
    {
        if (System.Threading.Interlocked.Exchange(ref s_installed, 1) == 1)
        {
            return s_count is not null;
        }

        string? reason = TryInstall();
        SetStatus(reason is null ? "turned into failed calls" : $"not handled: {reason}");
        Trace.Write($"faults in the DAC are {Status}");
        return reason is null;
    }

    private static string? TryInstall()
    {
        if (Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_DAC_FAULTS") == "0")
        {
            return "WPFNT_WIN32COMPAT_DAC_FAULTS=0";
        }

        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
        {
            return "only on Linux x64 and arm64";
        }

        try
        {
            if (NativeLayer.Handle == IntPtr.Zero
                || !NativeLibrary.TryGetExport(NativeLayer.Handle, "wpfnt_dacfault_install", out IntPtr install)
                || !NativeLibrary.TryGetExport(NativeLayer.Handle, "wpfnt_dacfault_count", out IntPtr count))
            {
                return "libwpfnt_win32compat has no wpfnt_dacfault_install";
            }

            var imports = new Imports
            {
                SigAction = Find("sigaction"),
                DlAddr = Find("dladdr"),
                UnwindBacktrace = Find("_Unwind_Backtrace"),
                UnwindGetIP = Find("_Unwind_GetIP"),
                UnwindGetCFA = Find("_Unwind_GetCFA"),
                UnwindGetGR = Find("_Unwind_GetGR"),
                UnwindGetLanguageSpecificData = Find("_Unwind_GetLanguageSpecificData"),
                UnwindGetRegionStart = Find("_Unwind_GetRegionStart"),
                CxaAllocateException = Find("__cxa_allocate_exception"),
                CxaThrow = Find("__cxa_throw"),
                BadAllocTypeInfo = Find("_ZTISt9bad_alloc"),
                BadAllocVTable = Find("_ZTVSt9bad_alloc"),
                BadAllocDestructor = Find("_ZNSt9bad_allocD1Ev"),
                LibcFunction = Find("memcpy"),
            };
            foreach (IntPtr import in new ReadOnlySpan<IntPtr>(&imports, sizeof(Imports) / sizeof(IntPtr)))
            {
                if (import == IntPtr.Zero)
                {
                    return "libc, libgcc_s or libstdc++ lack a function the handler needs";
                }
            }

            int result = ((delegate* unmanaged<Imports*, int>)install)(&imports);
            if (result != 0)
            {
                return result == 2 ? "sigaction failed" : $"wpfnt_dacfault_install returned {result}";
            }

            s_count = (delegate* unmanaged<int, nint>)count;
            AppContext.SetData(RecoveredData, (Func<long>)(() => Recovered));
            if (Trace.Enabled)
            {
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Trace.Write($"{Recovered} faults in the DAC were turned into failed calls");
            }

            return null;
        }
        catch (Exception e)
        {
            return $"{e.GetType().Name}: {e.Message}";
        }
    }

    private static void SetStatus(string status)
    {
        Status = status;
        AppContext.SetData(StatusData, status);
    }

    /// <summary>
    /// A function or object of the process's C, C++ and unwinding libraries: those the runtime itself is linked to
    /// (the main program's scope), then by name.
    /// </summary>
    private static IntPtr Find(string symbol)
    {
        if (NativeLibrary.TryGetExport(NativeLibrary.GetMainProgramHandle(), symbol, out IntPtr address))
        {
            return address;
        }

        foreach (string library in (ReadOnlySpan<string>)["libstdc++.so.6", "libgcc_s.so.1", "libc.so.6", "libdl.so.2", "libc.so"])
        {
            if (NativeLibrary.TryLoad(library, out IntPtr handle) && NativeLibrary.TryGetExport(handle, symbol, out address))
            {
                return address;
            }
        }

        return IntPtr.Zero;
    }
}
