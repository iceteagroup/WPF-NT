using System.Windows;
using System.Windows.Media;
var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
Console.WriteLine("TryGetGlyphTypeface: " + tf.TryGetGlyphTypeface(out GlyphTypeface gt));
if (gt != null)
{
    Console.WriteLine("family: " + string.Join(",", gt.FamilyNames.Values) + " file " + gt.FontUri);
    Console.WriteLine("glyph H: " + (gt.CharacterToGlyphMap.TryGetValue('H', out ushort g) ? g : -1) + " adv " + gt.AdvanceWidths[g] + " baseline " + gt.Baseline + " height " + gt.Height);
}
foreach (var f in Fonts.SystemFontFamilies.Take(8)) Console.WriteLine("system family: " + f.Source);
var ft = new FormattedText("Hello", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 20, Brushes.Black, 1.0);
Console.WriteLine($"FormattedText width {ft.Width} height {ft.Height}");
