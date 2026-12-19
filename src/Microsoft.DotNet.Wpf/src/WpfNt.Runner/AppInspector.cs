// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace WpfNt.Runner;

/// <summary>What kind of file or folder the user named.</summary>
internal enum AppKind
{
    /// <summary>A framework-dependent .NET application: what wpf-nt runs.</summary>
    FrameworkDependent,

    /// <summary>The file or folder does not exist.</summary>
    NotFound,

    /// <summary>A folder without an application wpf-nt recognizes (or with several).</summary>
    NoApplication,

    /// <summary>An assembly built for .NET Framework (4.x and earlier).</summary>
    NetFramework,

    /// <summary>A .NET application published with its own (Windows) runtime.</summary>
    SelfContained,

    /// <summary>A .NET application published as one file (the Windows apphost with the application inside).</summary>
    SingleFile,

    /// <summary>A Windows program that is not a .NET application.</summary>
    Native,

    /// <summary>A .NET assembly without a runtimeconfig.json (a library, or an application copied without it).</summary>
    NoRuntimeConfig,

    /// <summary>Not a PE file at all.</summary>
    NotAProgram,

    /// <summary>Built for a .NET later than the desktop runtime provides.</summary>
    TooNew,

    /// <summary>A .NET application whose main assembly is built for one processor, and not this machine's.</summary>
    OtherProcessor,
}

/// <summary>A P/Invoke declaration of an assembly.</summary>
internal sealed record PInvoke(string Library, string EntryPoint, string Method, bool ExactSpelling);

/// <summary>What the metadata of one PE file says (nothing of it is loaded or run).</summary>
internal sealed class PeFile
{
    public required string Path { get; init; }

    public bool IsPE { get; private set; }

    public bool IsManaged { get; private set; }

    public bool IsDll { get; private set; }

    public string? Name { get; private set; }

    public Version? Version { get; private set; }

    public string? InformationalVersion { get; private set; }

    public string? TargetFramework { get; private set; }

    public Machine Machine { get; private set; }

    /// <summary>
    /// The one processor the assembly loads on (<c>x64</c>, <c>x86</c>, <c>arm64</c>, <c>arm</c>), or null: any
    /// (AnyCPU). As .NET's assembly binder decides it: the PE machine, PE32 or PE32+, and the CLI header's flags; an
    /// assembly compiled ahead of time from one for any processor still counts as one for any processor.
    /// </summary>
    public string? Processor { get; private set; }

    /// <summary>
    /// The assembly carries code compiled ahead of time (ReadyToRun), for Windows: .NET refuses that code on another
    /// system instead of ignoring it, unless the assembly is on <c>DOTNET_ReadyToRunExcludeList</c>.
    /// </summary>
    public bool IsReadyToRun { get; private set; }

    public List<(string Name, Version Version)> References { get; } = [];

    public List<PInvoke> Imports { get; } = [];

    /// <summary>Not zero: the file is an apphost with a single-file bundle behind it.</summary>
    public long BundleOffset { get; private set; }

    public string FileName => System.IO.Path.GetFileName(Path);

