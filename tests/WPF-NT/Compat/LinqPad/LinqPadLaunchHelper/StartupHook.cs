// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

/// <summary>
/// LINQPad-specific launch helper (docs/COMPATIBILITY.md, "LINQPad"): a workaround until LINQPad has a Linux launch
/// path, not part of WPF NT. LINQPad's Windows and macOS launchers host .NET themselves and resolve the assemblies
/// LINQPad ships compressed inside LINQPad.Runtime.dll; started as <c>dotnet LINQPad.GUI.dll</c> through wpf-nt, this
/// startup hook stands in for that resolver: it calls LINQPad's public loader API as a host does
/// (<c>RuntimeAssemblyServices.ConfigureForGuiDefaultALC</c>, then <c>ResolveAssembly</c>), and reads the embedded
/// assemblies itself only for what that API does not resolve. It also resolves assemblies from <c>LPNT_PROBE</c> (':'-separated
/// folders), for assemblies the WPF NT desktop runtime does not provide (run-linqpad.sh's stopgaps), and logs to
/// <c>LPNT_LOG</c>. LINQPad's files are only read, never changed.
/// </summary>
internal static class StartupHook
{
    private static readonly object s_lock = new();
    private static StreamWriter? s_log;

    [ThreadStatic]
    private static bool s_inFirstChance;

    public static void Initialize()
    {
        string? logPath = Environment.GetEnvironmentVariable("LPNT_LOG");
        if (!string.IsNullOrEmpty(logPath))
        {
            s_log = new StreamWriter(File.Open(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }

        string[] probe = (Environment.GetEnvironmentVariable("LPNT_PROBE") ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries);
        Log($"start: {string.Join(' ', Environment.GetCommandLineArgs())}");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (string dir in probe)
            {
                string path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path))
                {
                    Log($"resolve {name.Name} -> {path}");
                    return context.LoadFromAssemblyPath(path);
                }
            }

            // LINQPad's own resolver (an AppDomain.AssemblyResolve handler) takes over once LINQPad installs it.
            if (ApplicationResolverPresent())
            {
                return null;
            }

            if (ResolveThroughLinqPad(name) is { } resolved)
            {
                return resolved;
            }

            foreach (Assembly host in AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.GetName().Name is "LINQPad.Runtime" or "LINQPad.GUI"))
            {
                foreach (string prefix in new[] { "LINQPad.assemblies_2.", "LINQPad.assemblies.", "LINQPad.UI.assemblies_2.", "LINQPad.UI.assemblies." })
                {
                    using Stream? stream = host.GetManifestResourceStream(prefix + name.Name + ".bin");
                    if (stream is null)
                    {
                        continue;
                    }

                    using var inflate = new DeflateStream(stream, CompressionMode.Decompress);
                    using var bytes = new MemoryStream();
                    inflate.CopyTo(bytes);
                    Log($"resolve {name.Name} -> embedded {prefix}{name.Name}.bin ({bytes.Length} bytes)");
                    return context.LoadFromStream(new MemoryStream(bytes.ToArray()));
                }
            }

            return null;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log($"unhandled: {e.ExceptionObject}");

        // LPNT_LOG_LOADS=1: every assembly load with its load context (LINQPad loads its compiler into a context of its
        // own); LPNT_LOAD_STACK=<name> adds the stack of that assembly's loads.
        if (Environment.GetEnvironmentVariable("LPNT_LOG_LOADS") == "1")
        {
            AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
            {
                AssemblyName loaded = e.LoadedAssembly.GetName();
                string where = string.IsNullOrEmpty(e.LoadedAssembly.Location) ? "memory" : e.LoadedAssembly.Location;
                bool stack = Environment.GetEnvironmentVariable("LPNT_LOAD_STACK") == loaded.Name;
                Log($"load {loaded.Name} {loaded.Version} in {AssemblyLoadContext.GetLoadContext(e.LoadedAssembly)?.Name ?? "an unnamed context"} from {where}{(stack ? Environment.NewLine + Environment.StackTrace : string.Empty)}");
            };
        }

