// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using WpfNt.Import.Xaml;

namespace WpfNt.Import;

/// <summary>What an import does with the files around the project: its solution, its platform heads, the theme it used.</summary>
internal static class Projects
{
    /// <summary>The message for a folder without a project: the projects found below it, those of a known UI framework first.</summary>
    public static string NoneIn(string folder)
    {
        List<(string Path, bool Ui)> found = Directory.EnumerateFiles(folder, "*.csproj", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 })
            .Select(p => (Path: Path.GetRelativePath(folder, p), Ui: HasXaml(Path.GetDirectoryName(p)!)))
            .Where(p => !Regex.IsMatch(p.Path.Replace('\\', '/'), "(^|/)(bin|obj)/", RegexOptions.CultureInvariant))
            .OrderByDescending(p => p.Ui).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToList();
        if (found.Count == 0)
        {
            return $"No .csproj in {folder}.";
        }

        var message = new StringBuilder($"No .csproj in {folder}. Name one of the projects below it:");
        foreach ((string path, bool ui) in found.Take(20))
        {
            message.Append(Environment.NewLine).Append("  ").Append(path).Append(ui ? "   (has XAML files)" : string.Empty);
        }

        if (found.Count > 20)
        {
            message.Append(Environment.NewLine).Append($"  and {found.Count - 20} more");
        }

