// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfNt.Runner;

/// <summary>An error wpf-nt reports to the user and ends with: a message, not a stack trace.</summary>
internal sealed class RunnerException(string message, int exitCode = ExitCodes.Environment) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

internal static class ExitCodes
{
    /// <summary>Wrong command line.</summary>
    public const int Usage = 2;

    /// <summary>A step of a script (wpf-nt mcp run) failed.</summary>
    public const int ScriptFailed = 3;

    /// <summary>Something the machine lacks: the desktop runtime, a .NET runtime, a display.</summary>
    public const int Environment = 125;

    /// <summary>The application is of a kind wpf-nt does not run (.NET Framework, self-contained, native).</summary>
    public const int CannotRun = 126;

    /// <summary>The application was not found.</summary>
    public const int NotFound = 127;
}

/// <summary>An add-on: more assemblies for the framework, in a folder with a <c>wpf-nt-addon.json</c>.</summary>
internal sealed class AddOn
{
    public const string ManifestName = "wpf-nt-addon.json";

    public required string Directory { get; init; }

    public required string Name { get; init; }

    public string? Version { get; init; }

    public string? Architecture { get; init; }

    public string? Source { get; init; }

    public string? Description { get; init; }

    /// <summary>File name to its deps.json entry (assemblyVersion, fileVersion).</summary>
    public required JsonObject Runtime { get; init; }

    public required JsonObject Native { get; init; }

    public DateTime Stamp { get; init; }

    public static AddOn? Read(string directory)
    {
        string manifest = Path.Combine(directory, ManifestName);
        if (!File.Exists(manifest))
        {
            return null;
        }

        try
        {
            JsonNode? node = JsonNode.Parse(File.ReadAllText(manifest));
            if (node is not JsonObject json || json["name"]?.GetValue<string>() is not { Length: > 0 } name)
            {
                return null;
            }

            return new AddOn
            {
                Directory = directory,
                Name = name,
                Version = json["version"]?.GetValue<string>(),
                Architecture = json["architecture"]?.GetValue<string>(),
                Source = json["source"]?.GetValue<string>(),
                Description = json["description"]?.GetValue<string>(),
                Runtime = json["runtime"] as JsonObject ?? [],
                Native = json["native"] as JsonObject ?? [],
                Stamp = File.GetLastWriteTimeUtc(manifest),
            };
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// The WPF NT desktop runtime this runner starts applications on: a folder with
/// <c>shared/Microsoft.WindowsDesktop.App/&lt;version&gt;/</c> (and <c>wpf-nt.json</c>, <c>addons/</c>). In the .NET
/// tool, one such folder per processor, <c>desktop-runtime/&lt;x64|arm64&gt;/</c>, holds the framework files its
/// RIDs share, and a folder per operating system in it, <c>&lt;linux|osx&gt;/</c>, the rest: its own
/// <c>wpf-nt.json</c> and <c>shared/Microsoft.WindowsDesktop.App/&lt;version&gt;/</c> with the framework's deps.json,
/// the platform backend and the native library of the Win32 compatibility layer (eng/WPF-NT/pack-runner.sh).
/// </summary>
internal sealed class DesktopRuntime
{
    public required string Root { get; init; }

    /// <summary>The framework's version (the folder's name; 10.0.15).</summary>
    public required string FrameworkVersion { get; init; }

    public string FrameworkDirectory => Path.Combine(Root, "shared", AppInspector.DesktopFramework, FrameworkVersion);

    /// <summary>The .NET tool's folder of this operating system (<c>&lt;Root&gt;/linux</c>, <c>&lt;Root&gt;/osx</c>); null elsewhere.</summary>
    public string? SystemDirectory { get; init; }

    /// <summary>The framework files of this operating system, which complete <see cref="FrameworkDirectory"/> (the .NET tool); null elsewhere.</summary>
    public string? SystemFrameworkDirectory => SystemDirectory is null ? null : Path.Combine(SystemDirectory, "shared", AppInspector.DesktopFramework, FrameworkVersion);

    /// <summary>The framework's deps.json: of this operating system in the .NET tool.</summary>
    public string DepsFile => FrameworkFile(AppInspector.DesktopFramework + ".deps.json");

    public string? PackageVersion { get; init; }

    public string? Rid { get; init; }

    public string? Commit { get; init; }

    public string? Base { get; init; }

    public string Architecture => Rid is { } rid && rid.Contains('-') ? rid[(rid.LastIndexOf('-') + 1)..] : RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    public bool Has(string file) => File.Exists(FrameworkFile(file));

    /// <summary>A file of the framework: of this operating system's folder when it has it (the .NET tool).</summary>
    public string FrameworkFile(string file) =>
        SystemFrameworkDirectory is { } system && File.Exists(Path.Combine(system, file)) ? Path.Combine(system, file) : Path.Combine(FrameworkDirectory, file);

    /// <summary>The framework's files by name: the shared ones, and this operating system's (the .NET tool).</summary>
    public SortedDictionary<string, string> FrameworkFiles()
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string directory in SystemFrameworkDirectory is { } system ? [FrameworkDirectory, system] : new[] { FrameworkDirectory })
        {
            foreach (string file in Directory.GetFiles(directory))
            {
                files[Path.GetFileName(file)] = file;
            }
        }

        return files;
    }

    /// <summary>The version of this runner (the WPF-NT package version it was released with).</summary>
    public static string RunnerVersion { get; } =
        typeof(DesktopRuntime).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "WpfNtRunnerVersion")?.Value ?? "0.0.0";