    public static PeFile Read(string path, bool imports = true)
    {
        var file = new PeFile { Path = path };
        try
        {
            using FileStream stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (pe.PEHeaders.PEHeader is null)
            {
                return file;
            }

            file.IsPE = true;
            file.Machine = pe.PEHeaders.CoffHeader.Machine;
            file.IsDll = (pe.PEHeaders.CoffHeader.Characteristics & Characteristics.Dll) != 0;
            if (!pe.HasMetadata)
            {
                if (!file.IsDll)
                {
                    file.BundleOffset = FindBundle(path);
                }

                return file;
            }

            MetadataReader reader = pe.GetMetadataReader();
            file.IsManaged = true;
            ReadProcessor(file, pe);
            if (reader.IsAssembly)
            {
                AssemblyDefinition assembly = reader.GetAssemblyDefinition();
                file.Name = reader.GetString(assembly.Name);
                file.Version = assembly.Version;
                foreach (CustomAttributeHandle handle in assembly.GetCustomAttributes())
                {
                    CustomAttribute attribute = reader.GetCustomAttribute(handle);
                    switch (AttributeTypeName(reader, attribute))
                    {
                        case "TargetFrameworkAttribute": file.TargetFramework = FirstString(reader, attribute); break;
                        case "AssemblyInformationalVersionAttribute": file.InformationalVersion = FirstString(reader, attribute); break;
                    }
                }
            }

            foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
            {
                AssemblyReference reference = reader.GetAssemblyReference(handle);
                file.References.Add((reader.GetString(reference.Name), reference.Version));
            }

            if (imports)
            {
                foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
                {
                    MethodDefinition method = reader.GetMethodDefinition(handle);
                    if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0)
                    {
                        continue;
                    }

                    MethodImport import = method.GetImport();
                    if (import.Module.IsNil)
                    {
                        continue;
                    }

                    string library = reader.GetString(reader.GetModuleReference(import.Module).Name);
                    string methodName = reader.GetString(method.Name);
                    string entry = import.Name.IsNil ? methodName : reader.GetString(import.Name);
                    TypeDefinition type = reader.GetTypeDefinition(method.GetDeclaringType());
                    string typeName = reader.GetString(type.Name);
                    file.Imports.Add(new PInvoke(library, entry, $"{typeName}.{methodName}", (import.Attributes & MethodImportAttributes.ExactSpelling) != 0));
                }
            }
        }
        catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Not a PE file, or one this reader cannot read: what was found so far stands.
        }

        return file;
    }

    // "RTR\0": the signature of the ReadyToRun header the CLI header's ManagedNativeHeader directory points to
    // (dotnet/runtime, src/coreclr/inc/readytorun.h), followed by two 16-bit version numbers and the flags.
    private const uint ReadyToRunSignature = 0x00525452;
    private const uint ReadyToRunPlatformNeutralSource = 1;

    // What dotnet/runtime's binder does (AssemblyBinderCommon::TranslatePEToArchitectureType, with the kind and machine
    // PEDecoder::GetPEKindAndMachine gives it), checked against .NET 10 with assemblies of every kind.
    private static void ReadProcessor(PeFile file, PEReader pe)
    {
        CorHeader? cor = pe.PEHeaders.CorHeader;
        if (cor is null)
        {
            return;
        }

        bool neutralSource = false;
        DirectoryEntry native = cor.ManagedNativeHeaderDirectory;
        if (native.RelativeVirtualAddress != 0 && native.Size >= 12)
        {
            BlobReader header = pe.GetSectionData(native.RelativeVirtualAddress).GetReader();
            if (header.Length >= 12 && header.ReadUInt32() == ReadyToRunSignature)
            {
                file.IsReadyToRun = true;
                header.ReadUInt32();   // the major and minor version
                neutralSource = (header.ReadUInt32() & ReadyToRunPlatformNeutralSource) != 0;
            }
        }

        if (neutralSource)
        {
            return;
        }

        bool pe32Plus = pe.PEHeaders.PEHeader!.Magic == PEMagic.PE32Plus;
        bool required32 = (cor.Flags & CorFlags.Requires32Bit) != 0 && (cor.Flags & CorFlags.Prefers32Bit) == 0;
        file.Processor = file.Machine switch
        {
            Machine.Amd64 => "x64",
            Machine.Arm64 => "arm64",
            Machine.ArmThumb2 or Machine.Arm => "arm",
            // IL only, PE32, no "32-bit required" (or "32-bit preferred" with it): any processor.
            Machine.I386 => pe32Plus || required32 || (cor.Flags & CorFlags.ILOnly) == 0 ? "x86" : null,
            _ => null,
        };
    }

    private static string? AttributeTypeName(MetadataReader reader, CustomAttribute attribute)
    {
        switch (attribute.Constructor.Kind)
        {
            case HandleKind.MemberReference:
                EntityHandle parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                return parent.Kind == HandleKind.TypeReference ? reader.GetString(reader.GetTypeReference((TypeReferenceHandle)parent).Name) : null;
            case HandleKind.MethodDefinition:
                TypeDefinitionHandle type = reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
                return reader.GetString(reader.GetTypeDefinition(type).Name);
            default:
                return null;
        }
    }

    // The first constructor argument of an attribute whose first parameter is a string.
    private static string? FirstString(MetadataReader reader, CustomAttribute attribute)
    {
        BlobReader blob = reader.GetBlobReader(attribute.Value);
        return blob.Length >= 3 && blob.ReadUInt16() == 1 ? blob.ReadSerializedString() : null;
    }

    // An apphost holds a marker: eight bytes (the offset of the bundle's header, zero when there is no bundle) followed
    // by a 32-byte signature (dotnet/runtime, src/native/corehost/apphost/bundle_marker.cpp).
    private static ReadOnlySpan<byte> BundleSignature =>
    [
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
    ];

    private static long FindBundle(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            byte[] head = new byte[(int)Math.Min(stream.Length, 4 * 1024 * 1024)];
            stream.ReadExactly(head);
            int at = head.AsSpan().IndexOf(BundleSignature);
            return at >= 8 ? BitConverter.ToInt64(head, at - 8) : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}

