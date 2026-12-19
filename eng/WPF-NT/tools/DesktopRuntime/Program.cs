// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Writes the host files of a WPF NT desktop runtime folder (shared/Microsoft.WindowsDesktop.App/<version>), the
// stand-in for Microsoft's Windows Desktop runtime that unmodified WPF applications run on (docs/COMPATIBILITY.md):
//
//   DesktopRuntime <framework dir> <rid> <version> <Microsoft.NETCore.App version>
//   DesktopRuntime --addon <add-on dir> <name> <version> <architecture> <source> <description>
//
// The second form writes the manifest of an add-on (wpf-nt-addon.json): a folder of assemblies that wpf-nt adds to
// the framework when it makes an application's private .NET root (docs/RUNNER.md, "Windows Forms add-on"). It lists
// every assembly with the versions the merged deps.json needs.
//
// - Microsoft.WindowsDesktop.App.deps.json: hostfxr only lists a framework version that has it. Every assembly is in
//   it with its assembly and file version: when two frameworks have an assembly of the same name, the host keeps the
//   higher version, and WPF NT's WindowsBase (4.0.0.0 in Microsoft.NETCore.App, a facade) must win.
// - Microsoft.WindowsDesktop.App.runtimeconfig.json: the framework depends on Microsoft.NETCore.App (rolling forward
//   to a newer major version, so the runtime follows the .NET the machine has) and names WpfNt.Win32Compat as a startup
//   hook (STARTUP_HOOKS, by assembly name: it is on the framework's assembly list), so the Win32 compatibility layer is
//   installed in every application that runs on this framework.
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length == 7 && args[0] == "--addon")
{
    string addOnDir = Path.GetFullPath(args[1]);
    var addOnRuntime = new JsonObject();
    foreach (string file in Directory.GetFiles(addOnDir, "*.dll").OrderBy(f => f, StringComparer.Ordinal))
    {
        if (AssemblyVersion(file) is { } addOnAssemblyVersion)
        {
            string addOnFileVersion = FileVersionInfo.GetVersionInfo(file).FileVersion is { Length: > 0 } v ? v.Split(' ')[0] : addOnAssemblyVersion;
            addOnRuntime[Path.GetFileName(file)] = new JsonObject { ["assemblyVersion"] = addOnAssemblyVersion, ["fileVersion"] = addOnFileVersion };
        }
    }

    var manifest = new JsonObject
    {
        ["name"] = args[2],
        ["version"] = args[3],
        ["architecture"] = args[4],
        ["source"] = args[5],
        ["description"] = args[6],
        ["runtime"] = addOnRuntime,
        ["native"] = new JsonObject(),
    };
    File.WriteAllText(Path.Combine(addOnDir, "wpf-nt-addon.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    Console.WriteLine($"DesktopRuntime: add-on {args[2]} in {addOnDir}: {addOnRuntime.Count} assemblies");
    return 0;
}

if (args.Length != 4)
{
    Console.Error.WriteLine("usage: DesktopRuntime <framework dir> <rid> <version> <Microsoft.NETCore.App version>");
    Console.Error.WriteLine("       DesktopRuntime --addon <add-on dir> <name> <version> <architecture> <source> <description>");
    return 2;
}

string dir = Path.GetFullPath(args[0]);
string rid = args[1];
string version = args[2];
string netCoreVersion = args[3];
const string Name = "Microsoft.WindowsDesktop.App";
string tfm = $"net{netCoreVersion.Split('.')[0]}.0";
string target = $".NETCoreApp,Version=v{netCoreVersion.Split('.')[0]}.0";

var runtime = new JsonObject();
var native = new JsonObject();
int assemblies = 0;
foreach (string file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
{
    string name = Path.GetFileName(file);
    if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && AssemblyVersion(file) is { } assemblyVersion)
    {
        string fileVersion = FileVersionInfo.GetVersionInfo(file).FileVersion is { Length: > 0 } fv ? fv.Split(' ')[0] : assemblyVersion;
        runtime[name] = new JsonObject { ["assemblyVersion"] = assemblyVersion, ["fileVersion"] = fileVersion };
        assemblies++;
    }
    else if (name.EndsWith(".so", StringComparison.Ordinal) || name.Contains(".so.", StringComparison.Ordinal) || name.EndsWith(".dylib", StringComparison.Ordinal))
    {
        native[name] = new JsonObject();
    }
}

string package = $"{Name}.Runtime.{rid}/{version}";
var deps = new JsonObject
{
    ["runtimeTarget"] = new JsonObject { ["name"] = $"{target}/{rid}", ["signature"] = "" },
    ["compilationOptions"] = new JsonObject(),
    ["targets"] = new JsonObject
    {
        [target] = new JsonObject(),
        [$"{target}/{rid}"] = new JsonObject { [package] = new JsonObject { ["runtime"] = runtime, ["native"] = native } },
    },
    ["libraries"] = new JsonObject { [package] = new JsonObject { ["type"] = "package", ["serviceable"] = false, ["sha512"] = "" } },
};

var config = new JsonObject
{
    ["runtimeOptions"] = new JsonObject
    {
        ["tfm"] = tfm,
        ["rollForward"] = "Major",
        ["framework"] = new JsonObject { ["name"] = "Microsoft.NETCore.App", ["version"] = netCoreVersion },
        ["configProperties"] = new JsonObject
        {
            ["STARTUP_HOOKS"] = "WpfNt.Win32Compat",

            // A window without Width and Height gets Win32's default size (three quarters of the work area), as the
            // applications were written for, instead of WPF NT's 800 x 600 (PlatformWindowHost.DefaultSize).
            ["WpfNt.Window.DefaultSizeFromWorkArea"] = true,
        },
    },
};

var options = new JsonSerializerOptions { WriteIndented = true };
File.WriteAllText(Path.Combine(dir, $"{Name}.deps.json"), deps.ToJsonString(options) + "\n");
File.WriteAllText(Path.Combine(dir, $"{Name}.runtimeconfig.json"), config.ToJsonString(options) + "\n");
Console.WriteLine($"DesktopRuntime: {dir}: {assemblies} assemblies, {native.Count} native libraries");
return 0;

// The assembly version of a managed assembly, or null for other files.
static string? AssemblyVersion(string file)
{
    try
    {
        using var stream = File.OpenRead(file);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            return null;
        }

        MetadataReader reader = pe.GetMetadataReader();
        return reader.IsAssembly ? reader.GetAssemblyDefinition().Version.ToString() : null;
    }
    catch (BadImageFormatException)
    {
        return null;
    }
}
