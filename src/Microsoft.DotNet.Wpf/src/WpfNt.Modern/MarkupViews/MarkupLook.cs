// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

extern alias sdm;

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using DR = System.Drawing;
using SD = sdm::System.Drawing;

namespace System.Windows.Controls.Modern;

/// <summary>
/// What a <see cref="MarkupText"/> looks like: the font and colors of its control. Two looks with the same values are
/// equal, so a text is styled again only when something changed.
/// </summary>
internal sealed record MarkupLook
{
    internal SD.Font Font { get; init; }

    internal SD.FontFamily MonospaceFamily { get; init; }

    internal Color ForeColor { get; init; }

    internal Color LinkColor { get; init; }

    internal Color MutedColor { get; init; }

    internal Color CodeBackColor { get; init; }

    internal Color TableHeaderColor { get; init; }

    internal Color BorderColor { get; init; }

    internal Color AccentColor { get; init; }

    internal Color SelectionColor { get; init; }

    internal string StyleSheet { get; init; }

    /// <summary>The function that colors code, or null.</summary>
    internal Func<string, string, IEnumerable<MarkupHighlight>> CodeHighlighter { get; init; }

    /// <summary>The functions that show tags: the same collection for all looks of a control, which makes its texts again when it changes.</summary>
    internal MarkupTagHandlerCollection TagHandlers { get; init; }

    internal bool RightToLeft { get; init; }

    /// <summary>The names of the fenced blocks shown by a template, joined (part of the equality).</summary>
    internal string ObjectNames { get; init; } = string.Empty;

    internal SD.Markup.MarkupStyle ToStyle(Func<string, SD.Image> images)
    {
        var style = new SD.Markup.MarkupStyle
        {
            ForeColor = ToSdm(ForeColor),
            LinkColor = ToSdm(LinkColor),
            MutedColor = ToSdm(MutedColor),
            CodeBackColor = ToSdm(CodeBackColor),
            BorderColor = ToSdm(BorderColor),
            AccentColor = ToSdm(AccentColor),
            SelectionColor = ToSdm(SelectionColor),
            MonospaceFontFamily = MonospaceFamily,
            RightToLeft = RightToLeft,
            ImageResolver = images,
            StyleSheet = Css(StyleSheet),
        };
        foreach (string name in ObjectNames.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            style.ObjectNames.Add(name);
        }

        if (CodeHighlighter is { } highlighter)
        {
            style.CodeHighlighter = (language, code) => highlighter(language, code)?.Select(h => h.ToSdm());
        }

        foreach ((string name, Func<MarkupTag, MarkupTagContent> handler) in TagHandlers)
        {
            style.TagHandlers[name] = tag => handler(new MarkupTag(tag.Name, tag.Attributes, tag.Text))?.ToSdm();
        }

        return style;
    }

    // SDM draws the headers of Markdown tables in the color of code: the palette has a color for each.
    private string Css(string own) => TableHeaderColor == CodeBackColor
        ? own
        : string.Create(CultureInfo.InvariantCulture, $"th {{ background-color: rgba({TableHeaderColor.R},{TableHeaderColor.G},{TableHeaderColor.B},{TableHeaderColor.A / 255.0:0.###}) }}\n{own}");

    internal static DR.Color ToSdm(Color color) => DR.Color.FromArgb(color.A, color.R, color.G, color.B);
}

/// <summary>The SDM fonts of WPF font families: the font files WPF itself draws the family with.</summary>
internal static class MarkupFonts
{
    private static readonly Dictionary<(FontFamily Family, float Size, bool Bold, bool Italic), SD.Font> s_fonts = new();
    private static readonly Dictionary<FontFamily, SD.FontFamily> s_families = new();

    // The collections of the application's own fonts (their families stay valid as long as the collection lives).
    private static readonly List<SD.Text.PrivateFontCollection> s_collections = new();
    private static readonly FontFamily s_monospace = new("Consolas, Liberation Mono, DejaVu Sans Mono, Courier New, monospace");
    private static readonly object s_lock = new();

    internal static SD.FontFamily Monospace => Family(s_monospace);

    /// <summary>The font of a control, its size in CSS pixels (WPF's device independent units).</summary>
    internal static SD.Font Get(Control control)
    {
        float size = (float)Math.Clamp(control.FontSize, 1, 1000);
        bool bold = control.FontWeight.ToOpenTypeWeight() >= 600;
        bool italic = control.FontStyle != FontStyles.Normal;
        lock (s_lock)
        {
            var key = (control.FontFamily, size, bold, italic);
            if (!s_fonts.TryGetValue(key, out SD.Font font))
            {
                SD.FontStyle style = (bold ? SD.FontStyle.Bold : 0) | (italic ? SD.FontStyle.Italic : 0);
                s_fonts[key] = font = new SD.Font(Family(control.FontFamily), size, style, SD.GraphicsUnit.Pixel);
            }

            return font;
        }
    }

    private static SD.FontFamily Family(FontFamily family)
    {
        lock (s_lock)
        {
            if (!s_families.TryGetValue(family, out SD.FontFamily result))
            {
                s_families[family] = result = Resolve(family);
            }

            return result;
        }
    }

    private static SD.FontFamily Resolve(FontFamily family)
    {
        if (new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out GlyphTypeface glyphs))
        {
            // A font of the application ("./Fonts/#Name") is not known to SDM by name. A family named in XAML has a base URI too.
            if (!glyphs.FontUri.IsFile || family.Source.Contains('#'))
            {
                if (Load(family) is { } own)
                {
                    return own;
                }
            }

            foreach (string name in glyphs.Win32FamilyNames.Values.Concat(glyphs.FamilyNames.Values))
            {
                if (Named(name) is { } installed)
                {
                    return installed;
                }
            }

            if (Load(family) is { } loaded)
            {
                return loaded;
            }
        }

        foreach (string name in (family.Source ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Named(name) is { } named)
            {
                return named;
            }
        }

        return SD.FontFamily.GenericSansSerif;
    }

    private static SD.FontFamily Named(string name)
    {
        try
        {
            var family = new SD.FontFamily(name);

            // SDM can give another family for a name it does not have.
            return string.Equals(family.Name, name, StringComparison.OrdinalIgnoreCase) ? family : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // The regular, bold and italic faces of a family from their files.
    private static SD.FontFamily Load(FontFamily family)
    {
        var collection = new SD.Text.PrivateFontCollection();
        var files = new HashSet<Uri>();
        foreach ((FontWeight weight, FontStyle style) in new[]
        {
            (FontWeights.Normal, FontStyles.Normal), (FontWeights.Bold, FontStyles.Normal),
            (FontWeights.Normal, FontStyles.Italic), (FontWeights.Bold, FontStyles.Italic),
        })
        {
            if (!new Typeface(family, style, weight, FontStretches.Normal).TryGetGlyphTypeface(out GlyphTypeface face) || !files.Add(face.FontUri))
            {
                continue;
            }

            try
            {
                using Stream stream = face.FontUri.IsFile ? File.OpenRead(face.FontUri.LocalPath) : face.GetFontStream();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                byte[] data = copy.ToArray();
                IntPtr memory = Marshal.AllocCoTaskMem(data.Length);
                try
                {
                    Marshal.Copy(data, 0, memory, data.Length);
                    collection.AddMemoryFont(memory, data.Length);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(memory);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or ExternalException)
            {
                // A face that cannot be read: the others are used.
            }
        }

        SD.FontFamily[] families = collection.Families;
        if (families.Length == 0)
        {
            collection.Dispose();
            return null;
        }

        s_collections.Add(collection);
        return families[0];
    }
}