/// <summary>The application the user named: its entry assembly, its runtimeconfig, and whether wpf-nt can run it.</summary>
internal sealed class AppTarget
{
    public required string Input { get; init; }

    public AppKind Kind { get; set; }

    /// <summary>The assembly <c>dotnet</c> runs (for <see cref="AppKind.FrameworkDependent"/>).</summary>
    public string? EntryAssembly { get; set; }

    public string? RuntimeConfig { get; set; }

    public PeFile? Entry { get; set; }

    public string? Tfm { get; set; }

    public string? RollForward { get; set; }

    public List<(string Name, string Version)> Frameworks { get; } = [];

    public bool IncludedFrameworks { get; set; }

    /// <summary>One or more lines for the user: why the application cannot run, and what to do.</summary>
    public string? Problem { get; set; }

    /// <summary>Things worth knowing that do not stop the application.</summary>
    public List<string> Notes { get; } = [];

    public string Directory => Path.GetDirectoryName(EntryAssembly ?? Path.GetFullPath(Input)) ?? ".";

    public bool AsksFor(string framework) => Frameworks.Any(f => string.Equals(f.Name, framework, StringComparison.OrdinalIgnoreCase));

    /// <summary>The exit code of wpf-nt for an application of this kind that it does not run.</summary>
    public int ExitCode => Kind switch
    {
        AppKind.NotFound => ExitCodes.NotFound,
        _ => ExitCodes.CannotRun,
    };
}

internal static class AppInspector
{
    public const string DesktopFramework = "Microsoft.WindowsDesktop.App";
    public const string CoreFramework = "Microsoft.NETCore.App";

    /// <summary>The highest major version of the frameworks the desktop runtime answers for.</summary>
    public const int HighestMajor = 10;

    private static string Os => OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "this system" : "Linux";

    /// <summary>
    /// Finds the application a path names: a folder (the assembly whose runtimeconfig.json asks for
    /// Microsoft.WindowsDesktop.App), <c>App.exe</c> (the Windows apphost: <c>App.dll</c> next to it runs), or
    /// <c>App.dll</c>; and says what it is.
    /// </summary>
    public static AppTarget Resolve(string input, string? runtimeConfig)
    {
        var target = new AppTarget { Input = input };
        string path = Path.GetFullPath(input);
        if (System.IO.Directory.Exists(path))
        {
            string? found = FindInFolder(path, target);
            if (found is null)
            {
                return target;
            }

            path = found;
        }
        else if (!File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(path, ".dll")))
        {
            // An application built on Linux or macOS has no App.exe; the name still says which application is meant.
            path = Path.ChangeExtension(path, ".dll");
        }
        else if (!File.Exists(path))
        {
            target.Kind = AppKind.NotFound;
            target.Problem = $"{input}: no such file or folder.";
            return target;
        }

