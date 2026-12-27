// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// wpf-nt, the WPF NT runner (docs/RUNNER.md): runs unmodified Windows-built .NET applications on the WPF NT desktop
// runtime, and inspects them without running them.

using System.Reflection;
using System.Runtime.InteropServices;

namespace WpfNt.Runner;

internal static class Program
{
    private const string Help = """
        wpf-nt: runs .NET applications built for Windows (WPF, Windows Forms) on WPF NT, unmodified.

        Usage:
          wpf-nt run [options] <App.dll | App.exe | folder> [application arguments]
          wpf-nt mcp [<tool> [arguments]]                          the MCP server for AI agents, and its tools (docs/MCP.md)
          wpf-nt serve [options] <App.dll | App.exe | folder>      the application in web browsers, a process per browser (docs/REMOTE.md)
          wpf-nt check [--verbose] <App.dll | App.exe | folder>    inspect an application without running it
          wpf-nt --info                                            this installation and this machine
          wpf-nt --version | --help

        The application must be a framework-dependent .NET application (.NET 6 to 10): the folder a Windows build or
        download unpacks to, with App.dll and App.runtimeconfig.json. App.exe (the Windows launcher) names App.dll.
        .NET Framework applications, self-contained and single-file applications, and native Windows programs do not
        run: wpf-nt runs the managed code of .NET applications on WPF NT; it is not Wine.

        A WPF NT application (built with the WPF-NT SDK: WpfNt.Platform.dll is next to it) runs as it is, with its own
        WPF NT, on every operating system; wpf-nt only passes the options below on.

        Options of run (before the application):
          --backend <name>         the platform backend: X11, Wayland, Sdl, MacOS, Windows, Headless, Remote (WPFNT_PLATFORM)
          --theme <mode>           the application's ThemeMode: System, Light, Dark (Fluent), Android, iOS, Bootstrap,
                                   Breeze, Neumorphic (each also .Light and .Dark), Native, or a registered theme (WPFNT_THEME)
          --mcp[=<name>]           lets AI agents drive the application through wpf-nt mcp (WPF_NT_MCP; docs/MCP.md)
          --script <file>          run a script once the first window is shown, then end (exit code 3 when a step
                                   failed, 5 after --timeout); --do "<command>" one command (repeatable); --shot <png>
                                   a picture of the windows; --out <dir> for $OUT; --stay keeps the application
                                   running; --timeout <s> (default 120). The application runs them (docs/MCP.md, Scripts)
          --trace[=<list>]         traces on standard error; a comma-separated list of: win32 (the application's
                                   Win32 calls; the default), launch (what wpf-nt starts), host (.NET host), startup,
                                   render, input, ime, popup, webview, x11, wayland, macos, accessibility, all
          --trace-file <file>      write WPF NT's traces to a file as well
          --dotnet-root <folder>   the .NET installation to run on (default: the one that runs wpf-nt)
          --runtimeconfig <file>   the application's runtimeconfig.json, when it has none next to it
          --startup-hook <dll>     another .NET startup hook (repeatable)
          --no-compat              without the Win32 compatibility layer (WPFNT_WIN32COMPAT=0)
          --addon <folder>         an add-on folder (repeatable; WPFNT_ADDONS); --no-winforms leaves Windows Forms out
          --runtime <folder>       another WPF NT desktop runtime (WPFNT_RUNTIME)
          --no-checks              start the application without looking at it and at the machine first
          -q, --quiet              no warnings from wpf-nt itself

        Maintenance:
          wpf-nt --print-root              makes the private .NET root applications run in, and prints its path
          wpf-nt --install <dotnet root>   copies the framework into a .NET installation (then: dotnet App.dll)
          wpf-nt --clear-cache             removes the private .NET roots (~/.cache/wpf-nt); they are made again

        Exit code: the application's; 2 wrong usage (also the bare "wpf-nt App.dll": use "wpf-nt run App.dll"), 125 something is missing on this machine, 126 the application
        is of a kind wpf-nt does not run (or built for another processor), 127 the application was not found.
        check: 0 can start, 1 cannot.

        Documentation: https://github.com/iceteagroup/WPF-NT/blob/main/docs/RUNNER.md
        """;

