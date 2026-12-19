// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Media;
using ThemeBuilder.Generator;

namespace ThemeBuilder.Model;

/// <summary>
/// The quick page's edits: an accent color with the shades the base theme derives from it, corner radii, the type scale
/// and the density, each as overrides of the definition.
/// </summary>
public static class QuickEdits
{
    /// <summary>Accent presets.</summary>
    public static readonly (string Name, string Color)[] AccentPresets =
    {
        ("Blue", "#0D6EFD"), ("Indigo", "#4F46E5"), ("Violet", "#7C3AED"), ("Pink", "#DB2777"), ("Red", "#DC2626"),
        ("Orange", "#EA580C"), ("Green", "#15803D"), ("Teal", "#0F766E"), ("Cyan", "#0891B2"), ("Slate", "#334155"),
    };

    /// <summary>
    /// The palette colors a base theme derives from its accent, for an accent color: Bootstrap's primary with its hover,
    /// active, subtle, text and border shades (Bootstrap's own formulas), links and the focus ring; Breeze's focus and
    /// hover decorations and selection.
    /// </summary>
    public static OrderedDictionary<string, ColorValue> AccentPalette(string root, Color c, ResolvedTheme baseTheme)
    {
        string H(Color x) => ColorMath.ToHex(x);
        var p = new OrderedDictionary<string, ColorValue>();
        if (root == "Bootstrap")
        {
            p["Primary"] = new ColorValue(H(c));
            p["PrimaryHover"] = new ColorValue(H(ColorMath.Shade(c, 0.15)));
            p["PrimaryActive"] = new ColorValue(H(ColorMath.Shade(c, 0.2)));
            p["PrimarySubtle"] = new ColorValue(H(ColorMath.Tint(c, 0.8)), H(ColorMath.Shade(c, 0.8)));
            p["PrimaryText"] = new ColorValue(H(ColorMath.Shade(c, 0.6)), H(ColorMath.Tint(c, 0.4)));
            p["PrimaryBorderSubtle"] = new ColorValue(H(ColorMath.Tint(c, 0.6)), H(ColorMath.Shade(c, 0.4)));
            p["Link"] = new ColorValue(H(c), H(ColorMath.Tint(c, 0.4)));
            p["LinkHover"] = new ColorValue(H(ColorMath.Shade(c, 0.2)), H(ColorMath.Tint(ColorMath.Tint(c, 0.4), 0.2)));
            p["FocusRing"] = new ColorValue(H(Color.FromArgb(0x40, c.R, c.G, c.B)));
            p["InputFocusBorder"] = new ColorValue(H(ColorMath.Tint(c, 0.5)));
        }
        else if (root == "Breeze" && baseTheme is not null)
        {
            foreach (string key in baseTheme.Palette.Keys)
            {
                if (key.EndsWith(".DecorationFocus", StringComparison.Ordinal) || key.EndsWith(".DecorationHover", StringComparison.Ordinal)
                    || (key.EndsWith(".ForegroundActive", StringComparison.Ordinal) && !key.StartsWith("Selection.", StringComparison.Ordinal)))
                {
                    p[key] = new ColorValue(H(c));
                }
            }

            p["Selection.BackgroundNormal"] = new ColorValue(H(c));
            p["Selection.BackgroundAlternate"] = new ColorValue(H(ColorMath.Tint(c, 0.53)), H(ColorMath.Shade(c, 0.5)));
            p["Button.BackgroundAlternate"] = new ColorValue(H(ColorMath.Tint(c, 0.53)), H(ColorMath.Shade(c, 0.5)));
        }

        return p;
    }

    /// <summary>The tokens drawn on the accent, which get a dark text color on a light accent.</summary>
    public static readonly string[] OnAccentTokens = { "OnAccent", "DefaultForeground", "SelectionForeground", "CheckMark", "SwitchCheckedKnob" };

    /// <summary>Sets the accent: its palette colors (overrides), and readable text on it.</summary>
    public static void ApplyAccent(BuilderModel model, Color accent, object origin)
    {
        string root = model.RootTheme ?? "Bootstrap";
        OrderedDictionary<string, ColorValue> palette = AccentPalette(root, accent, model.BaseTheme);
        Color on = ColorMath.OnColor(accent);
        model.Edit(
            d =>
            {
                foreach ((string key, ColorValue value) in palette)
                {
                    d.Palette[key] = value;
                }

                foreach (string token in OnAccentTokens)
                {
                    if (on == Colors.White)
                    {
                        d.Tokens.Remove(token);
                    }
                    else if (model.BaseToken(token) is not null)
                    {
                        // Only those the base theme draws in white on the accent.
                        string baseColor = model.BaseTheme is null ? null : ThemeGenerator.Resolve(model.BaseTheme, model.BaseToken(token).Light, false);
                        if (baseColor == "#FFFFFF")
                        {
                            d.Tokens[token] = new ColorValue(ColorMath.ToHex(on));
                        }
                    }
                }
            },
            origin);
    }

