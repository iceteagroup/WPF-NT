// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Import;

/// <summary>What the converters of one import share.</summary>
public sealed class ImportContext
{
    /// <summary>Initializes a context.</summary>
    public ImportContext(SourceKind kind, ImportReport report)
    {
        Kind = kind;
        Report = report;
    }

    /// <summary>Gets the kind of project.</summary>
    public SourceKind Kind { get; }

    /// <summary>Gets the report.</summary>
    public ImportReport Report { get; }

    /// <summary>
    /// Gets or sets the root namespace of the source framework of a selector-style dialect (its <c>Controls</c>,
    /// <c>Media</c>... namespaces are under it): found from the project (<see cref="SourceDetector"/>).
    /// </summary>
    public string? DialectRoot { get; set; }

    /// <summary>
    /// Gets or sets the root namespace of the platform a WinUI project's own project SDK adds (the first part of an
    /// <c>Sdk="Name.Sdk"</c> attribute that is not Microsoft's): its namespaces, packages and XAML namespaces have no
    /// WPF NT counterpart.
    /// </summary>
    public string? PlatformRoot { get; set; }

    /// <summary>Gets or sets whether the project uses a project SDK of its own that adds implicit usings and packages.</summary>
    public bool PlatformSdk { get; set; }

    /// <summary>Gets the code-behind files (relative, with '/') whose XAML uses x:Bind.</summary>
    public HashSet<string> XBindCodeBehind { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the classes of the project's XAML files (x:Class).</summary>
    public HashSet<string> XamlClasses { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the classes of the project's C# (full names), for templates found by convention.</summary>
    public List<string> Classes { get; } = new();

    /// <summary>Gets the namespaces the project declares (never mapped, even when they start with the framework's name).</summary>
    public HashSet<string> ProjectNamespaces { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether a namespace is the project's own (one it declares, or under one).</summary>
    public bool IsProjectNamespace(string name) =>
        ProjectNamespaces.Contains(name) || ProjectNamespaces.Any(ns => name.StartsWith(ns + ".", StringComparison.Ordinal));

    /// <summary>Whether a namespace (or package id) belongs to the source framework or platform: a part of it is one of their roots.</summary>
    public bool IsSourceFramework(string name)
    {
        if (IsProjectNamespace(name))
        {
            return false;
        }

        foreach (string part in name.Split('.'))
        {
            if ((DialectRoot is { } d && (part == d || (part.StartsWith(d, StringComparison.Ordinal) && part.Length > d.Length && char.IsUpper(part[d.Length]))))
                || (PlatformRoot is { } p && part == p))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the theme resource keys used that WPF NT's themes name differently (an alias dictionary is written).</summary>
    public SortedDictionary<string, string> ThemeAliases { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the aliases that give a color of the application as a brush (<c>TextColor.Brush</c> → <c>TextColor</c>).</summary>
    public SortedDictionary<string, string> BrushAliases { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the source platform's design theme of the application, written as a WPF dictionary; null when it has none.</summary>
    internal Xaml.PlatformTheme? Theme { get; set; }

    /// <summary>Gets or sets whether the converted C# sets the application's or a window's ThemeMode.</summary>
    internal bool ThemeInCode { get; set; }

    /// <summary>Gets or sets the source file being converted (relative to the project).</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>Whether the source is WinUI or UWP.</summary>
    public bool IsWinUI => Kind is SourceKind.WinUI or SourceKind.Uwp;

    /// <summary>Adds a report entry for the current file.</summary>
    public void Add(ImportOutcome outcome, string rule, int line, string message) => Report.Add(outcome, rule, File, line, message);
}