    private static readonly Dictionary<string, string[]> s_traces = new(StringComparer.OrdinalIgnoreCase)
    {
        ["win32"] = ["WPFNT_WIN32COMPAT_TRACE"],
        ["startup"] = ["WPFNT_TRACE_STARTUP"],
        ["render"] = ["WPFNT_TRACE_RENDER"],
        ["input"] = ["WPFNT_TRACE_INPUT"],
        ["ime"] = ["WPFNT_TRACE_IME"],
        ["popup"] = ["WPFNT_TRACE_POPUP"],
        ["webview"] = ["WPFNT_WEBVIEW_TRACE"],
        ["x11"] = ["WPFNT_X11_TRACE"],
        ["wayland"] = ["WPFNT_WAYLAND_TRACE"],
        ["macos"] = ["WPFNT_MACOS_TRACE"],
        ["accessibility"] = ["WPFNT_ACCESSIBILITY_TRACE"],
        ["host"] = ["COREHOST_TRACE"],
        ["launch"] = [],
    };

    private sealed class Options
    {
        public string? Backend;
        public string? Theme;
        public string? DotnetRoot;
        public string? Runtime;
        public string? RuntimeConfig;
        public string? TraceFile;
        public List<string> Hooks = [];
        public List<string> AddOns = [];
        public List<string> Traces = [];
        public bool NoCompat, NoWinForms, NoChecks, Quiet, Verbose;
        public string? Command;          // null (run), check, info, doctor, version, help, print-root, install, clear-cache
        public bool RunCommand;          // "wpf-nt run ..."
        public string? Mcp;              // --mcp[=<name>]: "1" or the name
        public List<string> ScriptOptions = [];  // --script, --do, --shot, --out, --stay, --timeout: passed to the application
        public string? CommandArgument;
        public string? App;
        public string[] AppArguments = [];

        public bool Trace(string name) => Traces.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "mcp")
            {
                return Mcp.McpCommand.Execute(args[1..]);
            }

            if (args.Length > 0 && args[0] == "serve")
            {
                return Serve.ServeCommand.Execute(args[1..]);
            }

