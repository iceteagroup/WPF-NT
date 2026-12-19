// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace WpfNt.Win32Compat;

/// <summary>
/// Starts Windows .NET executables (docs/COMPATIBILITY.md, "Windows .NET executables"): a framework-dependent .NET
/// application built for Windows comes with an apphost, <c>Name.exe</c>, a Windows program next to <c>Name.dll</c> and
/// <c>Name.runtimeconfig.json</c> that starts the runtime. Applications start such helpers with
/// <c>Process.Start("Name.exe")</c> (LINQPad its query processes), which on Linux and macOS fails with "Exec format
/// error". The layer runs <c>dotnet exec Name.dll</c> instead, with the same arguments, environment, working directory
/// and redirected streams, from the same .NET installation as the application (so the child gets the desktop runtime
/// too).
/// <para>
/// How, without changing the application: <c>System.Diagnostics.Process</c> starts every process through
/// <c>SystemNative_ForkAndExecProcess</c> of the runtime's <c>libSystem.Native</c>. The layer sets the Process
/// assembly's <see cref="NativeLibrary.SetDllImportResolver"/> (no application sets one on a framework assembly) to
/// resolve <c>libSystem.Native</c> to <c>libwpfnt_win32compat</c>, which exports every name of
/// <c>SystemNative.txt</c> as a jump to the real function, except <c>SystemNative_ForkAndExecProcess</c>, which jumps to
/// <see cref="ForkAndExecProcess"/>: it replaces the file name and the arguments of a Windows .NET executable and calls
/// the real function. Only the first two arguments (the file name and the argument vector, the same in .NET 8 to 11)
/// are read; every other argument is passed on as the register or stack slot it arrived in, so the function's other
/// parameters may differ between .NET versions (.NET 11 has 18 where .NET 10 has 16). The decision is made at the
/// Process assembly's first native call: when the running .NET's Process assembly imports a function the library does
/// not forward, or <c>SystemNative_ForkAndExecProcess</c> does not start with a file name and an argument vector, the
/// layer leaves its imports alone and says why on stderr (<see cref="Status"/>).
/// </para>
/// </summary>
internal static unsafe class ProcessLaunch
{
    /// <summary>The environment variable that turns this off (<c>0</c>).</summary>
    internal const string EnableVariable = "WPFNT_WIN32COMPAT_APPHOST";

    /// <summary>
    /// The <see cref="AppContext"/> data name under which the layer publishes <see cref="Status"/>, for applications and
    /// tests that do not reference this assembly (tests/WPF-NT/Apps/ProcessLaunchProbe).
    /// </summary>
    internal const string StatusData = "WpfNt.Win32Compat.WindowsExecutables";

    /// <summary>
    /// The arguments <see cref="ForkAndExecProcess"/> passes on: the six (x64) or eight (arm64) in registers and the
    /// stack slots after them. The real function reads as many as it has.
    /// </summary>
    internal const int MaxArguments = 24;

    private const string SystemNative = "libSystem.Native";
    private const string ForkAndExecName = "SystemNative_ForkAndExecProcess";

    private static readonly object s_lock = new();
    private static int s_state; // 0: not decided, 1: forwarding, -1: not forwarding
    private static string? s_host;

    private static string? s_status;

    private static delegate* unmanaged<byte*, byte**, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, int> s_forkAndExec;

    /// <summary>
    /// What the layer does with Windows .NET executables in this process, or null before the Process assembly's first
    /// native call: "started with &lt;dotnet host&gt;", or "not started with dotnet: &lt;why&gt;".
    /// </summary>
    internal static string? Status => s_status;

    /// <summary>Gets whether the Process assembly's imports go through the layer (after its first native call).</summary>
    internal static bool IsForwarding => s_state == 1;

    /// <summary>Sets the Process assembly's import resolver. Called by <see cref="Win32Compat.Install"/>.</summary>
    internal static void Install()
    {
        if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable(EnableVariable) == "0")
        {
            return;
        }