    /// <summary>
    /// Finds the runtime: <c>--runtime</c> or <c>WPFNT_RUNTIME</c>, else next to the runner:
    /// <c>desktop-runtime/&lt;processor&gt;/</c> beside the program (the .NET tool), or two folders up (the archive:
    /// <c>lib/wpf-nt/wpf-nt.dll</c>).
    /// </summary>
    public static DesktopRuntime Find(string? requested)
    {
        requested ??= Environment.GetEnvironmentVariable("WPFNT_RUNTIME") is { Length: > 0 } env ? env : null;
        string here = AppContext.BaseDirectory;
        string tool = Path.Combine(here, "desktop-runtime");
        string[] candidates = requested is not null
            ? [requested]
            : [Path.Combine(tool, HostMachine.Processor), Path.GetFullPath(Path.Combine(here, "..", "..")), here];
        foreach (string candidate in candidates)
        {
            if (TryOpen(Path.GetFullPath(candidate)) is { } runtime)
            {
                return runtime;
            }
        }

        if (requested is null && Directory.Exists(tool))
        {
            string[] rids = Directory.GetDirectories(tool)
                .SelectMany(p => Directory.GetDirectories(p).Where(s => File.Exists(Path.Combine(s, "wpf-nt.json"))).Select(s => Path.GetFileName(s) + "-" + Path.GetFileName(p)))
                .Order(StringComparer.Ordinal).ToArray();
            throw new RunnerException($"this wpf-nt has no WPF NT desktop runtime for {HostMachine.Rid} ({tool} has one for {(rids.Length > 0 ? string.Join(", ", rids) : "no RID")}).");
        }

        throw new RunnerException(requested is not null
            ? $"{requested} is not a WPF NT desktop runtime (no shared/{AppInspector.DesktopFramework}/<version>/PresentationFramework.dll in it)."
            : $"the WPF NT desktop runtime was not found next to wpf-nt ({here}): the installation is incomplete. Install wpf-nt again, or name a runtime with --runtime <folder> (WPFNT_RUNTIME).");
    }

