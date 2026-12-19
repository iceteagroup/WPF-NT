// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls.Modern;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml.Linq;

namespace RelayCrm.Controls;

/// <summary>
/// The Bootstrap Icons of the app (Assets/Icons/*.svg, the icons the Wisej app takes from its BootstrapIcons extension),
/// embedded as resources. The services name icons by their Bootstrap name ("person", "briefcase"; RelayCrm.Core's
/// <c>Icons.Get</c>); WPF elements draw them with <see cref="Icon"/>, the modern controls take them as SVG
/// <c>data:</c> URIs (<see cref="Svg"/>) and draw them as vector geometry tinted with their tone, as Wisej tints its
/// SVG icons.
/// </summary>
public static class Glyphs
{
    private static readonly ConcurrentDictionary<string, VisualSvgIcon> s_icons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<(string, string), string> s_uris = new();

    /// <summary>The markup of an icon, or null when there is none.</summary>
    public static string Markup(string name)
    {
        name = Normalize(name);
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        using Stream stream = typeof(Glyphs).Assembly.GetManifestResourceStream("RelayCrm.Icons." + name + ".svg");
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The icon as geometry, or null when there is no such icon.</summary>
    public static VisualSvgIcon Get(string name) =>
        string.IsNullOrEmpty(name) ? null : s_icons.GetOrAdd(name, static n => Markup(n) is { } svg ? VisualSvgIcon.Parse(XDocument.Parse(svg)) : null);

    /// <summary>
    /// An icon as an SVG <c>data:</c> URI for the icon properties of the modern controls (KpiPanel, EmptyState,
    /// ActivityTimeline, ActionCard, CommandPalette...). With a color, <c>currentColor</c> becomes that color; without
    /// one the control tints the icon. Null when there is no such icon.
    /// </summary>
    public static string Svg(string name, string color = null)
    {
        name = Normalize(name);
        return string.IsNullOrEmpty(name) ? null : s_uris.GetOrAdd((name, color), static key =>
        {
            string svg = Markup(key.Item1);
            if (svg is null)
            {
                return null;
            }

            if (key.Item2 is not null)
            {
                svg = svg.Replace("currentColor", key.Item2, StringComparison.Ordinal);
            }

            return "data:image/svg+xml," + Uri.EscapeDataString(svg);
        });
    }

    // "resource.wx/Wisej.Ext.BootstrapIcons/person.svg", "person.svg" and "person" are the same icon.
    private static string Normalize(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        name = RelayCrm.Services.Icons.NameOf(name);
        int slash = name.LastIndexOf('/');
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        return name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}

/// <summary>An icon as the SVG data URI the modern controls' icon properties take: <c>Icon="{c:Svg funnel}"</c>.</summary>
[System.Windows.Markup.MarkupExtensionReturnType(typeof(string))]
public sealed class SvgExtension : System.Windows.Markup.MarkupExtension
{
    public SvgExtension()
    {
    }

    public SvgExtension(string name) => Name = name;

    /// <summary>The icon name.</summary>
    [System.Windows.Markup.ConstructorArgument("name")]
    public string Name { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Glyphs.Svg(Name);
}

/// <summary>
/// Draws an icon of <see cref="Glyphs"/> tinted with the inherited text color (<see cref="TextElement.ForegroundProperty"/>)
/// at <see cref="Size"/> pixels.
/// </summary>
public sealed class Icon : FrameworkElement
{
    /// <summary>The icon name (a Bootstrap icon name, Assets/Icons/&lt;name&gt;.svg).</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The size of the icon in pixels.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The tint (the text color by default).</summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        double s = Size;
        var bounds = new Rect((ActualWidth - s) / 2, (ActualHeight - s) / 2, s, s);
        Glyphs.Get(Glyph)?.Draw(dc, bounds, Foreground);
    }
}