            bool run = args.Length > 0 && args[0] == "run";
            Options options = Parse(run ? args[1..] : args, run);
            return options.Command switch
            {
                "help" => Print(Help + Environment.NewLine + Environment.NewLine + Copyright),
                "version" => Version(options),
                "info" or "doctor" => Info(options),
                "check" => Check(options),
                "clear-cache" => Print($"wpf-nt: {PrivateRoot.Clear()} private .NET root(s) removed from {Paths.CacheHome}"),
                "print-root" => PrintRoot(options),
                "install" => Install(options),
                _ => Run(options),
            };
        }
        catch (RunnerException e)
        {
            Console.Error.WriteLine("wpf-nt: " + e.Message);
            return e.ExitCode;
        }
    }

    /// <summary>The copyright line of --version and --help: the program's own (AssemblyCopyright), and its license.</summary>
    private static string Copyright =>
        (typeof(Program).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright is { Length: > 0 } c ? c.TrimEnd('.') : "Copyright (c) Ice Tea Group LLC")
        + ". MIT license.";

    private static int Print(string text)
    {
        Console.Out.WriteLine(text);
        return 0;
    }

    private static Options Parse(string[] args, bool run)
    {
        var options = new Options { RunCommand = run };
        int i = 0;
        string Value(string option) => i + 1 < args.Length ? args[++i] : throw new RunnerException($"{option} needs a value (wpf-nt --help)", ExitCodes.Usage);
        for (; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--")
            {
                i++;
                break;
            }

            if (!arg.StartsWith('-'))
            {
                // "check" and "doctor" are commands only as the first word; ./check names a folder.
                if (!run && options.Command is null && arg is "check" or "doctor" or "info" or "help" or "version" && !File.Exists(arg) && !Directory.Exists(arg))
                {
                    options.Command = arg;
                    continue;
                }

                break;
            }

            switch (arg)
            {
                case "-h" or "--help" or "-?": options.Command = "help"; break;
                case "--version": options.Command = "version"; break;
                case "--info": options.Command = "info"; break;
                case "--check": options.Command = "check"; break;
                case "--print-root": options.Command = "print-root"; break;
                case "--clear-cache": options.Command = "clear-cache"; break;
                case "--install":
                    options.Command = "install";
                    if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                    {
                        options.CommandArgument = args[++i];
                    }

                    break;
                case "--backend": options.Backend = Value(arg); break;
                case "--theme": options.Theme = Value(arg); break;
                case "--dotnet-root": options.DotnetRoot = Value(arg); break;
                case "--runtime": options.Runtime = Value(arg); break;
                case "--runtimeconfig": options.RuntimeConfig = Path.GetFullPath(Value(arg)); break;
                case "--startup-hook": options.Hooks.Add(Path.GetFullPath(Value(arg))); break;
                case "--addon": options.AddOns.Add(Value(arg)); break;
                case "--trace-file": options.TraceFile = Path.GetFullPath(Value(arg)); break;
                case "--trace": options.Traces.Add("win32"); break;
                case "--no-compat": options.NoCompat = true; break;
                case "--no-winforms": options.NoWinForms = true; break;
                case "--no-checks": options.NoChecks = true; break;
                case "-q" or "--quiet": options.Quiet = true; break;
                case "--mcp": options.Mcp = "1"; break;
                case "--script" or "--do" or "--shot" or "--out" or "--timeout":
                    options.ScriptOptions.Add(arg);
                    options.ScriptOptions.Add(Value(arg));
                    break;
                case "--stay": options.ScriptOptions.Add(arg); break;
                case "-v" or "--verbose": options.Verbose = true; break;
                default:
                    if (arg.StartsWith("--mcp=", StringComparison.Ordinal) && arg.Length > 6)
                    {
                        options.Mcp = arg[6..];
                        break;
                    }

                    if (arg.StartsWith("--theme=", StringComparison.Ordinal) && arg.Length > 8)
                    {
                        options.Theme = arg[8..];
                        break;
                    }

                    if (arg.StartsWith("--trace=", StringComparison.Ordinal))
                    {
                        foreach (string name in arg[8..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (name.Equals("all", StringComparison.OrdinalIgnoreCase))
                            {
                                options.Traces.AddRange(s_traces.Keys.Where(k => k != "host"));
                            }
                            else if (s_traces.ContainsKey(name))
                            {
                                options.Traces.Add(name);
                            }
                            else
                            {
                                throw new RunnerException($"unknown trace \"{name}\": one of {string.Join(", ", s_traces.Keys)}, all", ExitCodes.Usage);
                            }
                        }

                        break;
                    }

                    throw new RunnerException($"unknown option {arg} (wpf-nt --help). Options of the application go after its name.", ExitCodes.Usage);
            }
        }

        if (i < args.Length)
        {
            options.App = args[i];
            options.AppArguments = args[(i + 1)..];
        }

        if (options.Command is null or "check" && options.App is null)
        {
            throw new RunnerException(
                options.Command is null
                    ? "usage: wpf-nt run [options] <App.dll | App.exe | folder> [arguments]   (wpf-nt --help)"
                    : "usage: wpf-nt check [--verbose] <App.dll | App.exe | folder>",
                ExitCodes.Usage);
        }

        // The first word is a command (docs/MCP.md, "The wpf-nt command"): an application is started with "run".
        if (options.Command is null && !run)
        {
            throw new RunnerException($"to start an application: wpf-nt run {string.Join(' ', args.Select(CheckReport.Quote))}   (wpf-nt --help)", ExitCodes.Usage);
        }

        if (options.Command is not null && run)
        {
            throw new RunnerException($"wpf-nt run starts an application; {options.Command} is a command of its own (wpf-nt --help)", ExitCodes.Usage);
        }

        if (options.Backend is not null && options.Backend.Equals("sdl3", StringComparison.OrdinalIgnoreCase))
        {
            options.Backend = "Sdl";
        }

        return options;
    }

    private static string? RequestedBackend(Options options) =>
        options.Backend ?? (Environment.GetEnvironmentVariable("WPFNT_PLATFORM") is { Length: > 0 } env ? env : null);

    private static void RequireUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            throw new RunnerException(
                "wpf-nt runs Windows-built applications on Linux and macOS. On Windows they run on Microsoft's .NET Desktop Runtime;\n" +
                "to use WPF NT on Windows, build the application with the WPF-NT SDK (docs/MIGRATION.md).");
        }
    }

    private static int Version(Options options)
    {
        DesktopRuntime? runtime = null;
        try
        {
            runtime = DesktopRuntime.Find(options.Runtime);
        }
        catch (RunnerException)
        {
        }

        string details = runtime is null
            ? "no desktop runtime found"
            : $"WPF NT desktop runtime {runtime.PackageVersion ?? "?"}, {AppInspector.DesktopFramework} {runtime.FrameworkVersion}, {runtime.Rid ?? HostMachine.Rid}" + (runtime.Commit is { } c ? $", commit {c}" : "");
        Console.Out.WriteLine($"wpf-nt {DesktopRuntime.RunnerVersion} ({details})");
        Console.Out.WriteLine(Copyright);
        return 0;
    }

    private static int Info(Options options)
    {
        TextWriter o = Console.Out;
        var problems = new List<string>();
        o.WriteLine($"wpf-nt {DesktopRuntime.RunnerVersion}");
        CheckReport.Row(o, "Program", Path.Combine(AppContext.BaseDirectory, "wpf-nt.dll"));
        DesktopRuntime? runtime = null;
        var addOns = new List<AddOn>();
        try
        {
            runtime = DesktopRuntime.Find(options.Runtime);
        }
        catch (RunnerException e)
        {
            problems.Add(e.Message);
            CheckReport.Row(o, "Desktop runtime", "NOT FOUND");
        }

        if (runtime is not null)
        {
            CheckReport.Row(o, "Desktop runtime", $"{runtime.Root} ({runtime.Rid ?? "unknown RID"})");
            CheckReport.Row(o, "WPF NT", $"{runtime.PackageVersion ?? "unknown version"}" + (runtime.Commit is { } c ? $", commit {c}" : "") + (runtime.Base is { } b ? $", from {b}" : ""));
            CheckReport.Row(o, "Framework", $"{AppInspector.DesktopFramework} {runtime.FrameworkVersion}; also answers as {string.Join(", ", PrivateRoot.OlderVersions)} (applications for .NET 6 to 9)");
            if (runtime.Rid is { } rid && rid != HostMachine.Rid)
            {
                problems.Add($"this desktop runtime is built for {rid}, the machine is {HostMachine.Rid}: install the wpf-nt archive for {HostMachine.Rid}.");
            }

            bool native = runtime.Has(OperatingSystem.IsMacOS() ? "libwpfnt_win32compat.dylib" : "libwpfnt_win32compat.so");
            CheckReport.Row(o, "Win32 layer", $"{Win32Inventory.Exports.Count} functions ({Win32Inventory.RealCount} implemented, {Win32Inventory.Exports.Count - Win32Inventory.RealCount} defaults) in {Win32Inventory.LayerLibraries.Length} Windows libraries" + (native ? "" : "; its native library is MISSING"));
            if (!native)
            {
                problems.Add("the desktop runtime has no libwpfnt_win32compat: the installation is incomplete.");
            }
        }

        try
        {
            DotnetRoot dotnet = DotnetRoot.Find(options.DotnetRoot);
            CheckReport.Row(o, ".NET", $"{dotnet.Path} ({dotnet.How})");
            foreach (string framework in dotnet.Frameworks())
            {
                CheckReport.Row(o, "", $"{framework} {string.Join(", ", dotnet.Versions(framework))}" + (framework == AppInspector.DesktopFramework ? "  (not used: applications get WPF NT's in a private root)" : ""));
            }
        }
        catch (RunnerException e)
        {
            CheckReport.Row(o, ".NET", "NOT USABLE");
            problems.Add(e.Message);
        }

        string? requested = RequestedBackend(options);
        string? backend = HostMachine.Backend(requested, runtime, out string why);
        CheckReport.Row(o, "Platform backend", (backend ?? "none") + $" ({why})" + (runtime is not null ? $"; available: {string.Join(", ", HostMachine.Backends(runtime))}" : ""));
        if (HostMachine.DisplayProblem(requested, runtime) is { } display)
        {
            problems.Add(display);
        }

        if (runtime is not null)
        {
            var ignored = new List<string>();
            try
            {
                addOns = runtime.FindAddOns(options.AddOns, !options.NoWinForms, ignored);
            }
            catch (RunnerException e)
            {
                problems.Add(e.Message);
            }

            problems.AddRange(ignored);
            AddOn? winForms = addOns.FirstOrDefault(a => a.Name == "winforms");
            CheckReport.Row(o, "Windows Forms", winForms is not null
                ? $"add-on installed: {winForms.Source ?? winForms.Version} ({winForms.Directory})"
                : runtime.Has("System.Windows.Forms.dll") ? "in the runtime"
                : $"not installed (an add-on; its folder: {(runtime.Root.Contains("/.store/", StringComparison.Ordinal) ? Path.Combine(Paths.DataHome, "addons", "winforms") : Path.Combine(runtime.Root, "addons", "winforms"))})");
            foreach (AddOn addOn in addOns.Where(a => a.Name != "winforms"))
            {
                CheckReport.Row(o, "Add-on", $"{addOn.Name} {addOn.Version} ({addOn.Directory})");
            }

            string? web = HostMachine.WebEngineProblem();
            CheckReport.Row(o, "WebView2 engine", (runtime.Has("Microsoft.Web.WebView2.Core.dll") ? "" : "the runtime has no WebView2 stand-in; ") +
                (web is null ? $"{HostMachine.WebEngineName} found" : "WebKitGTK 4.1 not installed (only applications that show web content need it: libwebkit2gtk-4.1-0)"));
        }

        string registry = Environment.GetEnvironmentVariable("WPFNT_REGISTRY") is { Length: > 0 } mode && mode.Equals("memory", StringComparison.OrdinalIgnoreCase)
            ? "in memory (WPFNT_REGISTRY=memory)"
            : Paths.RegistryFile + (File.Exists(Paths.RegistryFile) ? "" : " (not written yet)");
        CheckReport.Row(o, "Emulated registry", registry);
        CheckReport.Row(o, "Private .NET roots", Paths.CacheHome + (Directory.Exists(Paths.CacheHome) ? $" ({Directory.GetDirectories(Paths.CacheHome, "dotnet-*").Length})" : " (none yet)"));
        o.WriteLine();
        if (problems.Count == 0)
        {
            o.WriteLine("No problems found.");
            return 0;
        }

        o.WriteLine("Problems:");
        foreach (string problem in problems)
        {
            o.WriteLine("  - " + problem.Replace("\n", "\n    "));
        }

        return options.Command == "doctor" ? 1 : 0;
    }

    private static int Check(Options options)
    {
        AppTarget target = AppInspector.Resolve(options.App!, options.RuntimeConfig);
        DesktopRuntime? runtime = null;
        DotnetRoot? dotnet = null;
        var addOns = new List<AddOn>();
        string? problem = null;
        try
        {
            runtime = DesktopRuntime.Find(options.Runtime);
            addOns = runtime.FindAddOns(options.AddOns, !options.NoWinForms);
            dotnet = DotnetRoot.Find(options.DotnetRoot);
        }
        catch (RunnerException e)
        {
            problem = e.Message;
        }

        return CheckReport.Write(Console.Out, target, runtime, addOns, dotnet, problem, options.Verbose);
    }

    private static int PrintRoot(Options options)
    {
        RequireUnix();
        DesktopRuntime runtime = DesktopRuntime.Find(options.Runtime);
        Console.Out.WriteLine(PrivateRoot.Ensure(DotnetRoot.Find(options.DotnetRoot), runtime, runtime.FindAddOns(options.AddOns, !options.NoWinForms)));
        return 0;
    }

    private static int Install(Options options)
    {
        RequireUnix();
        DesktopRuntime runtime = DesktopRuntime.Find(options.Runtime);
        DotnetRoot dotnet = DotnetRoot.Find(options.CommandArgument ?? options.DotnetRoot);
        List<AddOn> addOns = runtime.FindAddOns(options.AddOns, !options.NoWinForms);
        string destination = Path.Combine(dotnet.Path, "shared", AppInspector.DesktopFramework);
        try
        {
            Directory.CreateDirectory(destination);
            PrivateRoot.WriteFramework(runtime, addOns, destination, copy: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RunnerException($"cannot write {destination}: {e.Message}");
        }

        Console.Out.WriteLine(
            $"wpf-nt: WPF NT's {AppInspector.DesktopFramework} {runtime.FrameworkVersion} (and {string.Join(", ", PrivateRoot.OlderVersions)}) installed in {dotnet.Path}" +
            (addOns.Count > 0 ? $", with the add-on(s) {string.Join(", ", addOns.Select(a => a.Name))}" : "") + ".\n" +
            "\"dotnet App.dll\" of that installation now runs Windows-built applications on WPF NT (set DOTNET_ROLL_FORWARD=Major for\n" +
            $"applications built for .NET 6 to 9). To remove it, delete {destination}.");
        return 0;
    }

    /// <summary>The command line that starts wpf-nt itself: its apphost, or dotnet with wpf-nt.dll.</summary>
    internal static string[] Launcher()
    {
        string? process = Environment.ProcessPath;
        string program = typeof(Program).Assembly.Location;
        return process is not null && !Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [process]
            : [process ?? "dotnet", program];
    }

    private static int Run(Options options)
    {
        AppTarget target = AppInspector.Resolve(options.App!, options.RuntimeConfig);
        if (target.Kind == AppKind.FrameworkDependent && target.EntryAssembly is not null && Mcp.McpLauncher.IsWpfNtApplication(target.EntryAssembly))
        {
            return RunWpfNtApplication(options, target);
        }

        RequireUnix();
        if (target.Kind != AppKind.FrameworkDependent)
        {
            Console.Error.WriteLine("wpf-nt: " + target.Problem);
            if (target.Kind is not AppKind.NotFound and not AppKind.NoApplication)
            {
                Console.Error.WriteLine($"(\"wpf-nt check {CheckReport.Quote(options.App!)}\" says more about the application.)");
            }

            return target.ExitCode;
        }

        void Warn(string message)
        {
            if (!options.Quiet)
            {
                Console.Error.WriteLine("wpf-nt: warning: " + message.Replace("\n", "\n  "));
            }
        }

        DesktopRuntime runtime = DesktopRuntime.Find(options.Runtime);
        DotnetRoot dotnet = DotnetRoot.Find(options.DotnetRoot);
        var ignored = new List<string>();
        List<AddOn> addOns = runtime.FindAddOns(options.AddOns, !options.NoWinForms, ignored);
        ignored.ForEach(Warn);
        string? backend = RequestedBackend(options);
        IReadOnlyCollection<string> readyToRun = [];
        if (!options.NoChecks)
        {
            if (runtime.Rid is { } rid && rid != HostMachine.Rid)
            {
                throw new RunnerException($"this desktop runtime ({runtime.Root}) is built for {rid}, the machine is {HostMachine.Rid}: install the wpf-nt archive for {HostMachine.Rid}.");
            }

            foreach ((string name, string version) in target.Frameworks)
            {
                if (name != AppInspector.DesktopFramework && dotnet.Versions(name).Count == 0)
                {
                    throw new RunnerException(
                        $"{Path.GetFileName(target.EntryAssembly)} asks for the framework {name} {version}, which {dotnet.Path} does not have" +
                        (name == "Microsoft.AspNetCore.App" ? ":\ninstall the ASP.NET Core runtime (the package aspnetcore-runtime-10.0, or dotnet-install.sh --runtime aspnetcore)." : "."));
                }
            }

            if (HostMachine.DisplayProblem(backend, runtime) is { } display)
            {
                throw new RunnerException(display);
            }

            foreach (string note in target.Notes.Where(n => !n.Contains("apphost", StringComparison.Ordinal)))
            {
                Warn(note);
            }

            // The folder's assemblies, by their headers: what they reference, and which carry ReadyToRun code.
            AppScan scan = AppScan.Run(target.Directory, deep: true, imports: false);
            readyToRun = scan.ReadyToRun;
            if (!options.Quiet)
            {
                bool winForms = addOns.Any(a => a.Name == "winforms") || runtime.Has("System.Windows.Forms.dll");
                if (scan.WinFormsUsers.Count > 0 && !winForms)
                {
                    Warn($"the application uses Windows Forms ({AppScan.Some(scan.WinFormsUsers)}) and the Windows Forms add-on is not installed.\n" +
                         "It fails when it reaches that code, possibly at start and without a message. See \"Windows Forms add-on\" in docs/RUNNER.md.");
                }

                if (scan.WebView2Users.Count > 0 && HostMachine.WebEngineProblem() is { } web)
                {
                    Warn($"the application uses WebView2 ({AppScan.Some(scan.WebView2Users)}). " + web);
                }
            }
        }

        string root = PrivateRoot.Ensure(dotnet, runtime, addOns);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            environment[(string)entry.Key] = (string?)entry.Value ?? "";
        }

        environment["DOTNET_ROOT"] = root;
        environment["PATH"] = root + Path.PathSeparator + (environment.TryGetValue("PATH", out string? path) ? path : "");
        environment.TryAdd("DOTNET_ROLL_FORWARD", "Major");
        if (HostMachine.PrepareTemporaryFolders(environment) is { } temporary && options.Trace("launch"))
        {
            Console.Error.WriteLine("[wpf-nt] " + temporary);
        }

        // Code compiled ahead of time for Windows (ReadyToRun) is no use here, and .NET does not skip it by itself: it
        // refuses the assembly (BadImageFormatException). On this list an assembly runs from its IL; the frameworks'
        // own assemblies keep their compiled code.
        if (readyToRun.Count > 0 && !(environment.TryGetValue("DOTNET_ReadyToRun", out string? r2r) && r2r == "0"))
        {
            string names = string.Join(';', readyToRun);
            environment["DOTNET_ReadyToRunExcludeList"] =
                environment.TryGetValue("DOTNET_ReadyToRunExcludeList", out string? excluded) && excluded.Length > 0 ? excluded + ";" + names : names;
        }
        environment["WPFNT_RUNNER"] = DesktopRuntime.RunnerVersion;
        foreach (string variable in new[] { "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "DOTNET_ROOT(x86)" })
        {
            environment.Remove(variable);   // would take the application away from the private root
        }

        if (options.Backend is not null)
        {
            environment["WPFNT_PLATFORM"] = options.Backend;
        }

        if (options.Theme is not null)
        {
            environment["WPFNT_THEME"] = options.Theme;
        }

        if (options.Mcp is not null)
        {
            environment["WPF_NT_MCP"] = options.Mcp;
        }

        if (options.NoCompat)
        {
            environment["WPFNT_WIN32COMPAT"] = "0";
        }

        foreach (string variable in options.Traces.SelectMany(t => s_traces[t]))
        {
            environment[variable] = "1";
        }

        if (options.TraceFile is not null)
        {
            environment["WPFNT_TRACE_FILE"] = options.TraceFile;
            if (options.Trace("win32"))
            {
                environment["WPFNT_WIN32COMPAT_TRACE_FILE"] = options.TraceFile;
            }

            if (options.Trace("host"))
            {
                environment["COREHOST_TRACEFILE"] = options.TraceFile + ".host";
            }
        }

        if (options.Hooks.Count > 0)
        {
            foreach (string hook in options.Hooks.Where(h => !File.Exists(h)))
            {
                throw new RunnerException($"--startup-hook {hook}: no such file.", ExitCodes.NotFound);
            }

            string hooks = string.Join(Path.PathSeparator, options.Hooks);
            environment["DOTNET_STARTUP_HOOKS"] = environment.TryGetValue("DOTNET_STARTUP_HOOKS", out string? existing) && existing.Length > 0 ? existing + Path.PathSeparator + hooks : hooks;
        }

        string host = Path.Combine(root, "dotnet");
        var command = new List<string> { host };
        if (options.RuntimeConfig is not null)
        {
            command.AddRange(["exec", "--runtimeconfig", options.RuntimeConfig]);
        }

        command.Add(target.EntryAssembly!);
        command.AddRange(options.AppArguments);
        command.AddRange(options.ScriptOptions);
        if (options.Trace("launch"))
        {
            Console.Error.WriteLine($"[wpf-nt] runtime {runtime.Root} ({runtime.PackageVersion}), .NET {dotnet.Path}, private root {root}");
            Console.Error.WriteLine($"[wpf-nt] add-ons: {(addOns.Count == 0 ? "none" : string.Join(", ", addOns.Select(a => $"{a.Name} ({a.Directory})")))}");
            Console.Error.WriteLine($"[wpf-nt] backend: {HostMachine.Backend(backend, runtime, out string why) ?? "Headless"} ({why})");
            foreach (string variable in environment.Keys.Where(k => k.StartsWith("WPFNT_", StringComparison.Ordinal) || k.StartsWith("DOTNET_", StringComparison.Ordinal) || k.StartsWith("COREHOST_", StringComparison.Ordinal) || k is "TMPDIR" or "XDG_RUNTIME_DIR").Order())
            {
                Console.Error.WriteLine($"[wpf-nt] {variable}={environment[variable]}");
            }

            Console.Error.WriteLine("[wpf-nt] exec " + string.Join(' ', command.Select(CheckReport.Quote)));
        }

        Console.Out.Flush();
        Console.Error.Flush();
        return Exec(command, environment);
    }

    /// <summary>
    /// Starts a WPF NT application (it carries WPF NT): as it is, its apphost or dotnet App.dll, with the variables of
    /// the options; on Unix in this process's place, elsewhere as a child whose exit code is returned.
    /// </summary>
    private static int RunWpfNtApplication(Options options, AppTarget target)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            environment[(string)entry.Key] = (string?)entry.Value ?? "";
        }

        if (options.Backend is not null)
        {
            environment["WPFNT_PLATFORM"] = options.Backend;
        }

        if (options.Theme is not null)
        {
            environment["WPFNT_THEME"] = options.Theme;
        }

        if (options.Mcp is not null)
        {
            environment["WPF_NT_MCP"] = options.Mcp;
        }

        if (options.Hooks.Count > 0)
        {
            string hooks = string.Join(Path.PathSeparator, options.Hooks);
            environment["DOTNET_STARTUP_HOOKS"] = environment.TryGetValue("DOTNET_STARTUP_HOOKS", out string? existing) && existing.Length > 0 ? existing + Path.PathSeparator + hooks : hooks;
        }

        foreach (string variable in options.Traces.SelectMany(t => s_traces[t]))
        {
            environment[variable] = "1";
        }

        if (options.TraceFile is not null)
        {
            environment["WPFNT_TRACE_FILE"] = options.TraceFile;
        }

        List<string> command = Mcp.McpLauncher.Command(options.App!, target.EntryAssembly!);
        var probe = new System.Diagnostics.ProcessStartInfo { FileName = command[0] };
        Mcp.McpLauncher.GiveDotnetRoot(probe);
        if (probe.Environment.TryGetValue("DOTNET_ROOT", out string? root) && root is not null)
        {
            environment["DOTNET_ROOT"] = root;
        }

        command.AddRange(options.AppArguments);
        command.AddRange(options.ScriptOptions);
        if (options.Trace("launch"))
        {
            Console.Error.WriteLine("[wpf-nt] a WPF NT application: started as it is");
            Console.Error.WriteLine("[wpf-nt] exec " + string.Join(' ', command.Select(CheckReport.Quote)));
        }

        Console.Out.Flush();
        Console.Error.Flush();
        if (!OperatingSystem.IsWindows())
        {
            if (!Path.IsPathRooted(command[0]))
            {
                command[0] = FindOnPath(command[0]) ?? command[0];
            }

            return Exec(command, environment);
        }

        var start = new System.Diagnostics.ProcessStartInfo { FileName = command[0], UseShellExecute = false };
        foreach (string argument in command.Skip(1))
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach ((string key, string value) in environment)
        {
            start.Environment[key] = value;
        }

        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start) ?? throw new RunnerException($"cannot start {command[0]}");
        process.WaitForExit();
        return process.ExitCode;
    }

    private static string? FindOnPath(string name)
    {
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(folder, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern unsafe int execve(byte* path, byte** argv, byte** envp);

    // The application takes this process's place (its process id, terminal and signals), as with "exec" in a shell.
    private static unsafe int Exec(List<string> command, Dictionary<string, string> environment)
    {
        static byte** Vector(IEnumerable<string> strings)
        {
            string[] array = strings.ToArray();
            byte** vector = (byte**)NativeMemory.AllocZeroed((nuint)(array.Length + 1), (nuint)sizeof(byte*));
            for (int i = 0; i < array.Length; i++)
            {
                vector[i] = (byte*)Marshal.StringToCoTaskMemUTF8(array[i]);
            }

            return vector;
        }

        byte** argv = Vector(command);
        execve(argv[0], argv, Vector(environment.Select(e => e.Key + "=" + e.Value)));
        int error = Marshal.GetLastPInvokeError();
        throw new RunnerException($"cannot start {command[0]}: {Marshal.GetPInvokeErrorMessage(error)} (errno {error})");
    }
}