        try
        {
            NativeLibrary.SetDllImportResolver(typeof(System.Diagnostics.Process).Assembly, Resolve);
            Trace.Write("Windows .NET executables: Process imports libSystem.Native through the layer");
        }
        catch (InvalidOperationException e)
        {
            // A resolver is set already (another startup hook).
            Decline($"System.Diagnostics.Process has an import resolver already ({e.Message})");
        }
    }

    /// <summary>
    /// The layer leaves the Process assembly alone: says why in one line on stderr (always: the application's
    /// <c>Process.Start</c> of a Windows .NET executable will fail with "Exec format error", and this is the reason) and
    /// in <see cref="Status"/>.
    /// </summary>
    private static bool Decline(string reason)
    {
        SetStatus($"not started with dotnet: {reason}");
        Trace.Warn($"Windows .NET executables are {s_status} (.NET {Environment.Version}; docs/COMPATIBILITY.md, \"Windows .NET executables\")");
        return false;
    }

    private static void SetStatus(string status)
    {
        s_status = status;
        AppContext.SetData(StatusData, status);
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != SystemNative)
        {
            return IntPtr.Zero;
        }

        if (s_state == 0)
        {
            lock (s_lock)
            {
                if (s_state == 0)
                {
                    s_state = Prepare(assembly) ? 1 : -1;
                }
            }
        }

        return s_state == 1 ? NativeLayer.Handle : IntPtr.Zero;
    }

    /// <summary>
    /// Checks the Process assembly's imports against the library's forwarders and fills the forwarding table: the real
    /// <c>libSystem.Native</c>'s functions, and <see cref="ForkAndExecProcess"/>.
    /// </summary>
    internal static bool Prepare(Assembly assembly)
    {
        try
        {
            if (NativeLayer.Handle == IntPtr.Zero)
            {
                return Decline($"{NativeLayer.FileName} is not loaded");
            }

            string? problem = CheckImports(assembly, out _);
            if (problem is not null)
            {
                return Decline(problem);
            }

            string directory = Path.GetDirectoryName(typeof(object).Assembly.Location) ?? string.Empty;
            string real = Path.Combine(directory, OperatingSystem.IsMacOS() ? "libSystem.Native.dylib" : "libSystem.Native.so");
            if (!NativeLibrary.TryLoad(real, out IntPtr handle))
            {
                return Decline($"{real} was not loaded");
            }

            var count = (delegate* unmanaged<int>)NativeLibrary.GetExport(NativeLayer.Handle, "wpfnt_win32compat_forward_count");
            var name = (delegate* unmanaged<int, byte*>)NativeLibrary.GetExport(NativeLayer.Handle, "wpfnt_win32compat_forward_name");
            var set = (delegate* unmanaged<int, IntPtr, void>)NativeLibrary.GetExport(NativeLayer.Handle, "wpfnt_win32compat_forward_set");
            int n = count();
            for (int i = 0; i < n; i++)
            {
                string export = Marshal.PtrToStringUTF8((IntPtr)name(i)) ?? string.Empty;
                if (NativeLibrary.TryGetExport(handle, export, out IntPtr function))
                {
                    if (export == ForkAndExecName)
                    {
                        s_forkAndExec = (delegate* unmanaged<byte*, byte**, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, int>)function;
                        function = (IntPtr)(delegate* unmanaged<byte*, byte**, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, nint, int>)&ForkAndExecProcess;
                    }

                    set(i, function);
                }
            }

            if (s_forkAndExec is null)
            {
                return Decline($"{real} has no {ForkAndExecName}");
            }

            s_host = DotNetHost();
            if (s_host is null)
            {
                // The imports are forwarded (the table is filled), unchanged.
                Decline($"no dotnet host found ({Environment.ProcessPath} is not one, and there is none above {directory})");
                return true;
            }

            SetStatus($"started with {s_host}");
            Trace.Write($"Windows .NET executables are {s_status}");
            return true;
        }
        catch (Exception e)
        {
            return Decline($"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Why the layer cannot forward an assembly's <c>libSystem.Native</c> imports (null when it can): an import the
    /// library does not export, or a <c>SystemNative_ForkAndExecProcess</c> that <see cref="ForkAndExecProcess"/>
    /// cannot stand in for (<see cref="ForkAndExecProblem"/>). <paramref name="imports"/> receives the imported names.
    /// </summary>
    internal static string? CheckImports(Assembly assembly, out List<string> imports)
    {
        imports = new List<string>();
        HashSet<string> forwarded = Forwarded();
        bool forkAndExec = false;
        foreach (Type type in assembly.GetTypes())
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0
                    || method.GetCustomAttribute<DllImportAttribute>() is not { } import
                    || import.Value != SystemNative)
                {
                    continue;
                }

                string entryPoint = import.EntryPoint ?? method.Name;
                imports.Add(entryPoint);
                if (!forwarded.Contains(entryPoint))
                {
                    return $"{assembly.GetName().Name} imports {entryPoint}, which libwpfnt_win32compat does not forward (SystemNative.txt)";
                }

                if (entryPoint == ForkAndExecName)
                {
                    if (ForkAndExecProblem(method) is { } signature)
                    {
                        return $"{assembly.GetName().Name}'s {ForkAndExecName} {signature}";
                    }

                    forkAndExec = true;
                }
            }
        }

        return forkAndExec ? null : $"{assembly.GetName().Name} does not import {ForkAndExecName}";
    }

    /// <summary>The names libwpfnt_win32compat forwards (SystemNative.txt).</summary>
    internal static HashSet<string> Forwarded()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (NativeLayer.Handle == IntPtr.Zero)
        {
            return names;
        }

        var count = (delegate* unmanaged<int>)NativeLibrary.GetExport(NativeLayer.Handle, "wpfnt_win32compat_forward_count");
        var name = (delegate* unmanaged<int, byte*>)NativeLibrary.GetExport(NativeLayer.Handle, "wpfnt_win32compat_forward_name");
        int n = count();
        for (int i = 0; i < n; i++)
        {
            names.Add(Marshal.PtrToStringUTF8((IntPtr)name(i)) ?? string.Empty);
        }

        return names;
    }

    /// <summary>
    /// Why <see cref="ForkAndExecProcess"/> cannot stand in for a <c>SystemNative_ForkAndExecProcess</c> import (null
    /// when it can). It needs: the file name and the argument vector first (<c>byte*</c> or a string, and
    /// <c>byte**</c>; so in .NET 8 to 11), an <c>int</c> result, at most <see cref="MaxArguments"/> parameters, and
    /// every parameter an integer or a pointer (one register or stack slot each; a floating-point number or a structure
    /// is passed elsewhere). What the other parameters mean does not matter: they are passed on as they are. .NET 8 to
    /// 10: (filename, argv, envp, cwd, redirectStdin, redirectStdout, redirectStderr, setCredentials, userId, groupId,
    /// groups, groupsLength, childPid, stdinFd, stdoutFd, stderrFd); .NET 11: 18 parameters, the same first four.
    /// </summary>
    internal static string? ForkAndExecProblem(MethodInfo method)
    {
        ParameterInfo[] parameters = method.GetParameters();
        if (method.ReturnType != typeof(int))
        {
            return $"returns {method.ReturnType.Name}, not int";
        }

        if (parameters.Length < 2 || parameters.Length > MaxArguments)
        {
            return $"has {parameters.Length} parameters (2 to {MaxArguments} are passed on)";
        }

        if (parameters[0].ParameterType != typeof(byte*) && parameters[0].ParameterType != typeof(string))
        {
            return $"does not start with the file name (its first parameter is {parameters[0].ParameterType.Name})";
        }

        if (parameters[1].ParameterType != typeof(byte**))
        {
            return $"has no argument vector after the file name (its second parameter is {parameters[1].ParameterType.Name})";
        }

        for (int i = 2; i < parameters.Length; i++)
        {
            Type type = parameters[i].ParameterType;
            bool slot = type.IsPointer || type.IsByRef || type.IsFunctionPointer || type.IsEnum || !type.IsValueType
                || (type.IsPrimitive && type != typeof(float) && type != typeof(double));
            if (!slot)
            {
                return $"has a parameter that is no integer or pointer ({type.Name} {parameters[i].Name})";
            }
        }

        return null;
    }

    /// <summary>
    /// The <c>dotnet</c> host to start Windows .NET executables with: the process's own executable when it is a
    /// <c>dotnet</c> host (with <c>wpf-nt</c> the copy in its private .NET root, whose <c>shared/</c> has the
    /// desktop runtime; the runtime's own directory is a link into the real installation), else
    /// <c>&lt;root&gt;/dotnet</c> above the running runtime (<c>shared/Microsoft.NETCore.App/&lt;version&gt;</c>), else
    /// null.
    /// </summary>
    internal static string? DotNetHost()
    {
        string executable = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        string? process = Environment.ProcessPath;
        if (process is not null && Path.GetFileName(process) == executable)
        {
            return process;
        }

        string? runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
        string? root = runtime is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(runtime)));
        return root is not null && File.Exists(Path.Combine(root, executable)) ? Path.Combine(root, executable) : null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a Windows .NET executable this layer starts with <c>dotnet</c>: a PE file
    /// (<c>MZ</c>, <c>PE\0\0</c>) next to its application assembly (<c>Name.dll</c> for <c>Name.exe</c>) and a
    /// framework-dependent <c>Name.runtimeconfig.json</c> (a self-contained application carries a Windows runtime of
    /// its own). <paramref name="assembly"/> receives the assembly's path.
    /// </summary>
    internal static bool IsWindowsDotNetExecutable(string path, out string assembly)
    {
        assembly = string.Empty;
        try
        {
            if (!IsPortableExecutable(path))
            {
                return false;
            }

            string stem = Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
            string dll = stem + ".dll";
            string config = stem + ".runtimeconfig.json";
            if (!File.Exists(dll) || !File.Exists(config))
            {
                return false;
            }

            string json = File.ReadAllText(config);
            if (json.Contains("\"includedFrameworks\"", StringComparison.Ordinal) || !json.Contains("\"framework", StringComparison.Ordinal))
            {
                return false;
            }

            assembly = dll;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Whether a file starts with a DOS header (<c>MZ</c>) whose <c>e_lfanew</c> points to <c>PE\0\0</c>.</summary>
    internal static bool IsPortableExecutable(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> header = stackalloc byte[64];
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || header[0] != 'M' || header[1] != 'Z')
        {
            return false;
        }

        int peOffset = BitConverter.ToInt32(header[60..]);
        if (peOffset < 64 || peOffset > stream.Length - 4)
        {
            return false;
        }

        stream.Position = peOffset;
        Span<byte> signature = stackalloc byte[4];
        return stream.ReadAtLeast(signature, 4, throwOnEndOfStream: false) == 4
            && signature[0] == 'P' && signature[1] == 'E' && signature[2] == 0 && signature[3] == 0;
    }

    /// <summary>The command that starts a Windows .NET executable: <c>dotnet exec Name.dll</c> and the arguments after <c>argv[0]</c>.</summary>
    internal static string[] Command(string host, string assembly, IReadOnlyList<string> argv)
    {
        var command = new string[argv.Count + 2];
        command[0] = host;
        command[1] = "exec";
        command[2] = assembly;
        for (int i = 1; i < argv.Count; i++)
        {
            command[i + 2] = argv[i];
        }

        return command;
    }

    /// <summary>
    /// <c>SystemNative_ForkAndExecProcess</c> as the Process assembly calls it: a Windows .NET executable becomes
    /// <c>dotnet exec Name.dll</c>; everything else goes to the real function unchanged.
    /// <para>
    /// The function's parameters after the file name and the argument vector differ between .NET versions, so they are
    /// not named here: <c>a2</c> to <c>a23</c> are the remaining argument registers (four on x64, six on arm64) and the
    /// stack slots that follow, passed on as they arrived. The real function has fewer parameters than that: the
    /// slots beyond them are the caller's own stack frame (always readable: the stack grows down, callers are above),
    /// and the real function does not read their copies. On arm64 macOS, where stack arguments are packed rather than
    /// one slot each, sixteen eight-byte slots copy the same bytes to the same offsets.
    /// </para>
    /// </summary>
    [UnmanagedCallersOnly]
    private static int ForkAndExecProcess(
        byte* filename, byte** argv,
        nint a2, nint a3, nint a4, nint a5, nint a6, nint a7, nint a8, nint a9, nint a10, nint a11, nint a12, nint a13, nint a14, nint a15, nint a16, nint a17, nint a18, nint a19, nint a20, nint a21, nint a22, nint a23)
    {
        string[]? command = null;
        try
        {
            string? file = Interop.Utf8(filename);
            if (s_host is not null && file is not null && IsWindowsDotNetExecutable(file, out string assembly))
            {
                var arguments = new List<string>();
                for (byte** a = argv; a is not null && *a is not null; a++)
                {
                    arguments.Add(Marshal.PtrToStringUTF8((IntPtr)(*a)) ?? string.Empty);
                }

                command = Command(s_host, assembly, arguments);
                Trace.Write($"Windows .NET executable {file}: {string.Join(' ', command)}");
            }
        }
        catch (Exception e)
        {
            Trace.Write($"ForkAndExecProcess: {e.GetType().Name}: {e.Message}");
            command = null;
        }

        if (command is null)
        {
            return s_forkAndExec(filename, argv, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18, a19, a20, a21, a22, a23);
        }

        // The new argv: UTF-8 strings in one block, and the pointer array.
        int size = 0;
        foreach (string s in command)
        {
            size += Encoding.UTF8.GetByteCount(s) + 1;
        }

        byte* strings = (byte*)NativeMemory.Alloc((nuint)size);
        byte** newArgv = (byte**)NativeMemory.Alloc((nuint)((command.Length + 1) * sizeof(byte*)));
        try
        {
            byte* p = strings;
            for (int i = 0; i < command.Length; i++)
            {
                newArgv[i] = p;
                int n = Encoding.UTF8.GetBytes(command[i], new Span<byte>(p, size - (int)(p - strings)));
                p[n] = 0;
                p += n + 1;
            }

            newArgv[command.Length] = null;
            int result = s_forkAndExec(newArgv[0], newArgv, a2, a3, a4, a5, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18, a19, a20, a21, a22, a23);
            int error = Marshal.GetLastSystemError();
            NativeMemory.Free(newArgv);
            NativeMemory.Free(strings);
            newArgv = null;
            strings = null;

            // The caller reads errno (SetLastError = true) after the call returns.
            Marshal.SetLastSystemError(error);
            return result;
        }
        finally
        {
            if (newArgv is not null)
            {
                NativeMemory.Free(newArgv);
            }

            if (strings is not null)
            {
                NativeMemory.Free(strings);
            }
        }
    }
}