    private static DesktopRuntime? TryOpen(string root)
    {
        // The .NET tool's folder of a processor: the runtime needs its folder of this operating system.
        string system = Path.Combine(root, HostMachine.Os);
        bool perSystem = Directory.Exists(Path.Combine(root, "linux")) || Directory.Exists(Path.Combine(root, "osx"));
        if (perSystem && !File.Exists(Path.Combine(system, "wpf-nt.json")))
        {
            return null;
        }

        string frameworks = Path.Combine(root, "shared", AppInspector.DesktopFramework);
        if (!Directory.Exists(frameworks))
        {
            return null;
        }

        // The real version folder (other versions of an installed runtime are links to it), the highest one.
        string? version = Directory.GetDirectories(frameworks)
            .Where(d => new DirectoryInfo(d).LinkTarget is null && File.Exists(Path.Combine(d, "PresentationFramework.dll")))
            .Select(Path.GetFileName)
            .OrderByDescending(v => System.Version.TryParse(v, out Version? parsed) ? parsed : new Version(0, 0))
            .FirstOrDefault();
        if (version is null)
        {
            return null;
        }

        string? package = null, rid = null, commit = null, wpf = null;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path.Combine(perSystem ? system : root, "wpf-nt.json"))) is JsonObject json)
            {
                package = json["version"]?.GetValue<string>();
                rid = json["rid"]?.GetValue<string>();
                commit = json["commit"]?.GetValue<string>();
                wpf = json["base"]?.GetValue<string>();
            }
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException)
        {
        }

        return new DesktopRuntime
        {
            Root = root, SystemDirectory = perSystem ? system : null, FrameworkVersion = version, PackageVersion = package, Rid = rid, Commit = commit, Base = wpf,
        };
    }

    /// <summary>
    /// The add-ons in effect: every folder with a manifest under the runtime's <c>addons/</c> and under
    /// <c>$XDG_DATA_HOME/wpf-nt/addons/</c> (the user's; for a runtime that is replaced on update, as the .NET
    /// tool's), plus the folders named by <c>--addon</c> or <c>WPFNT_ADDONS</c>. One per name; the first found wins.
    /// </summary>
    public List<AddOn> FindAddOns(IEnumerable<string> requested, bool winForms, List<string>? ignored = null)
    {
        var result = new List<AddOn>();
        var folders = new List<string>(requested);
        if (Environment.GetEnvironmentVariable("WPFNT_ADDONS") is { Length: > 0 } env)
        {
            folders.AddRange(env.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        }

        foreach (string parent in new[] { Path.Combine(Root, "addons"), Path.Combine(Paths.DataHome, "addons") })
        {
            if (Directory.Exists(parent))
            {
                folders.AddRange(Directory.GetDirectories(parent).OrderBy(d => d, StringComparer.Ordinal));
            }
        }

        foreach (string folder in folders)
        {
            if (AddOn.Read(Path.GetFullPath(folder)) is not { } addOn)
            {
                if (requested.Contains(folder))
                {
                    throw new RunnerException($"{folder} is not a wpf-nt add-on (no {AddOn.ManifestName} in it).");
                }

                continue;
            }

            if (result.Any(a => a.Name == addOn.Name) || (!winForms && addOn.Name == "winforms"))
            {
                continue;
            }

            if (addOn.Architecture is { Length: > 0 } architecture && !string.Equals(architecture, Architecture, StringComparison.OrdinalIgnoreCase))
            {
                ignored?.Add($"the add-on {addOn.Name} in {addOn.Directory} is built for {architecture}, this runtime is {Architecture}: not used");
                continue;
            }

            result.Add(addOn);
        }

        return result;
    }
}

internal static class Paths
{
    private static string Home => Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home ? home : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string Xdg(string variable, params string[] fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value && Path.IsPathRooted(value) ? value : Path.Combine([Home, .. fallback]);

    /// <summary><c>$XDG_CACHE_HOME/wpf-nt</c> (<c>~/.cache/wpf-nt</c>): the private .NET roots.</summary>
    public static string CacheHome => Path.Combine(Xdg("XDG_CACHE_HOME", ".cache"), "wpf-nt");

    /// <summary><c>$XDG_DATA_HOME/wpf-nt</c> (<c>~/.local/share/wpf-nt</c>): where install.sh installs, and the user's add-ons.</summary>
    public static string DataHome => Path.Combine(Xdg("XDG_DATA_HOME", ".local", "share"), "wpf-nt");

    /// <summary>The emulated registry's file (WpfNt.Registry: <c>WPFNT_REGISTRY_FILE</c>, else <c>$XDG_CONFIG_HOME/wpfnt/registry.json</c>).</summary>
    public static string RegistryFile =>
        Environment.GetEnvironmentVariable("WPFNT_REGISTRY_FILE") is { Length: > 0 } file ? file : Path.Combine(Xdg("XDG_CONFIG_HOME", ".config"), "wpfnt", "registry.json");
}

/// <summary>A .NET installation (a folder with <c>dotnet</c> and <c>shared/Microsoft.NETCore.App</c>).</summary>
internal sealed class DotnetRoot
{
    public const string OverlayStamp = ".wpf-nt-root";

