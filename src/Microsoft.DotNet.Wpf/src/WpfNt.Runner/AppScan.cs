// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;

namespace WpfNt.Runner;

/// <summary>A function of the Win32 compatibility layer (a row of WpfNt.Win32Compat's Exports.tsv).</summary>
internal sealed record Win32Export(string Library, string Name, bool Real, string Note);

/// <summary>The functions the Win32 compatibility layer has: Exports.tsv, embedded when the runner is built.</summary>
internal static class Win32Inventory
{
    private static Dictionary<string, Win32Export>? s_exports;
    private static HashSet<string>? s_libraries;

    /// <summary>
    /// The libraries the layer answers for (WpfNt.Win32Compat.Win32Compat.Libraries): an import of one of them goes
    /// to the layer whether or not it has the function.
    /// </summary>
    public static readonly string[] LayerLibraries =
        ["user32", "kernel32", "gdi32", "msimg32", "shcore", "dwmapi", "imm32", "msctf", "uxtheme", "shell32", "comctl32", "comdlg32", "ole32", "advapi32", "ntdll"];

    public static IReadOnlyDictionary<string, Win32Export> Exports
    {
        get
        {
            if (s_exports is null)
            {
                Load();
            }

            return s_exports!;
        }
    }

    public static int RealCount => Exports.Values.Count(e => e.Real);

    private static void Load()
    {
        var exports = new Dictionary<string, Win32Export>(StringComparer.Ordinal);
        var libraries = new HashSet<string>(LayerLibraries, StringComparer.OrdinalIgnoreCase);
        using Stream? stream = typeof(Win32Inventory).Assembly.GetManifestResourceStream("Exports.tsv");
        if (stream is not null)
        {
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                string[] columns = line.Split('\t');
                if (columns.Length >= 3)
                {
                    exports[Key(columns[0], columns[1])] = new Win32Export(columns[0], columns[1], columns[2] == "real", columns.Length > 4 ? columns[4] : "");
                    libraries.Add(columns[0]);
                }
            }
        }

        s_exports = exports;
        s_libraries = libraries;
    }

    public static string Key(string library, string function) => LibraryName(library) + "!" + function;

    /// <summary><c>USER32.DLL</c>, <c>user32</c> and <c>C:\Windows\System32\user32.dll</c> are <c>user32</c>.</summary>
    public static string LibraryName(string library)
    {
        string name = library.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name.ToLowerInvariant();
    }

    public static bool IsLayerLibrary(string library)
    {
        _ = Exports;
        return s_libraries!.Contains(LibraryName(library));
    }
}

/// <summary>What an application's files say about what it needs: a metadata scan of its folder; nothing is run.</summary>
internal sealed class AppScan
{
    private static readonly string[] s_winForms = ["System.Windows.Forms", "System.Windows.Forms.Primitives", "WindowsFormsIntegration", "System.Windows.Forms.Design"];
    private static readonly string[] s_drawing = ["System.Drawing.Common", "System.Drawing"];
    private static readonly string[] s_wpf = ["PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml"];

    public List<PeFile> Managed { get; } = [];

    public List<PeFile> NativeDlls { get; } = [];

    /// <summary>Assemblies of Microsoft's WPF or Windows Forms in the folder (a self-contained application has them).</summary>
    public List<string> FrameworkCopies { get; } = [];

