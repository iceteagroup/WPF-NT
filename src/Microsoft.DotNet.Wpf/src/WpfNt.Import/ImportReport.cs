// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;
using System.Text.Json;

namespace WpfNt.Import;

/// <summary>What happened to a construct.</summary>
public enum ImportOutcome
{
    /// <summary>Converted to its WPF NT equivalent.</summary>
    Converted,

    /// <summary>Converted to something close; check the behavior.</summary>
    Approximated,

    /// <summary>Not converted: left for a person (marked in the file).</summary>
    Left,
}

/// <summary>One entry of the report.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Rule">The rule (a stable id, the report's anchor: <c>XAML-BIND</c>).</param>
/// <param name="File">The file, relative to the project.</param>
/// <param name="Line">The line in the source file (1-based; 0: the whole file).</param>
/// <param name="Message">What was done or what to do.</param>
public sealed record ImportEntry(ImportOutcome Outcome, string Rule, string File, int Line, string Message);

/// <summary>The report of an import: <c>IMPORT-REPORT.md</c> and <c>import-report.json</c> in the converted project.</summary>
public sealed class ImportReport
{
    private readonly List<ImportEntry> _entries = new();

    /// <summary>Gets the entries.</summary>
    public IReadOnlyList<ImportEntry> Entries => _entries;

    /// <summary>Gets or sets the kind of project imported.</summary>
    public SourceKind Source { get; set; }

    /// <summary>Gets or sets the converted project's folder.</summary>
    public string OutputPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the source project's path.</summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>Adds an entry.</summary>
    public void Add(ImportOutcome outcome, string rule, string file, int line, string message) => _entries.Add(new ImportEntry(outcome, rule, file, line, message));

    /// <summary>The entries of an outcome.</summary>
    public IEnumerable<ImportEntry> Of(ImportOutcome outcome) => _entries.Where(e => e.Outcome == outcome);

    /// <summary>The anchor of a rule in IMPORT-REPORT.md (what the markers in the converted files point at).</summary>
    public static string Anchor(string rule) => rule.ToLowerInvariant();

    /// <summary>The report as Markdown.</summary>
    public string ToMarkdown()
    {
        var md = new StringBuilder();
        md.AppendLine("# Import report");
        md.AppendLine();
        md.AppendLine($"Imported from {SourceName(Source)}: `{SourcePath}` by wpf-nt-import. See docs/MIGRATION.md of WPF NT for the mappings and the differences.");
        md.AppendLine();
        md.AppendLine($"| Converted | Approximated | Left |");
        md.AppendLine($"|---|---|---|");
        md.AppendLine($"| {Of(ImportOutcome.Converted).Count()} | {Of(ImportOutcome.Approximated).Count()} | {Of(ImportOutcome.Left).Count()} |");
        md.AppendLine();
        md.AppendLine("Left items are marked in the files: `<!-- wpf-nt-import: RULE ... -->` in XAML, `#warning wpf-nt-import: RULE ...` in C#. A build lists only the C# ones as warnings, each naming its rule below; items of the project itself (packages, references) are only in this report.");
        md.AppendLine();
        md.AppendLine("Files are named as in the source project (XAML files of other extensions are .xaml now, .resw files .resx). Lines are the source file's, except for C# left items: the converted file's line of the marker.");
        foreach (ImportOutcome outcome in new[] { ImportOutcome.Left, ImportOutcome.Approximated, ImportOutcome.Converted })
        {
            List<ImportEntry> entries = Of(outcome).ToList();
            md.AppendLine();
            md.AppendLine($"## {outcome} ({entries.Count})");
            foreach (IGrouping<string, ImportEntry> rule in entries.GroupBy(e => e.Rule).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                md.AppendLine();
                md.AppendLine($"### {rule.Key}");
                md.AppendLine();
                // One line for what is said several times of a file; left items are kept apart, one marker each.
                foreach (IGrouping<object, ImportEntry> same in rule.OrderBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Line)
                    .GroupBy(e => outcome == ImportOutcome.Left ? (object)e : (e.File, e.Message)))
                {
                    ImportEntry e = same.First();
                    int[] more = same.Select(s => s.Line).Where(l => l > 0).Distinct().ToArray();
                    if (more.Length > 1)
                    {
                        md.AppendLine($"- `{e.File}` lines {string.Join(", ", more)}: {e.Message}");
                        continue;
                    }

                    string where = e.Line > 0 ? $"{e.File}:{e.Line}" : e.File;
                    md.AppendLine($"- `{where}`: {e.Message}");
                }
            }
        }

        return md.ToString();
    }

    /// <summary>The report as JSON (for tools).</summary>
    public string ToJson() => JsonSerializer.Serialize(new
    {
        source = Source.ToString(),
        sourcePath = SourcePath,
        entries = _entries.Select(e => new { outcome = e.Outcome.ToString(), rule = e.Rule, file = e.File, line = e.Line, message = e.Message }),
    }, new JsonSerializerOptions { WriteIndented = true });

    internal static string SourceName(SourceKind kind) => kind switch
    {
        SourceKind.WinUI => "WinUI 3 (Microsoft.UI.Xaml)",
        SourceKind.Uwp => "UWP (Windows.UI.Xaml)",
        SourceKind.SelectorXaml => "a XAML dialect with selector styles",
        _ => "an unknown kind of project",
    };
}

/// <summary>The kind of project imported.</summary>
public enum SourceKind
{
    /// <summary>Not recognized.</summary>
    Unknown,

    /// <summary>WinUI 3: Microsoft.UI.Xaml.</summary>
    WinUI,

    /// <summary>UWP: Windows.UI.Xaml.</summary>
    Uwp,

    /// <summary>A XAML dialect with its own property system and CSS-like selector styles.</summary>
    SelectorXaml,
}