    public const string InstallHelp =
        "Install the .NET 10 runtime (the plain \".NET Runtime\" is enough: no SDK, no ASP.NET Core):\n" +
        "  Debian, Ubuntu:   sudo apt install dotnet-runtime-10.0\n" +
        "  Fedora, RHEL:     sudo dnf install dotnet-runtime-10.0\n" +
        "  macOS:            brew install dotnet    (or the installer from https://dotnet.microsoft.com/download/dotnet/10.0)\n" +
        "  any, per user:    curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime dotnet\n" +
        "                    (installs into ~/.dotnet, where wpf-nt looks too)\n" +
        "or name an installation with --dotnet-root <folder> (or DOTNET_ROOT).";

    public required string Path { get; init; }

    public required string How { get; init; }

    public string Host => System.IO.Path.Combine(Path, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");

    public string CoreDirectory => System.IO.Path.Combine(Path, "shared", AppInspector.CoreFramework);

    /// <summary>The versions of a shared framework in this installation, ascending.</summary>
    public List<string> Versions(string framework = AppInspector.CoreFramework)
    {
        string directory = System.IO.Path.Combine(Path, "shared", framework);
        return !Directory.Exists(directory)
            ? []
            : Directory.GetDirectories(directory).Select(d => System.IO.Path.GetFileName(d)!)
                .OrderBy(v => Version.TryParse(v.Split('-')[0], out Version? parsed) ? parsed : new Version(0, 0)).ToList();
    }

    public List<string> Frameworks()
    {
        string directory = System.IO.Path.Combine(Path, "shared");
        return !Directory.Exists(directory) ? [] : Directory.GetDirectories(directory).Select(d => System.IO.Path.GetFileName(d)!).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    public int HighestMajor => Versions().Select(AppInspector.Major).DefaultIfEmpty(0).Max();

    /// <summary>
    /// The installation applications run on: <c>--dotnet-root</c>, else the one this runner itself runs on (the script
    /// wpf-nt of the archive chose it: DOTNET_ROOT, the dotnet on the PATH, ~/.dotnet, the system's folders; the .NET
    /// tool's launcher chose it the same way .NET tools do).
    /// </summary>
    public static DotnetRoot Find(string? requested)
    {
        if (requested is not null)
        {
            string full = System.IO.Path.GetFullPath(requested);
            var root = new DotnetRoot { Path = RealRoot(full), How = "--dotnet-root" };
            if (!File.Exists(root.Host))
            {
                throw new RunnerException($"{requested} is not a .NET installation (no dotnet in it).\n{InstallHelp}");
            }

            return root.Checked();
        }

        string runtime = RuntimeEnvironment.GetRuntimeDirectory();
        string own = System.IO.Path.GetFullPath(System.IO.Path.Combine(runtime, "..", "..", ".."));
        return new DotnetRoot { Path = RealRoot(own), How = "the .NET that runs wpf-nt" }.Checked();
    }

    private DotnetRoot Checked()
    {
        if (HighestMajor < AppInspector.HighestMajor)
        {
            List<string> versions = Versions();
            throw new RunnerException(
                $"{Path} has no .NET {AppInspector.HighestMajor} (or later) runtime" + (versions.Count > 0 ? $" (it has {string.Join(", ", versions)})" : "") + ".\n" +
                $"The WPF NT desktop runtime needs {AppInspector.CoreFramework} {AppInspector.HighestMajor}.0 or later, also for applications built for .NET 6 to 9.\n{InstallHelp}");
        }

        return this;
    }

    // A private root made by wpf-nt (an application started by wpf-nt that starts wpf-nt) names the installation it was made from.
    private static string RealRoot(string root)
    {
        string stamp = System.IO.Path.Combine(root, OverlayStamp);
        if (File.Exists(stamp))
        {
            foreach (string line in File.ReadAllLines(stamp))
            {
                if (line.StartsWith("dotnet=", StringComparison.Ordinal) && Directory.Exists(line[7..]))
                {
                    return line[7..];
                }
            }
        }

        return root;
    }
}

/// <summary>
/// The private .NET root an application runs in (<c>~/.cache/wpf-nt/dotnet-&lt;key&gt;</c>): a copy of the
/// <c>dotnet</c> host and <c>host/</c> (the host finds <c>shared/</c> next to its own executable), links to the
/// installation's shared frameworks, and <c>shared/Microsoft.WindowsDesktop.App/&lt;version&gt;</c>: a link to the
/// desktop runtime's framework folder, or, with add-ons, a folder of links to its files and the add-ons' with a merged
/// deps.json. The same framework answers as 6.0.99 to 9.0.99 (links), for applications built for .NET 6 to 9.
/// Neither the .NET installation nor the desktop runtime is changed.
/// </summary>
internal static class PrivateRoot
{
    public static readonly string[] OlderVersions = ["6.0.99", "7.0.99", "8.0.99", "9.0.99"];

    public static string Ensure(DotnetRoot dotnet, DesktopRuntime runtime, List<AddOn> addOns)
    {
        if (!Directory.Exists(dotnet.CoreDirectory))
        {
            throw new RunnerException($"{dotnet.Path} has no {AppInspector.CoreFramework}.\n{DotnetRoot.InstallHelp}");
        }

        // "2": the layout of the root (relative links for 6.0.99 to 9.0.99; roots made before had broken ones).
        var key = new StringBuilder("2|");
        key.Append(dotnet.Path).Append('|').Append(runtime.FrameworkDirectory).Append('|').Append(runtime.SystemDirectory).Append('|').Append(DesktopRuntime.RunnerVersion).Append('|');
        key.AppendJoin(',', dotnet.Frameworks().SelectMany(f => dotnet.Versions(f).Select(v => f + "/" + v))).Append('|');
        string fxr = Path.Combine(dotnet.Path, "host", "fxr");
        string[] hosts = Directory.Exists(fxr) ? Directory.GetDirectories(fxr).Select(d => Path.GetFileName(d)).Order().ToArray() : [];
        key.AppendJoin(',', hosts).Append('|');
        key.Append(File.GetLastWriteTimeUtc(runtime.DepsFile).Ticks);
        foreach (AddOn addOn in addOns)
        {
            key.Append('|').Append(addOn.Directory).Append('@').Append(addOn.Stamp.Ticks);
        }

        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())))[..16].ToLowerInvariant();
        string cache = Paths.CacheHome;
        string root = Path.Combine(cache, "dotnet-" + hash);
        if (File.Exists(Path.Combine(root, DotnetRoot.OverlayStamp)))
        {
            return root;
        }