        // App.exe of a .NET application is the Windows apphost, a native Windows program that starts App.dll.
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(path, ".dll")))
        {
            PeFile exe = PeFile.Read(path, imports: false);
            if (!exe.IsManaged)
            {
                target.Notes.Add($"{Path.GetFileName(path)} is the Windows launcher (apphost) of the application: {Path.GetFileName(Path.ChangeExtension(path, ".dll"))} runs instead.");
                path = Path.ChangeExtension(path, ".dll");
            }
        }

        PeFile entry = PeFile.Read(path, imports: false);
        target.Entry = entry;
        string name = Path.GetFileName(path);
        if (!entry.IsPE)
        {
            target.Kind = AppKind.NotAProgram;
            target.Problem = $"{name} is not a .NET assembly (not a PE file). wpf-nt runs the .dll or .exe of a .NET application built for Windows.";
            return target;
        }

        if (!entry.IsManaged)
        {
            if (entry.BundleOffset != 0)
            {
                target.Kind = AppKind.SingleFile;
                target.Problem =
                    $"{name} is a .NET application published as a single file: the application is packed inside a Windows launcher,\n" +
                    $"which does not run on {Os}. wpf-nt needs the application as separate files (App.dll, App.runtimeconfig.json, ...):\n" +
                    "the framework-dependent download of the application, or a build with\n" +
                    "  dotnet publish -c Release --self-contained false -p:PublishSingleFile=false";
                return target;
            }

            target.Kind = AppKind.Native;
            target.Problem = entry.IsDll
                ? $"{name} is a native Windows DLL, not a .NET assembly. wpf-nt runs .NET applications; it does not load Windows code (it is not Wine)."
                : $"{name} is a native Windows program, not a .NET application (there is no {Path.GetFileNameWithoutExtension(name)}.dll next to it).\n" +
                  "wpf-nt runs the managed code of .NET applications on WPF NT; it does not run Windows programs (it is not Wine).";
            return target;
        }

        target.EntryAssembly = path;
        string? tf = entry.TargetFramework;
        bool framework = tf is not null
            ? tf.StartsWith(".NETFramework", StringComparison.OrdinalIgnoreCase)
            : entry.References.Any(r => r.Name == "mscorlib") && !entry.References.Any(r => r.Name is "System.Runtime" or "netstandard" or "System.Private.CoreLib");
        if (framework)
        {
            target.Kind = AppKind.NetFramework;
            target.Problem =
                $"{name} is a .NET Framework application ({tf ?? "references mscorlib"}).\n" +
                "wpf-nt runs applications built for .NET 6 or later. A .NET Framework application has to be rebuilt for .NET\n" +
                "(from its sources, or by its vendor); with the WPF-NT SDK most projects build after a one-line change:\n" +
                "  https://github.com/iceteagroup/WPF-NT/blob/main/docs/MIGRATION.md";
            return target;
        }

        runtimeConfig ??= Path.ChangeExtension(path, null) + ".runtimeconfig.json";
        if (!File.Exists(runtimeConfig))
        {
            target.Kind = AppKind.NoRuntimeConfig;
            target.Problem =
                $"{name} has no {Path.GetFileName(runtimeConfig)} next to it: it is a library, or the application was copied without it.\n" +
                "Copy the whole application folder from Windows, or name a runtimeconfig.json with --runtimeconfig <file>.";
            return target;
        }

        target.RuntimeConfig = runtimeConfig;
        if (!ReadRuntimeConfig(target, runtimeConfig))
        {
            target.Kind = AppKind.NoRuntimeConfig;
            return target;
        }

        if (target.IncludedFrameworks && target.Frameworks.Count == 0)
        {
            target.Kind = AppKind.SelfContained;
            target.Problem =
                $"{name} is published self-contained: its folder carries its own .NET runtime and Microsoft's WPF, both built\n" +
                $"for Windows, which do not run on {Os}. wpf-nt needs the framework-dependent build of the application\n" +
                "(the download that asks for the \".NET Desktop Runtime\" to be installed), or a build with\n" +
                "  dotnet publish -c Release --self-contained false";
            return target;
        }

        (string desktopName, string desktopVersion) = target.Frameworks.FirstOrDefault(f => f.Name == DesktopFramework);
        if (desktopName is not null && Major(desktopVersion) > HighestMajor)
        {
            target.Kind = AppKind.TooNew;
            target.Problem =
                $"{name} is built for .NET {Major(desktopVersion)} ({DesktopFramework} {desktopVersion}). This WPF NT desktop runtime provides\n" +
                $"{DesktopFramework} for .NET 6 to {HighestMajor}: the application needs a newer wpf-nt.";
            return target;
        }

        if (entry.Processor is { } processor && processor != HostMachine.Processor)
        {
            target.Kind = AppKind.OtherProcessor;
            target.Problem = OtherProcessorProblem(name, processor);
            return target;
        }

        target.Kind = AppKind.FrameworkDependent;
        if (!target.AsksFor(DesktopFramework))
        {
            target.Notes.Add($"{Path.GetFileName(runtimeConfig)} does not ask for {DesktopFramework}: the application is not a WPF or Windows Forms application (it runs on .NET without WPF NT's framework).");
        }

        return target;
    }

    /// <summary>
    /// An assembly built for one processor (a project with <c>PlatformTarget</c>, or with a <c>RuntimeIdentifier</c>,
    /// which sets it: <c>win-x64</c> makes an x64-only assembly) on a machine of another: .NET does not load it.
    /// </summary>
    private static string OtherProcessorProblem(string name, string processor)
    {
        string machine = HostMachine.Processor;
        string text =
            $"{name} is built for {processor} processors only, and this {Os} machine's .NET is {machine}: .NET does not load it\n" +
            "(\"The assembly architecture is not compatible with the current process architecture\"). Projects built with a\n" +
            $"platform (PlatformTarget {processor}) or a runtime identifier (win-{processor}) give such an assembly.\n" +
            "What runs here is the application built for any processor: its AnyCPU or \"portable\" download, or a build with\n" +
            "  dotnet publish -c Release --self-contained false -p:PlatformTarget=AnyCPU";
        if (OperatingSystem.IsMacOS() && processor == "x64" && machine == "arm64")
        {
            text +=
                "\nOn Apple silicon an x64 .NET runs under Rosetta 2, and wpf-nt has an archive for it (osx-x64): installed next to\n" +
                "an x64 .NET 10 runtime (Microsoft's x64 installer: /usr/local/share/dotnet/x64) and started with\n" +
                "--dotnet-root <that folder>, it is the route for an application that only exists for x64. Not tested by WPF NT.";
        }

        return text;
    }

    public static int Major(string version) => int.TryParse(version.Split('.')[0], out int major) ? major : 0;

    private static string? FindInFolder(string folder, AppTarget target)
    {
        var desktop = new List<string>();
        var others = new List<string>();
        foreach (string config in System.IO.Directory.GetFiles(folder, "*.runtimeconfig.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            string dll = config[..^".runtimeconfig.json".Length] + ".dll";
            if (!File.Exists(dll))
            {
                continue;
            }

            string text;
            try
            {
                text = File.ReadAllText(config);
            }
            catch (IOException)
            {
                continue;
            }

            (text.Contains(DesktopFramework, StringComparison.Ordinal) ? desktop : others).Add(dll);
        }

        List<string> candidates = desktop.Count > 0 ? desktop : others;
        if (candidates.Count > 1)
        {
            // Helpers have a runtimeconfig too; the application is the one with a Windows launcher next to it.
            List<string> withExe = candidates.Where(c => File.Exists(Path.ChangeExtension(c, ".exe"))).ToList();
            if (withExe.Count == 1)
            {
                candidates = withExe;
            }
        }

        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        target.Kind = AppKind.NoApplication;
        if (candidates.Count > 1)
        {
            target.Problem = $"{target.Input} has several applications: name one of\n  " + string.Join("\n  ", candidates);
            return null;
        }

        // No runtimeconfig: say what the folder holds instead, when there is exactly one program in it.
        string[] exes = System.IO.Directory.GetFiles(folder, "*.exe");
        if (exes.Length == 1)
        {
            return exes[0];
        }

        target.Problem =
            $"{target.Input} has no <name>.runtimeconfig.json with a <name>.dll next to it: it is not the folder of a framework-dependent\n" +
            ".NET application" + (exes.Length > 1 ? $" (it has {exes.Length} .exe files: name one to see what it is)." : ".");
        return null;
    }

    private static bool ReadRuntimeConfig(AppTarget target, string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!document.RootElement.TryGetProperty("runtimeOptions", out JsonElement options))
            {
                target.Problem = $"{path} has no runtimeOptions.";
                return false;
            }

            if (options.TryGetProperty("tfm", out JsonElement tfm))
            {
                target.Tfm = tfm.GetString();
            }

            if (options.TryGetProperty("rollForward", out JsonElement roll))
            {
                target.RollForward = roll.GetString();
            }

            if (options.TryGetProperty("framework", out JsonElement one))
            {
                AddFramework(target, one);
            }

            if (options.TryGetProperty("frameworks", out JsonElement many) && many.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement framework in many.EnumerateArray())
                {
                    AddFramework(target, framework);
                }
            }

            target.IncludedFrameworks = options.TryGetProperty("includedFrameworks", out _);
            if (target.Frameworks.Count == 0 && !target.IncludedFrameworks)
            {
                target.Problem = $"{path} names no framework.";
                return false;
            }

            return true;
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException)
        {
            target.Problem = $"{path} cannot be read: {e.Message}";
            return false;
        }
    }

    private static void AddFramework(AppTarget target, JsonElement framework)
    {
        if (framework.ValueKind == JsonValueKind.Object && framework.TryGetProperty("name", out JsonElement name) && name.GetString() is { } n)
        {
            target.Frameworks.Add((n, framework.TryGetProperty("version", out JsonElement version) ? version.GetString() ?? "" : ""));
        }
    }
}
