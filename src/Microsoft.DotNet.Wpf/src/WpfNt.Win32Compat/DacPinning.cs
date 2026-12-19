// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WpfNt.Win32Compat;

/// <summary>
/// Keeps the runtime's data access library (<c>libmscordaccore</c>, the DAC) loaded once an application loads ClrMD
/// (<c>Microsoft.Diagnostics.Runtime</c>), docs/COMPATIBILITY.md "In-process ClrMD". Windows applications inspect
/// processes with ClrMD (LINQPad's debugger, when a query runs) and dispose of the data target afterwards, which unloads
/// the DAC. On Windows that is harmless; on Linux the DAC's platform layer leaves thread-local destructors registered,
/// and the next thread that exits jumps into the unmapped library (a segmentation fault some seconds later). The layer
/// loads the DAC of the running runtime once more with <c>RTLD_NODELETE</c>, so a later <c>dlclose</c> does not unmap it.
/// <c>WPFNT_WIN32COMPAT_PIN_DAC=0</c> turns this off. The same moment installs <see cref="DacFaults"/>.
/// </summary>
internal static unsafe class DacPinning
{
    private const string ClrMD = "Microsoft.Diagnostics.Runtime";
    private static int s_pinned;

    internal static void Install()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
        {
            if (e.LoadedAssembly.GetName().Name == ClrMD)
            {
                OnClrMD();
            }
        };

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name == ClrMD)
            {
                OnClrMD();
                break;
            }
        }
    }

    /// <summary>ClrMD is in the process: the DAC stays loaded, and its faults become failed calls (<see cref="DacFaults"/>).</summary>
    private static void OnClrMD()
    {
        if (Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_PIN_DAC") != "0")
        {
            Pin();
        }

        DacFaults.Install();
    }

    /// <summary>The DAC of the running runtime (next to System.Private.CoreLib).</summary>
    internal static string DacPath =>
        Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location) ?? string.Empty,
            OperatingSystem.IsMacOS() ? "libmscordaccore.dylib" : "libmscordaccore.so");

    /// <summary>Loads the DAC with <c>RTLD_NODELETE</c>; returns whether it is pinned.</summary>
    internal static bool Pin()
    {
        if (System.Threading.Interlocked.Exchange(ref s_pinned, 1) == 1)
        {
            return true;
        }

        try
        {
            string dac = DacPath;
            delegate* unmanaged<byte*, int, IntPtr> dlopen = DlOpen();
            if (!File.Exists(dac) || dlopen == null)
            {
                Trace.Write($"the DAC is not pinned: {dac} or dlopen was not found");
                return false;
            }

            // RTLD_NOW | RTLD_NODELETE (glibc: 0x2 | 0x1000; macOS: 0x2 | 0x80).
            int flags = 0x2 | (OperatingSystem.IsMacOS() ? 0x80 : 0x1000);
            byte[] path = System.Text.Encoding.UTF8.GetBytes(dac + "\0");
            IntPtr handle;
            fixed (byte* p = path)
            {
                handle = dlopen(p, flags);
            }

            Trace.Write(handle != IntPtr.Zero ? $"the DAC is pinned ({dac})" : $"the DAC is not pinned: dlopen({dac}) failed");
            return handle != IntPtr.Zero;
        }
        catch (Exception e)
        {
            Trace.Write($"the DAC is not pinned: {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    private static delegate* unmanaged<byte*, int, IntPtr> DlOpen()
    {
        // glibc 2.34 and later have dlopen in libc, older ones in libdl; macOS in libSystem.
        string[] libraries = OperatingSystem.IsMacOS()
            ? ["/usr/lib/libSystem.B.dylib"]
            : ["libc.so.6", "libdl.so.2", "libc.so", "libdl.so"];
        foreach (string library in libraries)
        {
            if (NativeLibrary.TryLoad(library, out IntPtr handle) && NativeLibrary.TryGetExport(handle, "dlopen", out IntPtr dlopen))
            {
                return (delegate* unmanaged<byte*, int, IntPtr>)dlopen;
            }
        }

        return null;
    }
}