        try
        {
            Directory.CreateDirectory(cache);
            string temp = Path.Combine(cache, $".dotnet-{Environment.ProcessId}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(temp);
            File.Copy(dotnet.Host, Path.Combine(temp, Path.GetFileName(dotnet.Host)));
            CopyDirectory(Path.Combine(dotnet.Path, "host"), Path.Combine(temp, "host"));
            string shared = Path.Combine(temp, "shared");
            Directory.CreateDirectory(shared);
            foreach (string framework in dotnet.Frameworks())
            {
                if (framework != AppInspector.DesktopFramework)
                {
                    Directory.CreateSymbolicLink(Path.Combine(shared, framework), Path.Combine(dotnet.Path, "shared", framework));
                }
            }

            string desktop = Path.Combine(shared, AppInspector.DesktopFramework);
            Directory.CreateDirectory(desktop);
            WriteFramework(runtime, addOns, desktop, copy: false);
            File.WriteAllText(
                Path.Combine(temp, DotnetRoot.OverlayStamp),
                $"dotnet={dotnet.Path}\nruntime={runtime.Root}\nrunner={DesktopRuntime.RunnerVersion}\n" + string.Concat(addOns.Select(a => $"addon={a.Directory}\n")));
            try
            {
                Directory.Move(temp, root);
            }
            catch (IOException) when (File.Exists(Path.Combine(root, DotnetRoot.OverlayStamp)))
            {
                Directory.Delete(temp, recursive: true);   // another wpf-nt made the root first
            }

            return root;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RunnerException($"cannot make the private .NET root in {cache}: {e.Message}\n(XDG_CACHE_HOME names another place for it.)");
        }
    }

