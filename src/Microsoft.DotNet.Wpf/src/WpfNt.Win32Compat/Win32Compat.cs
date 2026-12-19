// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace WpfNt.Win32Compat;

/// <summary>
/// WPF NT's Win32 compatibility layer (docs/COMPATIBILITY.md). <see cref="Install"/> makes the Win32 libraries an
/// application imports (<c>user32</c>, <c>kernel32</c>, <c>gdi32</c>, <c>msimg32</c>, <c>shcore</c>, <c>dwmapi</c>,
/// <c>imm32</c>, <c>msctf</c>, <c>uxtheme</c>, <c>shell32</c>, <c>comctl32</c>, <c>comdlg32</c>, <c>ole32</c>,
/// <c>advapi32</c>, <c>ntdll</c>) resolve to the native library
/// <c>libwpfnt_win32compat</c>, whose functions are implemented on WPF NT's platform layer or return documented
/// defaults. Only imports of application assemblies are resolved: the .NET runtime's and WPF NT's own assemblies keep
/// their behavior (they check the operating system before calling Win32), and nothing changes on Windows.
/// </summary>
public static class Win32Compat
{
    /// <summary>The environment variable that turns the layer off (<c>0</c>) when the desktop runtime installs it.</summary>
    public const string EnableVariable = "WPFNT_WIN32COMPAT";

    /// <summary>The environment variable that logs every call (<c>1</c>; to the file named by <c>WPFNT_WIN32COMPAT_TRACE_FILE</c>, else stderr).</summary>
    public const string TraceVariable = "WPFNT_WIN32COMPAT_TRACE";

    private static readonly object s_lock = new();
    private static readonly HashSet<AssemblyLoadContext> s_contexts = new();
    private static bool s_installed;
    private static string? s_runtimeDirectory;

    /// <summary>The library names (lower case, without <c>.dll</c>) the layer resolves.</summary>
    internal static readonly string[] Libraries =
        ["user32", "kernel32", "gdi32", "msimg32", "shcore", "dwmapi", "imm32", "msctf", "uxtheme", "shell32", "comctl32", "comdlg32", "ole32", "advapi32", "ntdll"];

