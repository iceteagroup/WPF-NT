// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WpfNt.Import;

/// <summary>Finds what a project is written for: WinUI 3, UWP, or a XAML dialect with selector styles (and its root namespace).</summary>
public static class SourceDetector
{
    private static readonly Regex s_using = new(@"^\s*(global\s+)?using\s+(?<ns>[A-Za-z_][\w.]*)\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>Detects the kind of a project from its project file and its sources.</summary>
    /// <param name="projectXml">The project file's text.</param>
    /// <param name="csharp">The C# sources' texts.</param>
    /// <param name="xaml">The XAML sources' texts.</param>
    /// <param name="dialectRoot">The root namespace of a selector-style dialect (null otherwise).</param>
    public static SourceKind Detect(string projectXml, IReadOnlyList<string> csharp, IReadOnlyList<string> xaml, out string? dialectRoot)
    {
        dialectRoot = null;
        string all = string.Join("\n", csharp);
        if (projectXml.Contains("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase) || projectXml.Contains("<UseWinUI>true", StringComparison.OrdinalIgnoreCase)
            || all.Contains("Microsoft.UI.Xaml", StringComparison.Ordinal))
        {
            return SourceKind.WinUI;
        }

        // A project SDK of its own (not Microsoft's) with XAML of the presentation namespace: WinUI built for other platforms
        // (its usings of Microsoft.UI.Xaml are implicit).
        if (PlatformRoot(projectXml) is not null && xaml.Any(x => x.Contains("http://schemas.microsoft.com/winfx/2006/xaml/presentation", StringComparison.Ordinal)))
        {
            return SourceKind.WinUI;
        }

        if (projectXml.Contains("UAP", StringComparison.Ordinal) || projectXml.Contains("UniversalWindowsPlatform", StringComparison.Ordinal) || all.Contains("Windows.UI.Xaml", StringComparison.Ordinal))
        {
            return SourceKind.Uwp;
        }

        bool selectorXaml = xaml.Any(x => x.Contains("Selector=\"", StringComparison.Ordinal) || DefaultNamespace(x) is { } ns && ns.StartsWith("http", StringComparison.Ordinal) && !ns.Contains("schemas.microsoft.com", StringComparison.Ordinal));
        if (!selectorXaml)
        {
            return SourceKind.Unknown;
        }

        dialectRoot = DialectRoot(projectXml, csharp);
        return SourceKind.SelectorXaml;
    }

    /// <summary>
    /// The root namespace of the dialect: a package the project references whose name is a namespace its C# uses (with a
    /// <c>.Controls</c> namespace under it), else the most used root of <c>X.Controls</c> usings that is not .NET's.
    /// </summary>
    public static string? DialectRoot(string projectXml, IReadOnlyList<string> csharp)
    {
        var usings = csharp.SelectMany(c => s_using.Matches(c).Select(m => m.Groups["ns"].Value)).ToList();
        var packages = new List<string>();
        try
        {
            packages = XDocument.Parse(projectXml).Descendants().Where(e => e.Name.LocalName == "PackageReference")
                .Select(e => (string?)e.Attribute("Include") ?? string.Empty).Where(p => p.Length > 0).ToList();
        }
        catch (System.Xml.XmlException)
        {
        }

        string? fromPackages = packages
            .Where(p => usings.Any(u => u == p + ".Controls" || u.StartsWith(p + ".Controls.", StringComparison.Ordinal)))
            .OrderBy(p => p.Length)
            .FirstOrDefault();
        if (fromPackages is not null)
        {
            return fromPackages;
        }

        return usings.Where(u => u.EndsWith(".Controls", StringComparison.Ordinal))
            .Select(u => u.Substring(0, u.Length - ".Controls".Length))
            .Where(r => !r.StartsWith("System", StringComparison.Ordinal) && !r.StartsWith("Microsoft", StringComparison.Ordinal) && !r.StartsWith("Windows", StringComparison.Ordinal) && !r.Contains('.', StringComparison.Ordinal))
            .GroupBy(r => r).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
    }

    /// <summary>
    /// The root namespace of a project SDK of the project's own (<c>&lt;Project Sdk="Name.Sdk"&gt;</c>, not Microsoft's):
    /// such SDKs build a WinUI project for other platforms and add implicit usings and packages of their own.
    /// </summary>
    public static string? PlatformRoot(string projectXml)
    {
        Match m = Regex.Match(projectXml, @"<Project\s[^>]*\bSdk\s*=\s*""(?<sdk>[A-Za-z_][\w]*)\.Sdk(/[^""]*)?""", RegexOptions.CultureInvariant);
        return m.Success && m.Groups["sdk"].Value is not ("Microsoft" or "MSBuild") ? m.Groups["sdk"].Value : null;
    }

    private static string? DefaultNamespace(string xaml)
    {
        Match m = Regex.Match(xaml, @"<[A-Za-z][\w.:]*\s[^>]*?\bxmlns\s*=\s*""(?<ns>[^""]+)""", RegexOptions.CultureInvariant);
        return m.Success ? m.Groups["ns"].Value : null;
    }
}