    /// <summary>
    /// Writes <c>&lt;destination&gt;/&lt;version&gt;</c> (the framework with the add-ons) and the 6.0.99 to 9.0.99
    /// links to it: links into the runtime (the private root), or copies (<c>wpf-nt --install</c>). The framework of
    /// the .NET tool, in two folders (the shared files and this operating system's), is a folder of links too.
    /// </summary>
    public static void WriteFramework(DesktopRuntime runtime, List<AddOn> addOns, string destination, bool copy)
    {
        string source = runtime.FrameworkDirectory;
        string target = Path.Combine(destination, runtime.FrameworkVersion);
        if (addOns.Count == 0 && !copy && runtime.SystemDirectory is null)
        {
            Directory.CreateSymbolicLink(target, source);
        }
        else
        {
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.CreateDirectory(target);
            string depsName = AppInspector.DesktopFramework + ".deps.json";
            SortedDictionary<string, string> files = runtime.FrameworkFiles();
            JsonNode deps = JsonNode.Parse(File.ReadAllText(runtime.DepsFile))!;
            JsonObject package = FrameworkPackage(deps);
            JsonObject runtimeFiles = package["runtime"] as JsonObject ?? [];
            JsonObject nativeFiles = package["native"] as JsonObject ?? [];
            package["runtime"] = runtimeFiles;
            package["native"] = nativeFiles;
            foreach (AddOn addOn in addOns)
            {
                // An add-on's assembly replaces the runtime's of the same name (Windows Forms brings System.Drawing.Common
                // as a facade to System.Drawing.Managed).
                foreach ((string name, JsonNode? entry) in addOn.Runtime)
                {
                    files[name] = Path.Combine(addOn.Directory, name);
                    runtimeFiles[name] = entry?.DeepClone();
                }

                foreach ((string name, JsonNode? entry) in addOn.Native)
                {
                    files[name] = Path.Combine(addOn.Directory, name);
                    nativeFiles[name] = entry?.DeepClone() ?? new JsonObject();
                }
            }

            foreach ((string name, string file) in files)
            {
                if (name == depsName)
                {
                    continue;
                }

                if (!File.Exists(file))
                {
                    throw new RunnerException($"an add-on names {name}, which is not in its folder ({Path.GetDirectoryName(file)}): the add-on is incomplete.");
                }

                if (copy)
                {
                    File.Copy(file, Path.Combine(target, name));
                }
                else
                {
                    File.CreateSymbolicLink(Path.Combine(target, name), file);
                }
            }

            File.WriteAllText(Path.Combine(target, depsName), deps.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        foreach (string older in OlderVersions)
        {
            string link = Path.Combine(destination, older);
            if (older != runtime.FrameworkVersion)
            {
                if (new DirectoryInfo(link).LinkTarget is not null || File.Exists(link))
                {
                    File.Delete(link);
                }
                else if (Directory.Exists(link))
                {
                    Directory.Delete(link, recursive: true);
                }

                // Relative: the private root is made in a temporary folder and then renamed.
                Directory.CreateSymbolicLink(link, runtime.FrameworkVersion);
            }
        }
    }

    // targets[".NETCoreApp,Version=v10.0/<rid>"]["Microsoft.WindowsDesktop.App.Runtime.<rid>/<version>"] of the framework's deps.json.
    private static JsonObject FrameworkPackage(JsonNode deps)
    {
        if (deps["targets"] is JsonObject targets)
        {
            foreach ((string _, JsonNode? target) in targets)
            {
                if (target is JsonObject packages)
                {
                    foreach ((string _, JsonNode? package) in packages)
                    {
                        if (package is JsonObject found)
                        {
                            return found;
                        }
                    }
                }
            }
        }

        throw new RunnerException($"the desktop runtime's {AppInspector.DesktopFramework}.deps.json has no runtime target: the runtime is damaged.");
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }

        foreach (string directory in Directory.GetDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    /// <summary>Removes every private root (they are made again when needed). Returns how many.</summary>
    public static int Clear()
    {
        int count = 0;
        if (Directory.Exists(Paths.CacheHome))
        {
            foreach (string directory in Directory.GetDirectories(Paths.CacheHome, "*dotnet-*"))
            {
                Directory.Delete(directory, recursive: true);
                count++;
            }
        }

        return count;
    }
}
