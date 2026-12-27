// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace WpfNt.Import.Analyzers;

/// <summary>The XAML differences: the project's XAML files are additional files (<c>&lt;AdditionalFiles Include="**/*.xaml" /&gt;</c>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class XamlAnalyzer : DiagnosticAnalyzer
{
    private static readonly string[] s_popups = { "ContextMenu", "ToolTip", "Popup", "Flyout", "MenuFlyout" };

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        Rules.TextBindingTrigger, Rules.SliderMaximum, Rules.ContentStringFormat, Rules.PopupElementName,
        Rules.WrapPanelScroll, Rules.PasswordBinding, Rules.PathStretch);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterAdditionalFileAction(Analyze);
    }

    /// <summary>The diagnostics of a XAML text (also for tests and tools).</summary>
    public static ImmutableArray<Diagnostic> AnalyzeText(string path, string text)
    {
        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        Run(path, SourceText.From(text), builder.Add);
        return builder.ToImmutable();
    }

    private static void Analyze(AdditionalFileAnalysisContext context)
    {
        string path = context.AdditionalFile.Path;
        if (!path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || context.AdditionalFile.GetText(context.CancellationToken) is not { } text)
        {
            return;
        }

        Run(path, text, context.ReportDiagnostic);
    }

    private static void Run(string path, SourceText text, Action<Diagnostic> report)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(text.ToString(), LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return; // the markup compiler reports it
        }

        foreach (XElement el in doc.Descendants())
        {
            string name = el.Name.LocalName;
            Location Where(XObject o)
            {
                var info = (IXmlLineInfo)o;
                int line = Math.Max(0, info.LineNumber - 1), column = Math.Max(0, info.LinePosition - 1);
                if (line >= text.Lines.Count)
                {
                    return Location.None;
                }

                TextLine textLine = text.Lines[line];
                int start = Math.Min(textLine.Start + column, textLine.End);
                return Location.Create(path, new TextSpan(start, textLine.End - start), new LinePositionSpan(new LinePosition(line, column), new LinePosition(line, textLine.End - textLine.Start)));
            }

            foreach (XAttribute attr in el.Attributes())
            {
                string attribute = attr.Name.LocalName;
                string value = attr.Value;
                bool binding = value.StartsWith("{Binding", StringComparison.Ordinal);
                if (!binding)
                {
                    continue;
                }

                if (name == "TextBox" && attribute == "Text" && value.IndexOf("UpdateSourceTrigger", StringComparison.Ordinal) < 0 && value.IndexOf("Mode=OneWay", StringComparison.Ordinal) < 0 && value.IndexOf("Mode=OneTime", StringComparison.Ordinal) < 0)
                {
                    report(Diagnostic.Create(Rules.TextBindingTrigger, Where(attr)));
                }

                if ((attribute == "Content" || attribute == "Header") && value.IndexOf("StringFormat", StringComparison.Ordinal) >= 0)
                {
                    report(Diagnostic.Create(Rules.ContentStringFormat, Where(attr), attribute));
                }

                if (name == "PasswordBox" && attribute == "Password")
                {
                    report(Diagnostic.Create(Rules.PasswordBinding, Where(attr)));
                }

                int elementName = value.IndexOf("ElementName=", StringComparison.Ordinal);
                if (elementName >= 0 && value.IndexOf("Source=", StringComparison.Ordinal) < 0)
                {
                    XElement? popup = el.AncestorsAndSelf().FirstOrDefault(a => s_popups.Any(p => a.Name.LocalName == p || a.Name.LocalName.EndsWith("." + p, StringComparison.Ordinal)));
                    string target = new string(value.Substring(elementName + 12).TakeWhile(c => c != ',' && c != '}' && !char.IsWhiteSpace(c)).ToArray());

                    // A template has its own names, which its popups see too.
                    XElement? template = el.Ancestors().FirstOrDefault(a => a.Name.LocalName.EndsWith("Template", StringComparison.Ordinal) && a.Name.LocalName.IndexOf('.') < 0);
                    bool inTemplate = template is not null && template.Descendants().Any(d => d.Attributes().Any(n => n.Name.LocalName == "Name" && n.Value == target));
                    if (popup is not null && !inTemplate)
                    {
                        report(Diagnostic.Create(Rules.PopupElementName, Where(attr), target, popup.Name.LocalName));
                    }
                }
            }

            if (name == "Slider" && el.Attribute("Maximum") is null && !el.Elements().Any(e => e.Name.LocalName == "Slider.Maximum"))
            {
                report(Diagnostic.Create(Rules.SliderMaximum, Where(el)));
            }

            if ((name == "ListBox" || name == "ListView") && el.Attribute("ScrollViewer.HorizontalScrollBarVisibility") is null
                && el.Descendants().Any(d => d.Name.LocalName == "ItemsPanelTemplate" && d.Elements().Any(p => p.Name.LocalName == "WrapPanel")))
            {
                report(Diagnostic.Create(Rules.WrapPanelScroll, Where(el), name));
            }

            if (name == "Path" && el.Attribute("Data") is not null && el.Attribute("Stretch") is null && (el.Attribute("Width") is not null || el.Attribute("Height") is not null))
            {
                report(Diagnostic.Create(Rules.PathStretch, Where(el)));
            }
        }
    }
}