        return message.ToString();
    }

    private static bool HasXaml(string folder) =>
        Directory.EnumerateFiles(folder, "*xaml", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any(f => f.EndsWith("xaml", StringComparison.OrdinalIgnoreCase));

    /// <summary>A solution with the converted project only.</summary>
    /// <param name="text">The solution's text (.sln or .slnx).</param>
    /// <param name="projectFile">The converted project's file name.</param>
    /// <param name="removed">The projects removed.</param>
    public static string KeepInSolution(string text, string projectFile, out List<string> removed)
    {
        removed = new List<string>();
        bool Keep(string path) => path.Replace('\\', '/') is var p && (p == projectFile || !p.EndsWith("proj", StringComparison.OrdinalIgnoreCase));
        if (text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith('<'))
        {
            XDocument solution = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
            foreach (XElement project in solution.Descendants().Where(e => e.Name.LocalName == "Project" && e.Attribute("Path") is not null && !Keep((string)e.Attribute("Path")!)).ToList())
            {
                removed.Add(((string)project.Attribute("Path")!).Replace('\\', '/'));
                project.Remove();
            }

            return solution.ToString(SaveOptions.DisableFormatting) + "\n";
        }

        var ids = new List<string>();
        var names = new List<string>();
        string kept = Regex.Replace(text, @"^Project\(""\{[^}]+\}""\)\s*=\s*""(?<name>[^""]*)"",\s*""(?<path>[^""]*)"",\s*""(?<id>\{[^}]+\})"".*?^EndProject[ \t]*\r?\n", m =>
        {
            if (Keep(m.Groups["path"].Value))
            {
                return m.Value;
            }

            ids.Add(m.Groups["id"].Value);
            names.Add(m.Groups["path"].Value.Replace('\\', '/'));
            return string.Empty;
        }, RegexOptions.Multiline | RegexOptions.Singleline);
        foreach (string id in ids)
        {
            kept = Regex.Replace(kept, @"^.*" + Regex.Escape(id) + @".*\r?\n", string.Empty, RegexOptions.Multiline | RegexOptions.IgnoreCase);
        }

        removed.AddRange(names);
        return kept;
    }

    /// <summary>
    /// Reports the projects next to the source that only start the application on a platform (App.Desktop, App.Browser,
    /// App.Android): a WPF NT application starts from App.xaml, so what matters in them is what else their Main does.
    /// </summary>
    public static void ReportHeads(string project, string projectXml, ImportContext ctx)
    {
        if (ctx.Kind != SourceKind.SelectorXaml || Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(project))) is not { } parent)
        {
            return;
        }

        string file = Path.GetFileName(project);
        foreach (string head in Siblings(parent).Where(p => !Path.GetFullPath(p).Equals(Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase)))
        {
            string xml = File.ReadAllText(head);
            string folder = Path.GetDirectoryName(head)!;
            string name = Path.GetFileNameWithoutExtension(head);
            bool references = Regex.IsMatch(xml, @"<ProjectReference\s[^>]*[\\/""]" + Regex.Escape(file) + "\"", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            if (!references)
            {
                continue;
            }

            string? main = Directory.EnumerateFiles(folder, "*.cs").Select(File.ReadAllText).FirstOrDefault(t => Regex.IsMatch(t, @"\bMain\s*\(", RegexOptions.CultureInvariant));
            if (main is null || !main.Contains("AppBuilder", StringComparison.Ordinal))
            {
                continue; // a test project or another application
            }

            if (!main.Contains("StartWithClassicDesktopLifetime", StringComparison.Ordinal))
            {
                ctx.Add(ImportOutcome.Converted, "PROJECT-HEAD", 0, $"{name} (starts the application on another platform) is not needed: a WPF NT application starts from App.xaml on every platform");
                continue;
            }

            // Its Main: only the framework's start, or more.
            string body = Body(main);
            string[] rest = Regex.Matches(body, @"[^;{}]+;", RegexOptions.CultureInvariant).Select(m => m.Value.Trim()).Where(s => !s.Contains("StartWithClassicDesktopLifetime", StringComparison.Ordinal)).ToArray();
            string icon = Regex.Match(xml, "<ApplicationIcon>(?<i>[^<]+)</ApplicationIcon>") is { Success: true } i ? i.Groups["i"].Value : string.Empty;
            string[] packages = Regex.Matches(xml, @"<PackageReference\s[^>]*Include\s*=\s*""(?<id>[^""]+)""").Select(m => m.Groups["id"].Value).Where(id => !ctx.IsSourceFramework(id)).ToArray();
            var also = new List<string>();
            if (rest.Length > 0)
            {
                also.Add("its Main does more than start the application: move that to App.OnStartup (or give the project a Main of its own that calls InitializeComponent and Run on the App)");
            }

            if (icon.Length > 0 && !projectXml.Contains("<ApplicationIcon>", StringComparison.Ordinal))
            {
                also.Add($"its ApplicationIcon {icon}: copy the file and set the property in this project");
            }

            if (packages.Length > 0)
            {
                also.Add($"its packages {string.Join(", ", packages)}: reference those the application uses");
            }

            ctx.Add(also.Count > 0 ? ImportOutcome.Left : ImportOutcome.Converted, "PROJECT-HEAD", 0, $"{name} (the project that starts the application on the desktop) is not needed: this project is the application and starts from App.xaml"
                + (also.Count > 0 ? ". Take over " + string.Join("; ", also) : "; its Main only starts it"));
        }

        // The head itself was named: the application is the project it references.
        if (Regex.Matches(projectXml, @"<ProjectReference\s[^>]*Include\s*=\s*""(?<p>[^""]+)""").Select(m => m.Groups["p"].Value).ToList() is { Count: > 0 } referenced
            && !Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(project))!, "*xaml", SearchOption.AllDirectories).Any())
        {
            ctx.Add(ImportOutcome.Left, "PROJECT-HEAD", 0, $"this project has no XAML files: it only starts the application of {string.Join(", ", referenced)}. Import that project instead");
        }
    }

    private static IEnumerable<string> Siblings(string parent)
    {
        try
        {
            return Directory.EnumerateDirectories(parent).SelectMany(d => Directory.EnumerateFiles(d, "*.csproj")).ToList();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    // The body of Main: after "=>" to the end of the statement, or between its braces.
    private static string Body(string code)
    {
        int at = Regex.Match(code, @"\bMain\s*\([^)]*\)", RegexOptions.CultureInvariant) is { Success: true } m ? m.Index + m.Length : 0;
        string rest = Regex.Replace(code.Substring(at), @"//[^\n]*", string.Empty).TrimStart();
        if (rest.StartsWith("=>", StringComparison.Ordinal))
        {
            int end = rest.IndexOf(';', StringComparison.Ordinal);
            return end < 0 ? rest : rest.Substring(0, end + 1);
        }

        int depth = 0;
        for (int i = 0; i < rest.Length; i++)
        {
            depth += rest[i] == '{' ? 1 : rest[i] == '}' ? -1 : 0;
            if (depth == 0 && i > 0 && rest[i] == '}')
            {
                return rest.Substring(1, i - 1);
            }
        }

        return rest;
    }

    /// <summary>Writes the theme's resources the converted files use, and reports the ones it does not have.</summary>
    public static void WriteTheme(string output, ImportContext ctx)
    {
        var used = new SortedDictionary<string, bool>(StringComparer.Ordinal); // key → whether by a static reference
        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(output, "*.xaml", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"\{(?<kind>Static|Dynamic)Resource (?<key>\w+)\}", RegexOptions.CultureInvariant))
            {
                string key = m.Groups["key"].Value;
                used[key] = used.GetValueOrDefault(key) || m.Groups["kind"].Value == "Static";
            }

            foreach (Match m in Regex.Matches(text, @"\bTarget=""(?<key>\w+)""", RegexOptions.CultureInvariant))
            {
                used.TryAdd(m.Groups["key"].Value, false);
            }

            foreach (Match m in Regex.Matches(text, @"\bx:Key=""(?<key>[\w.]+)""", RegexOptions.CultureInvariant))
            {
                defined.Add(m.Groups["key"].Value);
            }
        }

        List<string> unknown = ctx.Theme!.Write(Path.Combine(output, PlatformTheme.FileName), used.Keys.Where(k => !defined.Contains(k)));
        unknown.RemoveAll(k => ctx.ThemeAliases.ContainsKey(k) || ctx.ThemeAliases.ContainsValue(k));
        ctx.Add(ImportOutcome.Approximated, "XAML-PLATFORM-THEME", 0, "the resources of the source platform's theme the application uses, in light and dark: compare the colors and the text sizes with the original");
        if (unknown.Count > 0)
        {
            string[] fatal = unknown.Where(k => used[k]).ToArray();
            ctx.Add(ImportOutcome.Left, "XAML-PLATFORM-THEME", 0, $"resources no file of the project has: {string.Join(", ", unknown)}. Those of the source platform's theme are to be written or their use removed"
                + (fatal.Length > 0 ? $" ({string.Join(", ", fatal)}: a static reference to a missing resource fails when the XAML is read)" : string.Empty));
        }
    }
}