    // WPF NT's assemblies when they are next to the application rather than in the shared framework.
    private static readonly HashSet<string> s_wpfAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsBase", "PresentationCore", "PresentationFramework", "System.Xaml", "ReachFramework", "PresentationUI",
        "UIAutomationClient", "UIAutomationClientSideProviders", "UIAutomationProvider", "UIAutomationTypes",
        "System.Windows.Presentation", "System.Windows.Primitives", "System.Windows.Input.Manipulations",
        "System.Windows.Controls.Ribbon", "System.Printing", "DirectWriteForwarder", "WindowsFormsIntegration",
    };

    /// <summary>Gets whether <see cref="Install"/> installed the layer in this process.</summary>
    public static bool IsInstalled => s_installed;

    /// <summary>
    /// Installs the layer: from now on, Win32 imports of application assemblies that the runtime cannot load resolve to
    /// the layer's native library. Returns false on Windows, when <c>WPFNT_WIN32COMPAT=0</c>, or when the native
    /// library is missing (the imports then fail as they did before).
    /// </summary>
    public static bool Install()
    {
        if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable(EnableVariable) == "0")
        {
            return false;
        }

        lock (s_lock)
        {
            if (s_installed)
            {
                return true;
            }

            if (!NativeLayer.TryLoad())
            {
                Trace.Write("libwpfnt_win32compat was not found: Win32 imports are not resolved");
                return false;
            }

            s_installed = true;
            foreach (AssemblyLoadContext context in AssemblyLoadContext.All)
            {
                Attach(context);
            }

            // Application load contexts created later (plug-in hosts, isolated query runners) get the resolver when
            // their first assembly loads.
            AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
            {
                if (AssemblyLoadContext.GetLoadContext(e.LoadedAssembly) is { } context)
                {
                    Attach(context);
                }
            };
        }

        Trace.Write($"installed ({NativeLayer.Path})");

        // Windows applications take the user's application data folders for granted.
        EnsureSpecialFolders();

        // Windows .NET executables (apphosts) started with Process.Start run with dotnet.
        ProcessLaunch.Install();

        // ClrMD in the application's process (LINQPad's debugger): the DAC stays loaded (Linux unloads it unsafely).
        DacPinning.Install();
        return true;
    }

    /// <summary>
    /// Creates the user's application data folders when they are missing. On Windows they always exist; on Linux and
    /// macOS <see cref="Environment.GetFolderPath(Environment.SpecialFolder)"/> returns an empty string for a folder
    /// that does not exist (<c>~/.config</c> in a new account or a container, an <c>XDG_CONFIG_HOME</c> not made
    /// yet), and an application that combines it with its own path then reads and writes its settings relative to the
    /// current directory (ILSpy: <c>ICSharpCode/ILSpy.xml</c> next to wherever it was started).
    /// </summary>
    internal static void EnsureSpecialFolders()
    {
        foreach (Environment.SpecialFolder folder in (ReadOnlySpan<Environment.SpecialFolder>)
            [Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData])
        {
            try
            {
                if (Environment.GetFolderPath(folder).Length == 0)
                {
                    string created = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.Create);
                    Trace.Write($"{folder}: created {created}");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // A read-only home: the application sees what it would have seen without the layer.
            }
        }
    }

    private static void Attach(AssemblyLoadContext context)
    {
        lock (s_lock)
        {
            if (!s_contexts.Add(context))
            {
                return;
            }
        }

        context.ResolvingUnmanagedDll += OnResolvingUnmanagedDll;
    }

    private static IntPtr OnResolvingUnmanagedDll(Assembly assembly, string libraryName)
    {
        if (!ShouldResolve(assembly, libraryName))
        {
            return IntPtr.Zero;
        }

        Trace.Write($"{libraryName} -> libwpfnt_win32compat (for {assembly.GetName().Name}{(IsFrameworkAssembly(assembly) && !IsSystemSoundsImport(assembly, libraryName) ? ", WPF NT: a Win32 call WPF NT has not replaced" : string.Empty)})");
        return NativeLayer.Handle;
    }

    /// <summary>
    /// Whether the layer resolves an import of <paramref name="libraryName"/> by <paramref name="assembly"/>: a Win32
    /// library the layer provides, imported by an application assembly, outside Windows.
    /// </summary>
    internal static bool ShouldResolve(Assembly? assembly, string libraryName) =>
        !OperatingSystem.IsWindows() && LibraryIndex(libraryName) >= 0
        && (assembly is null || !IsFrameworkAssembly(assembly) || (s_serveWpf && IsWpfAssembly(assembly)) || IsSystemSoundsImport(assembly, libraryName));

    /// <summary>
    /// Whether the import is <c>System.Windows.Extensions</c>' user32 (its only user32 function is <c>MessageBeep</c>,
    /// which <c>System.Media.SystemSounds</c> calls): WPF NT ships the Windows build of that assembly, which is a
    /// framework assembly in the desktop runtime; the layer answers it there too, so the sounds reach the platform.
    /// </summary>
    internal static bool IsSystemSoundsImport(Assembly assembly, string libraryName) =>
        assembly.GetName().Name == "System.Windows.Extensions" && LibraryIndex(libraryName) == 0;

    /// <summary>
    /// <c>WPFNT_WIN32COMPAT_WPF=1</c>: a diagnostic stopgap that also serves WPF NT's own assemblies, for Win32 calls WPF
    /// NT has not replaced yet (each is a WPF NT bug, logged with <c>WPFNT_WIN32COMPAT_TRACE=1</c>). Never the .NET
    /// runtime's assemblies. Off by default.
    /// </summary>
    private static readonly bool s_serveWpf = Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_WPF") == "1";

    /// <summary>Whether an assembly is one of WPF NT's (by name).</summary>
    internal static bool IsWpfAssembly(Assembly assembly) =>
        assembly.GetName().Name is { } name && (name.StartsWith("WpfNt.", StringComparison.Ordinal) || s_wpfAssemblies.Contains(name));

    /// <summary>The index of a Win32 library name in <see cref="Libraries"/> (any case, with or without <c>.dll</c>), or -1.</summary>
    internal static int LibraryIndex(string? libraryName)
    {
        if (string.IsNullOrEmpty(libraryName))
        {
            return -1;
        }

        string name = Path.GetFileName(libraryName.Replace('\\', '/'));
        if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return Array.FindIndex(Libraries, l => string.Equals(l, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether an assembly belongs to the frameworks rather than to the application: it was loaded from a shared
    /// framework's directory (the .NET runtime's, WPF NT's desktop runtime's), or it is a WPF NT assembly
    /// (<c>WpfNt.*</c>, WPF's own names) next to the application. Assemblies loaded from memory, dynamic assemblies and
    /// everything else are the application's.
    /// </summary>
    internal static bool IsFrameworkAssembly(Assembly assembly)
    {
        string? name = assembly.GetName().Name;
        if (name is not null && (name.StartsWith("WpfNt.", StringComparison.Ordinal) || s_wpfAssemblies.Contains(name)))
        {
            return true;
        }

        if (assembly.IsDynamic)
        {
            return false;
        }

        string location;
        try
        {
            location = assembly.Location;
        }
        catch (NotSupportedException)
        {
            return false;
        }

        if (string.IsNullOrEmpty(location))
        {
            return false;
        }

        string directory = Path.GetDirectoryName(location) ?? string.Empty;
        s_runtimeDirectory ??= Path.GetDirectoryName(typeof(object).Assembly.Location) ?? string.Empty;
        return SameDirectory(directory, s_runtimeDirectory) || IsSharedFrameworkDirectory(directory);
    }

    /// <summary>Whether a directory is a shared framework's: <c>&lt;dotnet&gt;/shared/&lt;name&gt;/&lt;version&gt;</c>.</summary>
    internal static bool IsSharedFrameworkDirectory(string directory)
    {
        string? name = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directory));
        string? shared = name is null ? null : Path.GetDirectoryName(name);
        return shared is not null && Path.GetFileName(shared) == "shared";
    }

    private static bool SameDirectory(string a, string b) =>
        a.Length > 0 && string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.Ordinal);
}

