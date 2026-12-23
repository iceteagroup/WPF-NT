// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>An application loads a font from a file, and then replaces the file with another font.</summary>
public sealed class ReplacedFontFileTests : ModernTest
{
    [Test]
    public void ReplacedFile_ShowsTheNewFont()
    {
        var fonts = Fonts.SystemTypefaces
            .Select(t => t.TryGetGlyphTypeface(out GlyphTypeface g) ? g : null)
            .Where(g => g is not null && g.FontUri.IsFile && g.FontUri.Fragment.Length == 0 && g.FontUri.LocalPath.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) && g.CharacterToGlyphMap.ContainsKey('i'))
            .DistinctBy(g => g.FamilyNames.Values.First())
            .Take(5)
            .Select(g => File.ReadAllBytes(g.FontUri.LocalPath))
            .ToArray();
        string folder = Directory.CreateTempSubdirectory("wpfnt-font").FullName;
        string file = Path.Combine(folder, "font.ttf");
        try
        {
            var widths = new HashSet<double>();
            for (int i = 0; i < fonts.Length; i++)
            {
                // The font in a file of its own, and in the file that is replaced.
                string own = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, $"{i}")).FullName, "font.ttf");
                File.WriteAllBytes(own, fonts[i]);
                File.WriteAllBytes(file, fonts[i]);
                double width = Measure(own);
                widths.Add(width);
                Near(width, Measure(file), 0.01, $"font {i}");
            }

            True(widths.Count > 1, "all fonts have the same width");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static double Measure(string file)
    {
        var text = new TextBlock { Text = "iiiiiiiiiiiiiiii", FontSize = 40, FontFamily = Fonts.GetFontFamilies(new Uri(file)).First() };
        text.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        return text.DesiredSize.Width;
    }
}