    public SortedSet<string> WpfUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public SortedSet<string> WinFormsUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public SortedSet<string> DrawingUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public SortedSet<string> WebView2Users { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Truncated { get; private set; }

    /// <summary>Assemblies with code compiled ahead of time for Windows (ReadyToRun): their simple names.</summary>
    public SortedSet<string> ReadyToRun { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Assemblies built for one processor that is not this machine's (file name and processor).</summary>
    public List<(string File, string Processor)> OtherProcessor { get; } = [];

    /// <summary>Scans the application's folder: every .dll and .exe (with <paramref name="deep"/> also in subfolders).</summary>
    public static AppScan Run(string directory, bool deep, bool imports)
    {
        var scan = new AppScan();
        var options = new EnumerationOptions { RecurseSubdirectories = deep, IgnoreInaccessible = true, MaxRecursionDepth = 6, AttributesToSkip = 0 };
        int count = 0;
        foreach (string file in Directory.EnumerateFiles(directory, "*", options).OrderBy(f => f, StringComparer.Ordinal))
        {
            if (!file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (++count > 4000)
            {
                scan.Truncated = true;
                break;
            }

            PeFile pe = PeFile.Read(file, imports);
            if (!pe.IsPE)
            {
                continue;
            }

            if (!pe.IsManaged)
            {
                // The apphost of an assembly in the folder is not a native dependency.
                if (pe.IsDll || !File.Exists(Path.ChangeExtension(file, ".dll")))
                {
                    scan.NativeDlls.Add(pe);
                }

                continue;
            }

            scan.Managed.Add(pe);
            string name = pe.Name ?? Path.GetFileNameWithoutExtension(file);
            if (pe.IsReadyToRun)
            {
                scan.ReadyToRun.Add(name);
            }

            if (pe.Processor is { } processor && processor != HostMachine.Processor)
            {
                scan.OtherProcessor.Add((pe.FileName, processor));
            }
            if (s_wpf.Contains(name) || s_winForms.Contains(name))
            {
                scan.FrameworkCopies.Add(pe.FileName);
            }

            foreach ((string reference, _) in pe.References)
            {
                if (s_wpf.Contains(reference))
                {
                    scan.WpfUsers.Add(pe.FileName);
                }
                else if (s_winForms.Contains(reference))
                {
                    scan.WinFormsUsers.Add(pe.FileName);
                }
                else if (s_drawing.Contains(reference))
                {
                    scan.DrawingUsers.Add(pe.FileName);
                }
                else if (reference.StartsWith("Microsoft.Web.WebView2", StringComparison.Ordinal))
                {
                    scan.WebView2Users.Add(pe.FileName);
                }
            }
        }

        return scan;
    }

    /// <summary>"A.dll, B.dll and 3 more".</summary>
    public static string Some(IEnumerable<string> names, int show = 3)
    {
        List<string> list = names.ToList();
        return list.Count <= show ? string.Join(", ", list) : string.Join(", ", list.Take(show)) + $" and {list.Count - show} more";
    }
}

/// <summary><c>wpf-nt check</c>: a report on an application, without running it.</summary>
internal static class CheckReport
{
    /// <summary>Writes the report; returns 0 when nothing stops the application from starting, 1 otherwise.</summary>
    public static int Write(TextWriter output, AppTarget target, DesktopRuntime? runtime, List<AddOn> addOns, DotnetRoot? dotnet, string? environmentProblem, bool verbose)
    {
        var blockers = new List<string>();
        var warnings = new List<string>();
        output.WriteLine($"wpf-nt check ({DesktopRuntime.RunnerVersion}): {target.Input}");
        output.WriteLine();
        output.WriteLine("Application");
        PeFile? entry = target.Entry;
        if (entry is not null)
        {
            Row(output, "File", entry.Path);
            if (entry.IsManaged)
            {
                Row(output, "Assembly", $"{entry.Name} {entry.InformationalVersion?.Split('+')[0] ?? entry.Version?.ToString()}");
                Row(output, "Target framework", entry.TargetFramework ?? "(not stated)");
                Row(output, "Processor", (entry.Processor is { } processor ? $"{processor} only" : "any (AnyCPU)") +
                    (entry.IsReadyToRun ? "; compiled ahead of time for Windows (ReadyToRun)" : "") + $"; this machine: {HostMachine.Processor}");
            }
            else if (entry.IsPE)
            {
                Row(output, "Kind of file", $"native Windows {(entry.IsDll ? "DLL" : "program")} ({MachineName(entry.Machine)})");
            }
        }

        Row(output, "Kind", target.Kind switch
        {
            AppKind.FrameworkDependent => "framework-dependent .NET application",
            AppKind.NetFramework => ".NET Framework application",
            AppKind.SelfContained => "self-contained .NET application (its own Windows runtime)",
            AppKind.SingleFile => "single-file .NET application",
            AppKind.Native => "native Windows program",
            AppKind.NoRuntimeConfig => ".NET assembly without a runtimeconfig.json",
            AppKind.TooNew => "framework-dependent .NET application for a later .NET",
            AppKind.OtherProcessor => "framework-dependent .NET application for another processor",
            AppKind.NotFound => "not found",
            AppKind.NoApplication => "no application found in the folder",
            _ => "not a program",
        });
        if (target.RuntimeConfig is not null)
        {
            Row(output, "runtimeconfig.json", Path.GetFileName(target.RuntimeConfig));
            if (target.Frameworks.Count > 0)
            {
                Row(output, "Frameworks asked for", string.Join(", ", target.Frameworks.Select(f => $"{f.Name} {f.Version}")));
            }

            Row(output, "Roll forward", target.RollForward ?? "(default: wpf-nt sets DOTNET_ROLL_FORWARD=Major)");
        }

        foreach (string note in target.Notes)
        {
            Row(output, "Note", note);
        }

        if (target.Problem is not null)
        {
            blockers.Add(target.Problem);
        }

        // The folder is scanned whenever there is one: also for an application that cannot run, to say what it would need.
        string? folder = entry is not null ? Path.GetDirectoryName(entry.Path) : Directory.Exists(target.Input) ? Path.GetFullPath(target.Input) : null;
        if (folder is not null && target.Kind is not AppKind.NotFound and not AppKind.NotAProgram)
        {
            AppScan scan = AppScan.Run(folder, deep: true, imports: true);
            Row(output, "Folder", $"{folder}: {scan.Managed.Count} .NET assemblies, {scan.NativeDlls.Count} native Windows files" + (scan.Truncated ? " (first 4000 files)" : ""));
            if (scan.ReadyToRun.Count > 0)
            {
                Row(output, "ReadyToRun", $"{scan.ReadyToRun.Count} assemblies carry code compiled for Windows ({AppScan.Some(scan.ReadyToRun)}): wpf-nt runs them from their IL");
            }

            // The main assembly for another processor is the blocker above; these are the libraries next to it.
            List<(string File, string Processor)> others = scan.OtherProcessor.Where(o => entry is null || o.File != entry.FileName).ToList();
            if (others.Count > 0)
            {
                Row(output, "Other processors", $"{others.Count} assemblies: {AppScan.Some(others.Select(o => $"{o.File} ({o.Processor})"))}");
                warnings.Add(
                    $"{others.Count} assemblies in the folder are built for one processor that is not this machine's ({HostMachine.Processor}): " +
                    $"{AppScan.Some(others.Select(o => $"{o.File} ({o.Processor})"))}.\nThe application fails where it loads one of them (FileLoadException); it needs them built for any processor.");
            }

            output.WriteLine();
            WriteUi(output, scan, runtime, addOns, warnings);
            output.WriteLine();
            WriteImports(output, scan, folder, warnings, verbose);
        }

        output.WriteLine();
        output.WriteLine("This machine");
        if (runtime is not null)
        {
            Row(output, "WPF NT runtime", $"{runtime.PackageVersion ?? DesktopRuntime.RunnerVersion} ({AppInspector.DesktopFramework} {runtime.FrameworkVersion}, {runtime.Rid ?? "unknown RID"})");
        }

        if (dotnet is not null)
        {
            Row(output, ".NET", $"{dotnet.Path}: {AppInspector.CoreFramework} {string.Join(", ", dotnet.Versions())}");
            foreach ((string name, string version) in target.Frameworks)
            {
                if (name != AppInspector.DesktopFramework && name != AppInspector.CoreFramework && dotnet.Versions(name).Count == 0)
                {
                    blockers.Add($"The application asks for the framework {name} {version}, which {dotnet.Path} does not have" +
                                 (name == "Microsoft.AspNetCore.App" ? " (install the ASP.NET Core runtime, e.g. the package aspnetcore-runtime-10.0)." : "."));
                }
            }
        }

        if (environmentProblem is not null)
        {
            blockers.Add(environmentProblem);
        }

        output.WriteLine();
        output.WriteLine("Result");
        if (blockers.Count == 0)
        {
            output.WriteLine(warnings.Count == 0
                ? "  Nothing found that stops this application from starting on WPF NT."
                : $"  The application can be started; {warnings.Count} thing(s) may not work:");
        }
        else
        {
            output.WriteLine("  wpf-nt cannot run this application:");
            foreach (string blocker in blockers)
            {
                output.WriteLine("  - " + blocker.Replace("\n", "\n    "));
            }

            if (warnings.Count > 0)
            {
                output.WriteLine("  Also:");
            }
        }

        foreach (string warning in warnings)
        {
            output.WriteLine("  - " + warning.Replace("\n", "\n    "));
        }

        if (blockers.Count == 0)
        {
            output.WriteLine("  A check reads metadata only: it cannot tell whether the code paths that use these are reached,");
            output.WriteLine("  or whether the application relies on Windows behavior. Run it to know: wpf-nt run " + Quote(target.Input));
        }

        return blockers.Count == 0 ? 0 : 1;
    }

    private static void WriteUi(TextWriter output, AppScan scan, DesktopRuntime? runtime, List<AddOn> addOns, List<string> warnings)
    {
        output.WriteLine("User interface");
        Row(output, "WPF", scan.WpfUsers.Count > 0 ? $"used by {AppScan.Some(scan.WpfUsers)}" : "not referenced");
        AddOn? winForms = addOns.FirstOrDefault(a => a.Name == "winforms");
        bool hasWinForms = winForms is not null || runtime?.Has("System.Windows.Forms.dll") == true;
        string winFormsState = winForms is not null ? $"add-on installed ({winForms.Source ?? winForms.Version})" : hasWinForms ? "in the runtime" : "add-on NOT installed";
        if (scan.WinFormsUsers.Count > 0)
        {
            Row(output, "Windows Forms", $"used by {AppScan.Some(scan.WinFormsUsers)}; {winFormsState}");
            if (!hasWinForms)
            {
                warnings.Add(
                    "Windows Forms is used and the Windows Forms add-on is not installed: the application fails when it reaches that code\n" +
                    "(possibly at start, without a message). See \"Windows Forms add-on\" in docs/RUNNER.md.");
            }
        }
        else
        {
            Row(output, "Windows Forms", $"not referenced; {winFormsState}");
        }

        if (scan.DrawingUsers.Count > 0)
        {
            Row(output, "System.Drawing", $"used by {AppScan.Some(scan.DrawingUsers)}" + (hasWinForms ? " (System.Drawing.Managed, from the Windows Forms add-on)" : ""));
            if (!hasWinForms && scan.WinFormsUsers.Count == 0)
            {
                warnings.Add(
                    "System.Drawing (GDI+) is used: Microsoft's System.Drawing.Common works on Windows only, and its types throw\n" +
                    "PlatformNotSupportedException here. The Windows Forms add-on replaces it with System.Drawing.Managed.");
            }
        }

        if (scan.WebView2Users.Count > 0)
        {
            string? engine = HostMachine.WebEngineProblem();
            Row(output, "WebView2", $"used by {AppScan.Some(scan.WebView2Users)}; " + (engine is null ? $"web engine found ({HostMachine.WebEngineName})" : "web engine NOT found"));
            if (engine is not null)
            {
                warnings.Add("WebView2 is used. " + engine);
            }
        }
        else
        {
            Row(output, "WebView2", "not referenced");
        }

        if (scan.FrameworkCopies.Count > 0)
        {
            warnings.Add(
                $"The folder has its own copies of framework assemblies ({AppScan.Some(scan.FrameworkCopies)}), built for Windows.\n" +
                "WPF NT's are used where their version is the same or higher; a self-contained application cannot run.");
        }
    }

    private static void WriteImports(TextWriter output, AppScan scan, string folder, List<string> warnings, bool verbose)
    {
        output.WriteLine("Windows API imports (P/Invoke declarations; a declaration matters only when it is called)");
        var answered = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var missing = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var other = new SortedDictionary<string, (SortedSet<string> Functions, SortedSet<string> Users)>(StringComparer.OrdinalIgnoreCase);
        int real = 0, defaults = 0, total = 0;
        foreach (PeFile assembly in scan.Managed)
        {
            foreach (PInvoke import in assembly.Imports)
            {
                total++;
                string library = Win32Inventory.LibraryName(import.Library);
                string key = Win32Inventory.Key(import.Library, import.EntryPoint);
                if (Win32Inventory.IsLayerLibrary(import.Library))
                {
                    bool found = Win32Inventory.Exports.TryGetValue(key, out Win32Export? export);
                    var map = found ? answered : missing;
                    if (!map.TryGetValue(key, out SortedSet<string>? users))
                    {
                        map[key] = users = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                        if (found)
                        {
                            _ = export!.Real ? real++ : defaults++;
                        }
                    }

                    users.Add(assembly.FileName);
                }
                else
                {
                    if (!other.TryGetValue(library, out var entry))
                    {
                        other[library] = entry = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
                    }

                    entry.Functions.Add(import.EntryPoint);
                    entry.Users.Add(assembly.FileName);
                }
            }
        }

        if (total == 0)
        {
            Row(output, "Declarations", "none");
            return;
        }

        Row(output, "Declarations", $"{total}, in {scan.Managed.Count(a => a.Imports.Count > 0)} of the assemblies");
        Row(output, "Answered", $"{answered.Count} functions of the Win32 compatibility layer ({real} implemented, {defaults} return a documented default)");
        if (verbose)
        {
            foreach ((string key, SortedSet<string> users) in answered)
            {
                Win32Export export = Win32Inventory.Exports[key];
                output.WriteLine($"      {key,-44} {(export.Real ? "real   " : "default")}  {AppScan.Some(users, 2)}");
            }
        }

        if (missing.Count > 0)
        {
            Row(output, "Not in the layer", $"{missing.Count} function(s) of libraries the layer answers for (EntryPointNotFoundException when called):");
            foreach ((string key, SortedSet<string> users) in missing)
            {
                output.WriteLine($"      {key,-44} {AppScan.Some(users, 2)}");
            }

            warnings.Add($"{missing.Count} imported Win32 function(s) are not in the compatibility layer (listed above): a call throws EntryPointNotFoundException.");
        }

        var unavailable = new List<string>();
        foreach ((string library, (SortedSet<string> functions, SortedSet<string> users)) in other)
        {
            string state = LibraryState(library, folder, scan, out bool available);
            if (!available)
            {
                unavailable.Add(library);
            }

            if (!available || verbose)
            {
                if (unavailable.Count == 1 && !available)
                {
                    Row(output, "Other libraries", "not available here (DllNotFoundException when called):");
                }

                output.WriteLine($"      {library,-28} {functions.Count,4} functions  {state}; {AppScan.Some(users, 2)}");
                if (verbose)
                {
                    foreach (string function in functions)
                    {
                        output.WriteLine($"          {function}");
                    }
                }
            }
        }

        if (unavailable.Count > 0)
        {
            warnings.Add($"{unavailable.Count} native librar{(unavailable.Count == 1 ? "y is imported that does" : "ies are imported that do")} not exist here ({AppScan.Some(unavailable, 6)}): a call throws DllNotFoundException.");
        }
        else if (other.Count > 0)
        {
            Row(output, "Other libraries", $"{other.Count} ({AppScan.Some(other.Keys, 6)}): available here or not Windows-specific");
        }

        if (!verbose && (answered.Count > 0 || other.Count > 0))
        {
            output.WriteLine("      (--verbose lists every function)");
        }
    }

    // Whether a library an assembly imports (other than the layer's) can be loaded here.
    private static string LibraryState(string library, string folder, AppScan scan, out bool available)
    {
        // The .NET runtime's own native libraries, and the C library.
        if (library.StartsWith("libsystem.", StringComparison.OrdinalIgnoreCase) || library.StartsWith("system.native", StringComparison.OrdinalIgnoreCase)
            || library is "libc" or "libdl" or "libm" or "libpthread" or "libobjc" or "libcoreclr" or "coreclr" or "qcall" or "quickjit" || library.StartsWith("libc.", StringComparison.Ordinal))
        {
            available = true;
            return "part of .NET or the system";
        }

        string rid = HostMachine.Rid;
        string os = rid.Split('-')[0];
        string[] names = OperatingSystem.IsMacOS() ? [$"lib{library}.dylib", $"{library}.dylib"] : [$"lib{library}.so", $"{library}.so"];
        foreach (string directory in new[] { Path.Combine(folder, "runtimes", rid, "native"), Path.Combine(folder, "runtimes", os, "native"), folder })
        {
            if (names.Any(n => File.Exists(Path.Combine(directory, n))))
            {
                available = true;
                return $"the application has a {rid} build";
            }
        }

        available = false;
        PeFile? windows = scan.NativeDlls.FirstOrDefault(n => string.Equals(Path.GetFileNameWithoutExtension(n.Path), library, StringComparison.OrdinalIgnoreCase));
        return windows is not null
            ? $"a native Windows DLL of the application ({Path.GetRelativePath(folder, windows.Path)}), with no {rid} build"
            : "a Windows library";
    }

    private static string MachineName(System.Reflection.PortableExecutable.Machine machine) => machine switch
    {
        System.Reflection.PortableExecutable.Machine.Amd64 => "x64",
        System.Reflection.PortableExecutable.Machine.I386 => "x86",
        System.Reflection.PortableExecutable.Machine.Arm64 => "arm64",
        _ => machine.ToString(),
    };

    public static void Row(TextWriter output, string label, string value) => output.WriteLine($"  {label,-21} {value}");

    public static string Quote(string argument) => argument.Contains(' ') ? "\"" + argument + "\"" : argument;
}
