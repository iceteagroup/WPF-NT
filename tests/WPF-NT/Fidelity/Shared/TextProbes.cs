// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace WpfNt.Fidelity;

/// <summary>A text measurement case (Scenes/text-probes.json): a FormattedText built from these values.</summary>
public sealed class TextProbe
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Sans, Serif or Mono (the corpus fonts).</summary>
    public string Font { get; set; } = "Sans";
    public double Size { get; set; } = 12;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public double MaxWidth { get; set; }
    public double LineHeight { get; set; }
    /// <summary>Left, Right, Center or Justify.</summary>
    public string Alignment { get; set; } = "Left";
    /// <summary>None, CharacterEllipsis or WordEllipsis.</summary>
    public string Trimming { get; set; } = "None";
    public double MaxHeight { get; set; }
}

/// <summary>What WPF reports for a probe: FormattedText metrics, per-character boxes and glyph advances.</summary>
public sealed class TextMeasurement
{
    public string Id { get; set; } = "";
    public double Width { get; set; }
    public double WidthIncludingTrailingWhitespace { get; set; }
    public double Height { get; set; }
    public double Baseline { get; set; }
    public double Extent { get; set; }
    public double OverhangLeading { get; set; }
    public double OverhangTrailing { get; set; }
    public double MinWidth { get; set; }
    /// <summary>Left, top, width and height of each character's highlight box ([] when it has none), rounded to 1/100 DIP.</summary>
    public double[][] Characters { get; set; } = [];
    /// <summary>The font's advance width (DIPs at the probe's size) of each character's nominal glyph.</summary>
    public double[] Advances { get; set; } = [];
}

public static class TextProbes
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    public static List<TextProbe> Load(string scenesRoot) =>
        JsonSerializer.Deserialize<List<TextProbe>>(File.ReadAllText(Path.Combine(scenesRoot, "text-probes.json")), Json) ?? [];

    public static List<TextMeasurement> Measure(string scenesRoot) => Load(scenesRoot).Select(p => Measure(scenesRoot, p)).ToList();

    public static TextMeasurement Measure(string scenesRoot, TextProbe probe)
    {
        string family = probe.Font switch { "Serif" => "Liberation Serif", "Mono" => "Liberation Mono", _ => "Liberation Sans" };
        var typeface = new Typeface(SceneHost.Font(scenesRoot, family), probe.Italic ? FontStyles.Italic : FontStyles.Normal,
            probe.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var text = new FormattedText(probe.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, probe.Size, Brushes.Black, 1.0);
        if (probe.MaxWidth > 0)
        {
            text.MaxTextWidth = probe.MaxWidth;
        }

        if (probe.MaxHeight > 0)
        {
            text.MaxTextHeight = probe.MaxHeight;
        }

        if (probe.LineHeight > 0)
        {
            text.LineHeight = probe.LineHeight;
        }

        text.TextAlignment = Enum.Parse<TextAlignment>(probe.Alignment);
        text.Trimming = Enum.Parse<TextTrimming>(probe.Trimming);

        var result = new TextMeasurement
        {
            Id = probe.Id,
            Width = R(text.Width),
            WidthIncludingTrailingWhitespace = R(text.WidthIncludingTrailingWhitespace),
            Height = R(text.Height),
            Baseline = R(text.Baseline),
            Extent = R(text.Extent),
            OverhangLeading = R(text.OverhangLeading),
            OverhangTrailing = R(text.OverhangTrailing),
            MinWidth = R(text.MinWidth),
        };

        var characters = new double[probe.Text.Length][];
        for (int i = 0; i < probe.Text.Length; i++)
        {
            Geometry? box = text.BuildHighlightGeometry(new Point(0, 0), i, 1);
            Rect bounds = box?.Bounds ?? Rect.Empty;
            characters[i] = bounds.IsEmpty ? [] : [R(bounds.X), R(bounds.Y), R(bounds.Width), R(bounds.Height)];
        }

        result.Characters = characters;
        if (typeface.TryGetGlyphTypeface(out GlyphTypeface glyphs))
        {
            result.Advances = probe.Text.Select(c =>
                glyphs.CharacterToGlyphMap.TryGetValue(c, out ushort glyph) ? R(glyphs.AdvanceWidths[glyph] * probe.Size) : 0).ToArray();
        }

        return result;
    }

    private static double R(double value) => double.IsFinite(value) ? Math.Round(value, 2) : 0;
}
