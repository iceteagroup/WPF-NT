// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls.Modern;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml.Linq;

namespace NorthwindDashboard.Controls;

/// <summary>
/// The outline SVG icons of the sample (Assets/Icons/*.svg, Assets/logo.svg), embedded as resources. They are read by
/// the SVG reader of the modern controls (<see cref="VisualSvgIcon"/>: SVG as WPF geometry, <c>currentColor</c> tinted
/// with the text color, like Wisej tints its SVG icons). The modern controls take them as SVG <c>data:</c> URIs
/// (<see cref="SvgUri"/>) and draw them as the same vector geometry.
/// </summary>
public static class SvgIcon
{
    private static readonly ConcurrentDictionary<string, VisualSvgIcon> s_cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<(string, string), string> s_svgUris = new();

    /// <summary>The markup of an icon of Assets/Icons (or "logo" for Assets/logo.svg), or null when there is none.</summary>
    public static string Markup(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        using Stream stream = typeof(SvgIcon).Assembly.GetManifestResourceStream("NorthwindDashboard.Assets." + name + ".svg");
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The icon as geometry (see <see cref="VisualSvgIcon"/>), or null when there is no such icon.</summary>
    public static VisualSvgIcon Get(string name) =>
        string.IsNullOrEmpty(name) ? null : s_cache.GetOrAdd(name, static n => Markup(n) is { } svg ? VisualSvgIcon.Parse(XDocument.Parse(svg)) : null);

    /// <summary>
    /// The SVG of an icon as a URL-encoded <c>data:image/svg+xml</c> URI (with <c>currentColor</c> replaced by
    /// <paramref name="color"/> when one is given), or null when there is no such icon.
    /// </summary>
    public static string SvgUri(string name, string color = null) => s_svgUris.GetOrAdd((name, color), static key =>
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

/// <summary>
/// Draws an icon of the sample (<see cref="SvgIcon"/>) tinted with the inherited text color
/// (<see cref="TextElement.ForegroundProperty"/>), at <see cref="Size"/> pixels.
/// </summary>
public sealed class Icon : FrameworkElement
{
    /// <summary>The icon name (a file of Assets/Icons without extension, or "logo").</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The size of the icon in pixels.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The tint (the text color by default).</summary>
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The icon name (Assets/Icons/&lt;name&gt;.svg).</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>The size of the icon in pixels.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>The tint.</summary>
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
        SvgIcon.Get(Glyph)?.Draw(dc, bounds, Foreground);
    }
}
