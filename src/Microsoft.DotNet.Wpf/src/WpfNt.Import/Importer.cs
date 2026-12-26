// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Text;
using System.Xml.Linq;
using WpfNt.Import.CSharp;
using WpfNt.Import.Xaml;

namespace WpfNt.Import;

/// <summary>The options of an import.</summary>
public sealed class ImportOptions
{
    /// <summary>Gets or sets the folder of the converted project (null: next to the source, "&lt;name&gt;.WpfNt").</summary>
    public string? Output { get; set; }

    /// <summary>Gets or sets whether a non-empty output folder may be written to.</summary>
    public bool Force { get; set; }

    /// <summary>Gets or sets the version of the WPF-NT project SDK written to global.json (null: the tool's).</summary>
    public string? SdkVersion { get; set; }

    /// <summary>Gets or sets whether the analyzers are added to the converted project.</summary>
    public bool Analyzers { get; set; } = true;
}

/// <summary>Imports a project: finds its kind, converts its files to a new folder, writes the project and the report.</summary>
public static class Importer
{
    private static readonly HashSet<string> s_skippedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Package.appxmanifest", "app.manifest", "launchSettings.json",
    };

    private static readonly string[] s_droppedPackages = { "Microsoft.WindowsAppSDK", "Microsoft.Windows.SDK.BuildTools", "Microsoft.UI.Xaml", "Microsoft.NETCore.UniversalWindowsPlatform", "Microsoft.Windows.CsWinRT", "Microsoft.Windows.CsWin32" };

    /// <summary>The tool's version (and the default WPF-NT SDK version).</summary>
    public static string Version => typeof(Importer).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "WpfNtImportVersion")?.Value ?? "0.1.0-dev";

    /// <summary>Imports the project at <paramref name="source"/> (a .csproj, or the folder with one).</summary>
    public static ImportReport Run(string source, ImportOptions options)
    {
        string project = FindProject(source);
        string sourceDir = Path.GetDirectoryName(Path.GetFullPath(project))!;
        string name = Path.GetFileNameWithoutExtension(project);
        string output = Path.GetFullPath(options.Output ?? Path.Combine(Path.GetDirectoryName(sourceDir)!, name + ".WpfNt"));
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any() && !options.Force)
        {
            throw new IOException($"The output folder {output} is not empty (pass --force to write to it).");
        }

        string projectXml = File.ReadAllText(project);

        // The project's files, and those of the shared projects it imports (.projitems), relative to their own folder.
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // relative → full path
        foreach (string f in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories).Where(f => !IsBuildOutput(sourceDir, f)))
        {
            sources[Path.GetRelativePath(sourceDir, f)] = f;
        }

        var shared = new List<string>();
        foreach (string items in SharedProjects(projectXml, sourceDir))
        {
            string sharedDir = Path.GetDirectoryName(items)!;
            shared.Add(Path.GetFileName(items));
            foreach (string f in Directory.EnumerateFiles(sharedDir, "*", SearchOption.AllDirectories).Where(f => !IsBuildOutput(sharedDir, f)))
            {
                string ext = Path.GetExtension(f);
                if (!ext.Equals(".projitems", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".shproj", StringComparison.OrdinalIgnoreCase))
                {
                    sources.TryAdd(Path.GetRelativePath(sharedDir, f), f);
                }
            }
        }

        string? platformRoot = SourceDetector.PlatformRoot(projectXml);
        int previewCount = 0;

        // The platform heads of a single-project multi-platform app (Platforms/Android, iOS, WebAssembly...): not needed.
        List<string> heads = sources.Keys.Where(r => IsPlatformHead(r)).ToList();
        foreach (string head in heads)
        {
            sources.Remove(head);
        }

        // The platform's design-time previews of controls (Hot Design): not part of the application.
        if (platformRoot is not null)
        {
            List<string> previews = sources.Where(s => IsXaml(s.Value) && IsDesignPreview(s.Value, platformRoot)).Select(s => s.Key).ToList();
            foreach (string preview in previews)
            {
                sources.Remove(preview);
                sources.Remove(preview + ".cs");
            }

            previewCount = previews.Count;
        }

        List<string> files = sources.Values.ToList();
        List<string> csFiles = files.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();
        List<string> xamlFiles = files.Where(IsXaml).ToList();
        SourceKind kind = SourceDetector.Detect(projectXml, csFiles.Select(File.ReadAllText).ToList(), xamlFiles.Select(File.ReadAllText).ToList(), out string? dialectRoot);

        var report = new ImportReport { Source = kind, SourcePath = Path.GetFullPath(project), OutputPath = output };
        var ctx = new ImportContext(kind, report) { DialectRoot = dialectRoot };
        if (kind is SourceKind.WinUI or SourceKind.Uwp)
        {
            ctx.PlatformRoot = platformRoot;
            ctx.PlatformSdk = platformRoot is not null;
            if (platformRoot is not null)
            {
                ctx.Theme = PlatformTheme.Read(xamlFiles, platformRoot, relative => sources.GetValueOrDefault(relative.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        if (kind == SourceKind.Unknown)
        {
            report.Add(ImportOutcome.Left, "PROJECT-KIND", Path.GetFileName(project), 0, "not recognized as a WinUI, UWP or selector-style XAML project: the files were copied, the XAML and C# converted with the common rules only");
        }

        foreach (string items in shared)
        {
            report.Add(ImportOutcome.Converted, "PROJECT-SHARED", Path.GetFileName(project), 0, $"the shared project {items}: its files are converted with the project's");
        }

        if (heads.Count > 0)
        {
            report.Add(ImportOutcome.Converted, "PROJECT-PLATFORMS", "Platforms", 0, $"{heads.Count} files of the other platforms' heads (Platforms/Android, iOS, WebAssembly, Desktop...) not copied: a WPF NT application has one entry point (App.xaml) for every platform");
        }

        if (previewCount > 0)
        {
            report.Add(ImportOutcome.Converted, "PROJECT-PREVIEWS", Path.GetFileName(project), 0, $"{previewCount} design-time previews of the platform's designer not copied");
        }

        // What the converters need to know of the whole project: its classes, and the code-behind of XAML with x:Bind.
        foreach (string cs in csFiles)
        {
            string text = File.ReadAllText(cs);
            System.Text.RegularExpressions.Match ns = System.Text.RegularExpressions.Regex.Match(text, @"^\s*namespace\s+(?<ns>[\w.]+)", System.Text.RegularExpressions.RegexOptions.Multiline);
            foreach (System.Text.RegularExpressions.Match declared in System.Text.RegularExpressions.Regex.Matches(text, @"^\s*namespace\s+(?<ns>[\w.]+)", System.Text.RegularExpressions.RegexOptions.Multiline))
            {
                ctx.ProjectNamespaces.Add(declared.Groups["ns"].Value);
            }

            foreach (System.Text.RegularExpressions.Match c in System.Text.RegularExpressions.Regex.Matches(text, @"\b(?<abstract>abstract\s+)?(partial\s+)?class\s+(?<name>\w+)\b"))
            {
                if (!c.Groups["abstract"].Success)
                {
                    ctx.Classes.Add((ns.Success ? ns.Groups["ns"].Value + "." : string.Empty) + c.Groups["name"].Value);
                }
            }
        }

        foreach ((string relative, string full) in sources)
        {
            if (IsXaml(full) && System.Text.RegularExpressions.Regex.Match(File.ReadAllText(full), @"\bx:Class\s*=\s*""(?<c>[\w.]+)""") is { Success: true } xClass)
            {
                ctx.XamlClasses.Add(xClass.Groups["c"].Value);
            }

            if (IsXaml(full) && File.ReadAllText(full).Contains("{x:Bind", StringComparison.Ordinal))
            {
                ctx.XBindCodeBehind.Add(TargetPath(relative).Replace('\\', '/') + ".cs");
            }
        }

        Directory.CreateDirectory(output);
        var xaml = new XamlConverter(ctx);
        var csharp = new CSharpConverter(ctx);
        bool entryPoint = false;
        string? appXaml = null;
        var resources = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        // App.xaml last: the theme aliases the other files need are merged into it.
        foreach ((string relative, string file) in sources.OrderBy(f => IsXaml(f.Value) && Path.GetFileNameWithoutExtension(f.Value).Equals("App", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
        {
            string target = Path.Combine(output, TargetPath(relative));
            ctx.File = relative.Replace('\\', '/');
            string fileName = Path.GetFileName(file);
            if (file == Path.GetFullPath(project) || fileName.EndsWith(".csproj.user", StringComparison.OrdinalIgnoreCase) || s_skippedFiles.Contains(fileName) || fileName.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase))
            {
                if (s_skippedFiles.Contains(fileName) || fileName.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase))
                {
                    report.Add(ImportOutcome.Converted, "PROJECT-FILE", ctx.File, 0, "not needed by a WPF NT application (package manifest, certificate or launch settings): not copied");
                }

                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                if (IsXaml(file))
                {
                    string converted = xaml.Convert(File.ReadAllText(file));
                    File.WriteAllText(target, converted, new UTF8Encoding(true));
                    if (xaml.IsApplication)
                    {
                        appXaml = target;
                    }
                }
                else if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllText(target, csharp.Convert(File.ReadAllText(file)), new UTF8Encoding(true));
                    entryPoint |= csharp.HadEntryPoint;
                }
                else if (fileName.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllText(target, Projects.KeepInSolution(File.ReadAllText(file), Path.GetFileName(project), out List<string> others), new UTF8Encoding(fileName.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)));
                    if (others.Count > 0)
                    {
                        report.Add(ImportOutcome.Converted, "PROJECT-SOLUTION", ctx.File, 0, $"the solution names the converted project only: {string.Join(", ", others)} removed (projects of the source)");
                    }
                }
                else if (file.EndsWith(".resw", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(file, target, true);
                    report.Add(ImportOutcome.Converted, "PROJECT-RESW", ctx.File, 0, $"→ {Path.GetFileName(target)} (the same format); the strings are reached through the generated Resources class, not x:Uid");
                }
                else
                {
                    File.Copy(file, target, true);
                    if (IsAsset(file))
                    {
                        string folder = Path.GetDirectoryName(TargetPath(relative)) ?? string.Empty;
                        resources.Add(folder.Length == 0 ? "*" + Path.GetExtension(file) : folder.Replace('/', '\\') + "\\**\\*" + Path.GetExtension(file));
                    }
                }
            }
            catch (Exception e) when (e is System.Xml.XmlException or InvalidOperationException)
            {
                File.Copy(file, target, true);
                report.Add(ImportOutcome.Left, "FILE-ERROR", ctx.File, 0, $"not converted ({e.Message}): copied as it was");
            }
        }

        ctx.File = appXaml is null ? string.Empty : Path.GetRelativePath(output, appXaml).Replace('\\', '/');
        if (ctx.ThemeAliases.Count > 0 || ctx.BrushAliases.Count > 0)
        {
            WriteAliases(ctx, appXaml);
        }

        if (ctx.Theme is not null)
        {
            ctx.File = PlatformTheme.FileName;
            Projects.WriteTheme(output, ctx);
        }

        ctx.File = Path.GetFileName(project);
        Projects.ReportHeads(project, projectXml, ctx);
        string rootNamespace = RootNamespace(projectXml, name);
        WriteProject(project, projectXml, Path.Combine(output, name + ".csproj"), ctx, entryPoint ? rootNamespace + ".Program" : null, resources, options);
        File.WriteAllText(Path.Combine(output, "global.json"), "{\n  \"msbuild-sdks\": {\n    \"IceTeaGroup.WPF-NT\": \"" + (options.SdkVersion ?? Version) + "\"\n  }\n}\n");
        if (options.Analyzers)
        {
            CopyAnalyzers(output, report);
        }

        File.WriteAllText(Path.Combine(output, "IMPORT-REPORT.md"), report.ToMarkdown(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "import-report.json"), report.ToJson(), new UTF8Encoding(false));
        return report;
    }

    /// <summary>The project file of a path (a .csproj, or a folder with exactly one).</summary>
    public static string FindProject(string source)
    {
        if (File.Exists(source) && source.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(source);
        }

        if (Directory.Exists(source))
        {
            string[] projects = Directory.GetFiles(source, "*.csproj");
            if (projects.Length == 1)
            {
                return Path.GetFullPath(projects[0]);
            }

            throw new FileNotFoundException(projects.Length == 0 ? Projects.NoneIn(source) : $"More than one .csproj in {source}: name the one to import.");
        }

        throw new FileNotFoundException($"{source} is not a .csproj file or a folder.");
    }

    private static bool IsXaml(string file)
    {
        string ext = Path.GetExtension(file);
        return ext.EndsWith("xaml", StringComparison.OrdinalIgnoreCase);
    }

    // A XAML file whose root is one of the platform designer's previews.
    private static bool IsDesignPreview(string file, string platformRoot) =>
        System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), @"^\s*(<\?.*?\?>\s*|<!--.*?-->\s*)*<(?<p>\w+):Preview(Group)?\b[^>]*?xmlns:\k<p>\s*=\s*""using:(?<ns>[\w.]+)""", System.Text.RegularExpressions.RegexOptions.Singleline) is { Success: true } m
        && m.Groups["ns"].Value.StartsWith(platformRoot + ".", StringComparison.Ordinal);

    private static bool IsAsset(string file) => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".ico" or ".svg" or ".ttf" or ".otf" or ".tif" or ".tiff";

    // XAML files of any extension become .xaml (their code-behind .xaml.cs).
    internal static string TargetPath(string relative)
    {
        string dir = Path.GetDirectoryName(relative) ?? string.Empty;
        string file = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(relative), @"\.[a-z]*xaml(?=(\.cs)?$)", ".xaml", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (file.EndsWith(".resw", StringComparison.OrdinalIgnoreCase))
        {
            file = file.Substring(0, file.Length - 5) + ".resx";
        }

        return Path.Combine(dir, file);
    }

    // The shared projects a project imports (<Import Project="..\\Shared\\X.projitems" />).
    private static IEnumerable<string> SharedProjects(string projectXml, string projectDir)
    {
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(projectXml, @"<Import\s[^>]*Project\s*=\s*""(?<p>[^""]+\.projitems)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            string path = Path.GetFullPath(Path.Combine(projectDir, m.Groups["p"].Value.Replace('\\', Path.DirectorySeparatorChar)));
            if (File.Exists(path))
            {
                yield return path;
            }
        }
    }

    private static readonly HashSet<string> s_platformHeads = new(StringComparer.OrdinalIgnoreCase)
    {
        "Android", "iOS", "MacCatalyst", "macOS", "WebAssembly", "Wasm", "Desktop", "Windows", "Tizen", "Skia", "Gtk", "LinuxFramebuffer",
    };

    // A file of a platform head in a single-project app: Platforms/<platform>/...
    private static bool IsPlatformHead(string relative)
    {
        string[] parts = relative.Replace('\\', '/').Split('/');
        return parts.Length > 2 && parts[0].Equals("Platforms", StringComparison.OrdinalIgnoreCase) && s_platformHeads.Contains(parts[1]);
    }

    private static bool IsBuildOutput(string root, string file)
    {
        string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
        return relative.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
            || relative.StartsWith(".vs/", StringComparison.OrdinalIgnoreCase) || relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase) || relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
    }

    private static string RootNamespace(string projectXml, string name)
    {
        try
        {
            return XDocument.Parse(projectXml).Descendants().FirstOrDefault(e => e.Name.LocalName == "RootNamespace")?.Value ?? name;
        }
        catch (System.Xml.XmlException)
        {
            return name;
        }
    }

    // The aliases go into App.xaml itself: a dictionary loaded through ResourceDictionary.Source is copied into a plain
    // ResourceDictionary, which would hand out the ResourceAlias entries instead of the resources they stand for.
    private static void WriteAliases(ImportContext ctx, string? appXaml)
    {
        XNamespace p = XamlNames.Presentation;
        XNamespace m = XamlNames.Modern;
        var dict = new XElement(m + "ResourceAliases",
            ctx.ThemeAliases.Count == 0 ? null : new XComment(" WinUI theme resource keys used by this application, resolved to WPF NT's Fluent theme resources (written by wpf-nt-import). "),
            ctx.ThemeAliases.Select(a => new XElement(m + "ResourceAlias", new XAttribute(XamlNames.X + "Key", a.Key), new XAttribute("Target", a.Value))),
            ctx.BrushAliases.Count == 0 ? null : new XComment(" The colors used on brush properties, as brushes (written by wpf-nt-import). "),
            ctx.BrushAliases.Select(a => new XElement(m + "ResourceAlias", new XAttribute(XamlNames.X + "Key", a.Key), new XAttribute("Target", a.Value), new XAttribute("AsBrush", "True"))));
        if (appXaml is null)
        {
            ctx.Add(ImportOutcome.Left, "XAML-THEME-ALIASES", 0, $"no App.xaml: add these aliases to the application's merged dictionaries: {dict}");
            return;
        }

        if (ctx.BrushAliases.Count > 0)
        {
            ctx.Add(ImportOutcome.Converted, "XAML-COLOR-BRUSH", 0, $"{ctx.BrushAliases.Count} colors as brushes ({string.Join(", ", ctx.BrushAliases.Keys)}): aliases that follow the theme (m:ResourceAliases, merged in App.xaml)");
        }

        if (ctx.ThemeAliases.Count > 0)
        {
            ctx.Add(ImportOutcome.Converted, "XAML-THEME-ALIASES", 0, $"{ctx.ThemeAliases.Count} WinUI theme keys ({string.Join(", ", ctx.ThemeAliases.Keys)}) → aliases of WPF NT's Fluent theme resources (m:ResourceAliases, merged in App.xaml)");
        }

        XDocument app = XDocument.Load(appXaml, LoadOptions.PreserveWhitespace);
        XElement root = app.Root!;
        if (!root.Attributes().Any(a => a.IsNamespaceDeclaration && a.Value == m.NamespaceName))
        {
            root.SetAttributeValue(XNamespace.Xmlns + "m", m.NamespaceName);
        }

        XElement resources = root.Element(p + "Application.Resources") ?? new XElement(p + "Application.Resources");
        if (resources.Parent is null)
        {
            root.AddFirst(resources);
        }

        XElement dictionary = resources.Element(p + "ResourceDictionary") ?? new XElement(p + "ResourceDictionary", resources.Elements().ToList());
        if (dictionary.Parent is null)
        {
            resources.Elements().Remove();
            resources.Add(dictionary);
        }

        XElement merged = dictionary.Element(p + "ResourceDictionary.MergedDictionaries") ?? new XElement(p + "ResourceDictionary.MergedDictionaries");
        if (merged.Parent is null)
        {
            dictionary.AddFirst(merged);
        }

        merged.Add(dict);
        File.WriteAllText(appXaml, app.Root!.ToString(SaveOptions.DisableFormatting) + Environment.NewLine, new UTF8Encoding(true));
    }

    private static void WriteProject(string sourceProject, string projectXml, string target, ImportContext ctx, string? startupObject, IEnumerable<string> resources, ImportOptions options)
    {
        XDocument source;
        try
        {
            source = XDocument.Parse(projectXml);
        }
        catch (System.Xml.XmlException e)
        {
            ctx.Add(ImportOutcome.Left, "PROJECT-FILE", 0, $"the project file could not be read ({e.Message}): a default WPF-NT project was written");
            source = new XDocument(new XElement("Project"));
        }

        string? Property(string name) => source.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
        var props = new XElement("PropertyGroup",
            new XElement("OutputType", Property("OutputType") is "Library" ? "Library" : "WinExe"),
            new XElement("TargetFramework", "net10.0"));
        foreach (string keep in new[] { "Nullable", "ImplicitUsings", "RootNamespace", "AssemblyName", "LangVersion", "Version", "Company", "Product", "ApplicationIcon" })
        {
            if (Property(keep) is { } value)
            {
                props.Add(new XElement(keep, value));
            }
        }

        Dictionary<string, string> central = CentralVersions(Path.GetDirectoryName(sourceProject)!, source);

        // The settings of a Directory.Build.props above the source: the converted project may be written outside of it.
        foreach (string inherited in new[] { "Nullable", "ImplicitUsings", "LangVersion" })
        {
            if (Property(inherited) is null && central.TryGetValue("$(" + inherited + ")", out string? value) && !value.Contains("$(", StringComparison.Ordinal))
            {
                props.Add(new XElement(inherited, value));
                ctx.Add(ImportOutcome.Converted, "PROJECT-PROPERTIES", 0, $"{inherited}={value} written in the project (it came from a Directory.Build.props)");
            }
        }

        // The versions are written on the package references: a central Directory.Packages.props would refuse them (NU1008).
        if (central.TryGetValue("$(ManagePackageVersionsCentrally)", out string? managed) && managed.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            props.Add(new XElement("ManagePackageVersionsCentrally", "false"));
            ctx.Add(ImportOutcome.Converted, "PROJECT-PACKAGE", 0, "central package versions → the project's own (ManagePackageVersionsCentrally=false, a Version on each PackageReference)");
        }

        // Application.ThemeMode set in code is marked experimental by the framework (WPF0001, an error).
        if (ctx.ThemeInCode)
        {
            props.Add(new XElement("NoWarn", "$(NoWarn);WPF0001"));
            ctx.Add(ImportOutcome.Converted, "PROJECT-PROPERTIES", 0, "NoWarn WPF0001: the code sets ThemeMode, which the framework marks as experimental");
        }

        if (startupObject is not null)
        {
            props.Add(new XElement("StartupObject", startupObject));
        }

        string? framework = Property("TargetFramework") ?? Property("TargetFrameworks");
        if (framework is not null && framework != "net10.0")
        {
            ctx.Add(ImportOutcome.Converted, "PROJECT-FRAMEWORK", 0, $"TargetFramework {framework} → net10.0 (the WPF-NT SDK picks the platform)");
        }

        // The packages: the source framework's are removed; versions kept central (Directory.Packages.props) are written.
        var packages = new XElement("ItemGroup");
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement reference in source.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
        {
            string id = (string?)reference.Attribute("Include") ?? string.Empty;
            string? version = (string?)reference.Attribute("Version") ?? reference.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value
                ?? (string?)reference.Attribute("VersionOverride");
            if (version is null && central.TryGetValue(id, out string? centralVersion))
            {
                version = centralVersion;
            }

            if (version is not null && version.Contains("$(", StringComparison.Ordinal))
            {
                version = ResolveProperties(version, central);
            }

            bool dropped = s_droppedPackages.Any(d => id.StartsWith(d, StringComparison.OrdinalIgnoreCase)) || id.Contains(".WinUI", StringComparison.OrdinalIgnoreCase)
                || ctx.IsSourceFramework(id);
            if (dropped)
            {
                // A library's adapter for the source framework (Library.Framework): the library itself is referenced.
                string[] parts = id.Split('.');
                int first = Array.FindIndex(parts, part => ctx.IsSourceFramework(part));
                if (ctx.Kind == SourceKind.SelectorXaml && first > 0 && !id.Contains(".WinUI", StringComparison.OrdinalIgnoreCase))
                {
                    string library = string.Join(".", parts.Take(first));
                    if (kept.Add(library))
                    {
                        packages.Add(new XElement("PackageReference", new XAttribute("Include", library), new XAttribute("Version", "*")));
                    }

                    ctx.Add(ImportOutcome.Approximated, "PROJECT-PACKAGE", 0, $"{id} (the source framework's adapter of {library}) → {library}, the latest version (Version=\"*\"): pin the version; the adapter's APIs (its namespace) are not converted");
                    continue;
                }

                // The adapter of a library named after the framework (Framework.ReactiveUI): it brought the library.
                if (ctx.Kind == SourceKind.SelectorXaml && parts.Length == 2 && first == 0 && parts[1] == "ReactiveUI")
                {
                    if (kept.Add(parts[1]))
                    {
                        packages.Add(new XElement("PackageReference", new XAttribute("Include", parts[1]), new XAttribute("Version", "20.*")));
                    }

                    ctx.Add(ImportOutcome.Approximated, "PROJECT-PACKAGE", 0, $"{id} (the source framework's adapter of {parts[1]}) → {parts[1]} 20, the version the adapter used: pin it; the adapter's window and control classes are not converted");
                    continue;
                }

                ctx.Add(ImportOutcome.Converted, "PROJECT-PACKAGE", 0, $"{id} removed (the source UI framework; WPF NT replaces it)");
                continue;
            }

            if (!kept.Add(id))
            {
                continue;
            }

            packages.Add(new XElement("PackageReference", new XAttribute("Include", id), version is null ? null : new XAttribute("Version", version)));
            ctx.Add(version is null ? ImportOutcome.Left : ImportOutcome.Approximated, "PROJECT-PACKAGE", 0, version is null
                ? $"{id} kept without a version (none found in the project or a Directory.Packages.props): add one"
                : $"{id} kept: check that it runs on .NET 10 without the source framework");
        }

        // A platform SDK of the project's own adds implicit usings (the XAML namespaces) and packages (logging, hosting).
        if (ctx.PlatformSdk)
        {
            if (props.Element("ImplicitUsings") is null)
            {
                props.Add(new XElement("ImplicitUsings", "enable"));
            }

            if (props.Element("Nullable") is null)
            {
                props.Add(new XElement("Nullable", "enable"));
            }

            string? features = Property(ctx.PlatformRoot + "Features")?.Trim();
            if (!string.IsNullOrEmpty(features))
            {
                ctx.Add(ImportOutcome.Left, "PROJECT-FEATURES", 0, $"the platform SDK's features ({string.Join(", ", features.Split(new[] { ';', '\n', '\r', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))}) referenced packages implicitly: those of the platform are not available (their code is left); the .NET ones the code uses are referenced below");
            }

            string output = Path.GetDirectoryName(target)!;
            string code = string.Join("\n", Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories).Where(f => !IsBuildOutput(output, f)).Select(File.ReadAllText));
            foreach ((string ns, string package) in new[]
            {
                ("Microsoft.Extensions.Logging", "Microsoft.Extensions.Logging"), ("AddConsole", "Microsoft.Extensions.Logging.Console"),
                ("Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.DependencyInjection"), ("Microsoft.Extensions.Hosting", "Microsoft.Extensions.Hosting"),
                ("Microsoft.Extensions.Configuration", "Microsoft.Extensions.Configuration"), ("Microsoft.Extensions.Http", "Microsoft.Extensions.Http"),
            })
            {
                if (code.Contains(ns, StringComparison.Ordinal) && kept.Add(package))
                {
                    packages.Add(new XElement("PackageReference", new XAttribute("Include", package), new XAttribute("Version", "10.0.0")));
                    ctx.Add(ImportOutcome.Converted, "PROJECT-PACKAGE", 0, $"{package} referenced (the platform SDK referenced it implicitly; the code uses it)");
                }
            }
        }

        foreach (XElement reference in source.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
        {
            string include = (string?)reference.Attribute("Include") ?? string.Empty;
            packages.Add(new XElement("ProjectReference", new XAttribute("Include", include)));
            ctx.Add(ImportOutcome.Left, "PROJECT-REFERENCE", 0, $"{include} kept: import that project too (wpf-nt-import on it) if it uses the source UI framework");
        }

        var project = new XElement("Project", new XAttribute("Sdk", "IceTeaGroup.WPF-NT"),
            new XComment($" Converted from {ImportReport.SourceName(ctx.Kind)} by wpf-nt-import {Version}: see IMPORT-REPORT.md. The SDK version is in global.json. "),
            props);
        if (packages.HasElements)
        {
            project.Add(packages);
        }

        if (ctx.PlatformSdk)
        {
            // In a C# file: the SDK removes some Using items of WPF projects (System.IO, whose Path WPF's Shapes has too).
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(target)!, "ImportedGlobalUsings.cs"),
                "// The namespaces the platform SDK imported in every file, as WPF's (written by wpf-nt-import).\n"
                + string.Concat(s_platformUsings.Select(u => $"global using {u};\n")), new UTF8Encoding(false));
            ctx.Add(ImportOutcome.Converted, "PROJECT-USINGS", 0, "the platform SDK's implicit usings → ImportedGlobalUsings.cs: System.IO and WPF's System.Windows, .Controls, .Data, .Input, .Media, .Navigation");
        }

        else if (props.Element("ImplicitUsings")?.Value.Trim() is { } implicitUsings && (implicitUsings.Equals("enable", StringComparison.OrdinalIgnoreCase) || implicitUsings.Equals("true", StringComparison.OrdinalIgnoreCase)))
        {
            // The WPF SDK removes two of .NET's implicit usings, which the source's files may rely on.
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(target)!, "ImportedGlobalUsings.cs"),
                "// The implicit usings of .NET that WPF projects do not have (written by wpf-nt-import).\nglobal using System.IO;\nglobal using System.Net.Http;\n", new UTF8Encoding(false));
            ctx.Add(ImportOutcome.Converted, "PROJECT-USINGS", 0, "the implicit usings WPF projects do not have → ImportedGlobalUsings.cs: System.IO, System.Net.Http");
        }

        List<string> resourceItems = resources.ToList();
        if (resourceItems.Count > 0)
        {
            project.Add(new XElement("ItemGroup",
                new XComment(" Images and fonts as WPF resources (pack://application:,,,/<path>). "),
                resourceItems.Select(r => new XElement("Resource", new XAttribute("Include", r)))));
            ctx.Add(ImportOutcome.Converted, "PROJECT-ASSETS", 0, $"images and fonts as WPF resources: {string.Join(", ", resourceItems)}");
        }

        if (options.Analyzers)
        {
            project.Add(new XElement("ItemGroup",
                new XComment(" The analyzers of wpf-nt-import: the differences a build does not report (docs/MIGRATION.md, \"Analyzers\"), in C# and in XAML. "),
                new XElement("Analyzer", new XAttribute("Include", ".wpf-nt-import/WpfNt.Import.Analyzers.dll")),
                new XElement("AdditionalFiles", new XAttribute("Include", "**/*.xaml"), new XAttribute("Exclude", "bin/**;obj/**"))));
        }

        File.WriteAllText(target, project.ToString() + Environment.NewLine, new UTF8Encoding(false));
        ctx.Add(ImportOutcome.Converted, "PROJECT-SDK", 0, $"{Path.GetFileName(sourceProject)} → <Project Sdk=\"IceTeaGroup.WPF-NT\"> with global.json");
    }

    private static readonly string[] s_platformUsings = { "System.IO", "System.Windows", "System.Windows.Controls", "System.Windows.Data", "System.Windows.Input", "System.Windows.Media", "System.Windows.Navigation" };

    // Central package versions: Directory.Packages.props (and the properties of Directory.Build.props and the project,
    // for versions written as $(Property)) of the project's folder and those above it.
    private static Dictionary<string, string> CentralVersions(string projectDir, XDocument project)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Read(XDocument doc)
        {
            foreach (XElement group in doc.Descendants().Where(e => e.Name.LocalName == "PropertyGroup"))
            {
                foreach (XElement p in group.Elements())
                {
                    properties.TryAdd("$(" + p.Name.LocalName + ")", p.Value.Trim());
                }
            }

            foreach (XElement v in doc.Descendants().Where(e => e.Name.LocalName == "PackageVersion"))
            {
                if ((string?)v.Attribute("Include") is { } id && (string?)v.Attribute("Version") is { } version)
                {
                    values.TryAdd(id, version);
                }
            }
        }

        Read(project);
        for (string? dir = projectDir; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            foreach (string name in new[] { "Directory.Packages.props", "Directory.Build.props" })
            {
                string file = Path.Combine(dir, name);
                if (File.Exists(file))
                {
                    try
                    {
                        Read(XDocument.Load(file));
                    }
                    catch (System.Xml.XmlException)
                    {
                    }
                }
            }
        }

        foreach (string id in values.Keys.ToList())
        {
            values[id] = ResolveProperties(values[id], properties);
        }

        foreach ((string key, string value) in properties)
        {
            values.TryAdd(key, value);
        }

        return values;
    }

    private static string ResolveProperties(string value, Dictionary<string, string> properties)
    {
        for (int i = 0; i < 5 && value.Contains("$(", StringComparison.Ordinal); i++)
        {
            value = System.Text.RegularExpressions.Regex.Replace(value, @"\$\(\w+\)", m => properties.TryGetValue(m.Value, out string? v) ? v : m.Value);
        }

        return value;
    }

    private static void CopyAnalyzers(string output, ImportReport report)
    {
        string analyzer = Path.Combine(AppContext.BaseDirectory, "analyzers", "WpfNt.Import.Analyzers.dll");
        if (!File.Exists(analyzer))
        {
            analyzer = Path.Combine(AppContext.BaseDirectory, "WpfNt.Import.Analyzers.dll");
        }

        if (!File.Exists(analyzer))
        {
            report.Add(ImportOutcome.Left, "PROJECT-ANALYZERS", ".wpf-nt-import", 0, "the analyzers were not found next to the tool: remove the Analyzer item from the project, or reinstall the tool");
            return;
        }

        string folder = Path.Combine(output, ".wpf-nt-import");
        Directory.CreateDirectory(folder);
        File.Copy(analyzer, Path.Combine(folder, "WpfNt.Import.Analyzers.dll"), true);
    }
}