    /// <summary>The corner radius of controls, and the others in proportion (small, large, tab headers, focus ring).</summary>
    public static void SetCornerRadius(BuilderModel model, double radius, object origin)
    {
        ResolvedTheme theme = model.Theme;
        double ringOffset = 0;
        if (theme.Metrics.TryGetValue("FocusRingMargin", out MetricValue margin) && double.TryParse(margin.ToString().Split(',')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double m))
        {
            ringOffset = Math.Max(0, -m);
        }

        string F(double v) => ThemeGenerator.FormatNumber(Math.Round(v));
        model.Edit(
            d =>
            {
                d.Metrics["CornerRadius"] = MetricValue.Of(Math.Round(radius));
                d.Metrics["SmallCornerRadius"] = MetricValue.Of(Math.Round(radius * 2 / 3));
                d.Metrics["LargeCornerRadius"] = MetricValue.Of(Math.Round(radius * 4 / 3));
                d.Metrics["TopCornerRadius"] = MetricValue.Of($"{F(radius)},{F(radius)},0,0");
                d.Metrics["FocusRingCornerRadius"] = MetricValue.Of(Math.Round(radius + ringOffset));
            },
            origin,
            coalesce: "CornerRadius");
    }

    private static readonly string[] TypeScale = { "FontSize", "SmallFontSize", "DisplayFontSize", "H1FontSize", "H2FontSize", "H3FontSize", "H4FontSize", "H5FontSize", "H6FontSize", "LeadFontSize" };

    /// <summary>The body font size, and the rest of the type scale in proportion to the base theme's.</summary>
    public static void SetFontSize(BuilderModel model, double size, object origin)
    {
        ResolvedTheme source = model.BaseTheme ?? model.Theme;
        double baseSize = source.Metrics["FontSize"].Number ?? 14;
        model.Edit(
            d =>
            {
                foreach (string metric in TypeScale)
                {
                    double v = source.Metrics[metric].Number ?? baseSize;
                    d.Metrics[metric] = MetricValue.Of(Math.Round(v * size / baseSize, 3));
                }
            },
            origin,
            coalesce: "FontSize");
    }

    private static readonly string[] Paddings = { "ButtonPadding", "InputPadding", "ItemPadding", "MenuItemPadding", "TabPadding" };

    /// <summary>The control height, and the paddings in proportion to the base theme's.</summary>
    public static void SetControlHeight(BuilderModel model, double height, object origin)
    {
        ResolvedTheme source = model.BaseTheme ?? model.Theme;
        double baseHeight = source.Metrics["ControlHeight"].Number ?? 32;
        double f = height / baseHeight;
        model.Edit(
            d =>
            {
                d.Metrics["ControlHeight"] = MetricValue.Of(Math.Round(height));
                foreach (string metric in Paddings)
                {
                    double[] parts = source.Metrics[metric].ToString().Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    d.Metrics[metric] = MetricValue.Of(string.Join(",", parts.Select(v => ThemeGenerator.FormatNumber(Math.Round(v * f)))));
                }
            },
            origin,
            coalesce: "ControlHeight");
    }

    /// <summary>The text colors on their backgrounds that the contrast check rates (minimum: 4.5, disabled text 3).</summary>
    public static readonly (string Label, string Foreground, string Background, double Minimum)[] ContrastPairs =
    {
        ("Text", "ViewForeground", "ViewBackground", 4.5),
        ("Window text", "WindowForeground", "WindowBackground", 4.5),
        ("Field text", "InputForeground", "InputBackground", 4.5),
        ("Muted text", "MutedForeground", "ViewBackground", 4.5),
        ("Disabled text", "DisabledForeground", "DisabledBackground", 3),
        ("Selected text", "SelectionForeground", "SelectionBackground", 4.5),
        ("Button", "ControlForeground", "ControlBackground", 4.5),
        ("Default button", "DefaultForeground", "DefaultBackground", 4.5),
        ("On accent", "OnAccent", "Accent", 4.5),
        ("Headers", "HeaderForeground", "HeaderBackground", 4.5),
        ("Tooltip", "TooltipForeground", "TooltipBackground", 4.5),
        ("Links", "Link", "ViewBackground", 4.5),
    };

    /// <summary>
    /// A pair's contrast ratio in a variant: translucent colors are drawn over what is under them (a background over
    /// the window, text over its background).
    /// </summary>
    public static double Contrast(ResolvedTheme theme, string foreground, string background, bool dark)
    {
        Color window = ColorMath.Parse(theme.TokenColor("WindowBackground", dark));
        Color back = ColorMath.Over(ColorMath.Parse(theme.TokenColor(background, dark)), window);
        Color fore = ColorMath.Over(ColorMath.Parse(theme.TokenColor(foreground, dark)), back);
        return ColorMath.Contrast(fore, back);
    }

    /// <summary>The WCAG rating of a ratio: "AAA" (7), "AA" (4.5), "AA large" (3), or "Fail".</summary>
    public static string Rating(double ratio, double minimum) =>
        ratio >= 7 ? "AAA" : ratio >= 4.5 ? "AA" : ratio >= 3 ? (minimum <= 3 ? "AA" : "AA large") : "Fail";
}