/// <summary>The native trampoline library: loading it and binding the managed implementations to its exports.</summary>
internal static unsafe class NativeLayer
{
    private static IntPtr s_handle;
    private static delegate* unmanaged<int> s_count;
    private static delegate* unmanaged<int, byte*> s_dll;
    private static delegate* unmanaged<int, byte*> s_export;
    private static delegate* unmanaged<int, byte*> s_impl;
    private static delegate* unmanaged<int, int> s_isBound;
    private static delegate* unmanaged<int, IntPtr> s_address;

    /// <summary>The library file name on this system.</summary>
    internal static string FileName => OperatingSystem.IsMacOS() ? "libwpfnt_win32compat.dylib" : "libwpfnt_win32compat.so";

    internal static IntPtr Handle => s_handle;

    internal static string? Path { get; private set; }

    /// <summary>Loads the library (next to this assembly, or <c>WPFNT_WIN32COMPAT_NATIVE</c>) and binds the implementations.</summary>
    internal static bool TryLoad()
    {
        if (s_handle != IntPtr.Zero)
        {
            return true;
        }

        string? path = Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_NATIVE");
        if (string.IsNullOrEmpty(path))
        {
            string directory = System.IO.Path.GetDirectoryName(typeof(NativeLayer).Assembly.Location) ?? AppContext.BaseDirectory;
            path = System.IO.Path.Combine(directory, FileName);
        }

        if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out IntPtr handle))
        {
            return false;
        }

        s_count = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_count");
        s_dll = (delegate* unmanaged<int, byte*>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_dll");
        s_export = (delegate* unmanaged<int, byte*>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_export");
        s_impl = (delegate* unmanaged<int, byte*>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_impl");
        s_isBound = (delegate* unmanaged<int, int>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_is_bound");
        s_address = (delegate* unmanaged<int, IntPtr>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_address");
        var bind = (delegate* unmanaged<byte*, IntPtr, int>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_bind");
        var setTrace = (delegate* unmanaged<IntPtr, void>)NativeLibrary.GetExport(handle, "wpfnt_win32compat_set_trace");

        foreach ((string name, IntPtr function) in Implementations())
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(name + "\0");
            fixed (byte* p = utf8)
            {
                if (bind(p, function) == 0)
                {
                    Trace.Write($"implementation {name} has no export in Exports.tsv");
                }
            }
        }

        if (Trace.Enabled)
        {
            setTrace((IntPtr)(delegate* unmanaged<int, void>)&OnCall);
        }

        Path = path;
        s_handle = handle;
        return true;
    }

    /// <summary>The managed implementations: every <c>[UnmanagedCallersOnly(EntryPoint = ...)]</c> method of this assembly.</summary>
    internal static IEnumerable<(string Name, IntPtr Function)> Implementations()
    {
        foreach (Type type in new[] { typeof(User32), typeof(WindowClasses), typeof(Gdi32), typeof(GdiObjects), typeof(Imm32), typeof(Kernel32), typeof(Shell), typeof(LayeredWindows), typeof(WindowExtras) })
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (method.GetCustomAttribute<UnmanagedCallersOnlyAttribute>() is { EntryPoint: { } entryPoint })
                {
                    yield return (entryPoint, method.MethodHandle.GetFunctionPointer());
                }
            }
        }
    }

    internal static int Count => s_handle == IntPtr.Zero ? 0 : s_count();

    internal static string Dll(int index) => Utf8(s_dll(index));

    internal static string Export(int index) => Utf8(s_export(index));

    internal static string? Implementation(int index) => s_impl(index) is null ? null : Utf8(s_impl(index));

    internal static bool IsBound(int index) => s_isBound(index) != 0;

    internal static IntPtr Address(int index) => s_address(index);

    /// <summary>The index of a DLL's export (<c>GetProcAddress</c>; ordinals as <c>#n</c>), or -1.</summary>
    internal static int Find(string dll, string export)
    {
        int count = Count;
        for (int i = 0; i < count; i++)
        {
            if (Export(i) == export && string.Equals(Dll(i), dll, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string Utf8(byte* p) => p is null ? string.Empty : Marshal.PtrToStringUTF8((IntPtr)p) ?? string.Empty;

    [UnmanagedCallersOnly]
    private static void OnCall(int index)
    {
        try
        {
            Trace.Write($"{Dll(index)}!{Export(index)}{(Implementation(index) is null ? " (default)" : string.Empty)} thread {Environment.CurrentManagedThreadId}");
        }
        catch
        {
        }
    }
}

/// <summary>The layer's log (<c>WPFNT_WIN32COMPAT_TRACE=1</c>).</summary>
internal static class Trace
{
    private static readonly object s_lock = new();
    private static TextWriter? s_writer;

    internal static bool Enabled { get; } = Environment.GetEnvironmentVariable(Win32Compat.TraceVariable) == "1";

    /// <summary>
    /// Something the application's user must know without asking for the log (the layer cannot do part of its work):
    /// one line on stderr, and in the log when that is a file.
    /// </summary>
    internal static void Warn(string message)
    {
        try
        {
            Console.Error.WriteLine($"[win32compat] {message}");
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
        }

        if (Enabled && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_TRACE_FILE")))
        {
            Write(message);
        }
    }

    internal static void Write(string message)
    {
        if (!Enabled)
        {
            return;
        }

        lock (s_lock)
        {
            if (s_writer is null)
            {
                string? file = Environment.GetEnvironmentVariable("WPFNT_WIN32COMPAT_TRACE_FILE");
                s_writer = string.IsNullOrEmpty(file)
                    ? Console.Error
                    : new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            }

            s_writer.WriteLine($"[win32compat] {message}");
        }
    }
}
