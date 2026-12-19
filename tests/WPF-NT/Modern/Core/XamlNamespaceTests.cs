// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The modern controls are built-in WPF NT controls: they are in the default WPF XAML namespace. A new control must
/// not take the name of a WPF type that is already in that namespace (WPF's type would win in XAML).
/// </summary>
public sealed class XamlNamespaceTests : ModernTest
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>
    /// Modern types allowed to share a name with a WPF type of the default XAML namespace: none. Choose another name
    /// (the Wisej Timeline control is ActivityTimeline).
    /// </summary>
    private static readonly HashSet<string> s_knownClashes = new(StringComparer.Ordinal);

    [Test]
    public void NoNewNameClashesWithWpf()
    {
        Assembly modern = typeof(KpiPanel).Assembly;
        var wpfNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (Assembly assembly in new[] { typeof(Window).Assembly, typeof(UIElement).Assembly, typeof(DependencyObject).Assembly, typeof(XamlReader).Assembly })
        {
            var namespaces = assembly.GetCustomAttributes<XmlnsDefinitionAttribute>()
                .Where(a => a.XmlNamespace == Presentation)
                .Select(a => a.ClrNamespace)
                .ToHashSet(StringComparer.Ordinal);
            foreach (Type t in assembly.GetExportedTypes().Where(t => !t.IsNested && namespaces.Contains(t.Namespace ?? "")))
            {
                wpfNames.Add(t.Name);
            }
        }

        var mapped = modern.GetCustomAttributes<XmlnsDefinitionAttribute>()
            .Where(a => a.XmlNamespace == Presentation)
            .Select(a => a.ClrNamespace)
            .ToHashSet(StringComparer.Ordinal);
        True(mapped.Contains("System.Windows.Controls"), "WpfNt.Modern maps its controls into the WPF namespace");
        var clashes = modern.GetExportedTypes()
            .Where(t => !t.IsNested && mapped.Contains(t.Namespace ?? "") && wpfNames.Contains(t.Name) && !s_knownClashes.Contains(t.Name))
            .Select(t => t.FullName)
            .ToList();
        True(clashes.Count == 0, "modern types named like WPF types in the default XAML namespace: " + string.Join(", ", clashes));
    }

    [Test]
    public void ModernControlsParseWithoutPrefix()
    {
        var panel = (StackPanel)XamlReader.Parse($$"""
            <StackPanel xmlns="{{Presentation}}">
              <KpiPanel Title="Revenue" />
              <ChipLabel Text="Active" Tone="Success" />
              <SegmentedButton><Segment Text="Day" /></SegmentedButton>
              <ChartView><ChartView.Series><ChartSeries Name="Sales" /></ChartView.Series></ChartView>
            </StackPanel>
            """);
        True(panel.Children[0] is KpiPanel);
        True(panel.Children[1] is ChipLabel { Tone: ChipTone.Success });
        True(panel.Children[2] is SegmentedButton);
        True(panel.Children[3] is ChartView { Series.Count: 1 });
    }

    [Test]
    public void TimelineIsWpfsAndActivityTimelineIsTheControl()
    {
        var panel = (StackPanel)XamlReader.Parse($$"""
            <StackPanel xmlns="{{Presentation}}" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <TextBlock Tag="{x:Type Timeline}" />
              <ActivityTimeline />
            </StackPanel>
            """);
        Equal(typeof(System.Windows.Media.Animation.Timeline), ((TextBlock)panel.Children[0]).Tag);
        True(panel.Children[1] is ActivityTimeline);
    }
}