        // LPNT_FIRST_CHANCE=1: every exception when it is thrown (diagnostics of what LINQPad stumbles over); 2: with the
        // stack.
        string? firstChance = Environment.GetEnvironmentVariable("LPNT_FIRST_CHANCE");
        if (firstChance is "1" or "2")
        {
            AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
            {
                if (s_inFirstChance)
                {
                    return;
                }

                s_inFirstChance = true;
                try
                {
                    Log($"first chance: {e.Exception.GetType().FullName}: {e.Exception.Message}{(firstChance == "2" ? Environment.NewLine + Environment.StackTrace : string.Empty)}");
                    if (e.Exception is MissingMemberException)
                    {
                        // A member that exists but is not found: usually an assembly loaded twice (two type identities).
                        foreach (IGrouping<string?, Assembly> copies in AppDomain.CurrentDomain.GetAssemblies().GroupBy(a => a.GetName().Name).Where(g => g.Count() > 1))
                        {
                            Log($"  loaded {copies.Count()} times: {copies.Key} ({string.Join(", ", copies.Select(a => $"{a.GetName().Version} in {AssemblyLoadContext.GetLoadContext(a)?.Name ?? "?"}"))})");
                        }
                    }
                }
                finally
                {
                    s_inFirstChance = false;
                }
            };
        }
    }

    // LINQPad's loader API for the GUI in the default load context, as LINQPad's launcher uses it (public static
    // methods of LINQPad.Loader.RuntimeAssemblyServices in LINQPad.Runtime.dll): ConfigureForGuiDefaultALC() once, then
    // ResolveAssembly(name, version) for each assembly. LINQPad then loads every embedded assembly itself, once, in the
    // load context it shares with its compilation services; resolving them here instead gave the default context and
    // that load context separate copies (NuGet.Versioning: MissingFieldException
    // 'LINQPad.FrameworkResolver.ParsedNetCoreVersion' when a query starts). LPNT_LINQPAD_LOADER=0 turns it off.
    private static MethodInfo? s_linqPadResolve;
    private static bool s_linqPadLoaderFailed;

    [ThreadStatic]
    private static bool s_inLinqPadResolve;

    private static Assembly? ResolveThroughLinqPad(AssemblyName name)
    {
        if (s_linqPadLoaderFailed || s_inLinqPadResolve || Environment.GetEnvironmentVariable("LPNT_LINQPAD_LOADER") == "0")
        {
            return null;
        }

        s_inLinqPadResolve = true;
        try
        {
            if (s_linqPadResolve is null)
            {
                Assembly? runtime = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LINQPad.Runtime");
                if (runtime is null)
                {
                    string path = Path.Combine(AppContext.BaseDirectory, "LINQPad.Runtime.dll");
                    runtime = File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
                }

                Type? services = runtime?.GetType("LINQPad.Loader.RuntimeAssemblyServices");
                MethodInfo? configure = services?.GetMethod("ConfigureForGuiDefaultALC", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
                MethodInfo? resolve = services?.GetMethod("ResolveAssembly", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(Version)]);
                if (configure is null || resolve is null)
                {
                    s_linqPadLoaderFailed = true;
                    Log("LINQPad's loader API was not found: embedded assemblies are resolved here");
                    return null;
                }

                configure.Invoke(null, null);
                s_linqPadResolve = resolve;
                Log("LINQPad's loader configured (ConfigureForGuiDefaultALC)");
            }

            var assembly = (Assembly?)s_linqPadResolve.Invoke(null, [name.Name, name.Version]);
            if (assembly is not null)
            {
                Log($"resolve {name.Name} -> LINQPad's loader ({AssemblyLoadContext.GetLoadContext(assembly)?.Name ?? "?"})");
            }

            return assembly;
        }
        catch (Exception e)
        {
            s_linqPadLoaderFailed = true;
            Log($"LINQPad's loader failed: {(e as TargetInvocationException)?.InnerException ?? e}");
            return null;
        }
        finally
        {
            s_inLinqPadResolve = false;
        }
    }

    // Whether the application registered an AppDomain.AssemblyResolve handler (LINQPad's loader).
    private static bool ApplicationResolverPresent()
    {
        FieldInfo? field = typeof(AssemblyLoadContext).GetField("AssemblyResolve", BindingFlags.NonPublic | BindingFlags.Static);
        return field?.GetValue(null) is Delegate handler && handler.GetInvocationList().Length > 0;
    }

    private static void Log(string message)
    {
        lock (s_lock)
        {
            s_log?.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
        }
    }
}
