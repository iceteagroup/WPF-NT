// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static WpfNt.Import.Xaml.XamlNames;

namespace WpfNt.Import.Xaml;

/// <summary>
/// The resources of the source platform's design theme that an application uses, written as a WPF dictionary
/// (<c>PlatformTheme.xaml</c>): the color roles its palette generator makes from the application's seed colors (light and
/// dark), the spacing and corner scales, the text styles with the application's font settings, and the card styles.
/// </summary>
internal sealed class PlatformTheme
{
    /// <summary>The file written in the converted project.</summary>
    public const string FileName = "PlatformTheme.xaml";

    // Size, line height and weight of the theme's text styles.
    private static readonly Dictionary<string, (double Size, double Line, string Weight)> s_text = new(StringComparer.Ordinal)
    {
        ["DisplayLarge"] = (57, 64, "Normal"), ["DisplayMedium"] = (45, 52, "Normal"), ["DisplaySmall"] = (36, 44, "Normal"),
        ["HeadlineLarge"] = (32, 40, "Normal"), ["HeadlineMedium"] = (28, 36, "Normal"), ["HeadlineSmall"] = (24, 32, "Normal"),
        ["TitleLarge"] = (20, 28, "Normal"), ["TitleMedium"] = (16, 24, "SemiBold"), ["TitleSmall"] = (14, 20, "SemiBold"),
        ["BodyLarge"] = (16, 24, "Normal"), ["BodyMedium"] = (14, 20, "Normal"), ["BodySmall"] = (12, 16, "Normal"),
        ["LabelLarge"] = (14, 20, "Medium"), ["LabelMedium"] = (14, 20, "Normal"), ["LabelSmall"] = (12, 16, "Normal"),
    };

    private readonly Hct _primary;
    private readonly Hct _secondary;
    private readonly Hct _tertiary;
    private readonly Dictionary<string, string> _fonts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _light = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _dark = new(StringComparer.Ordinal);

    private PlatformTheme(Hct primary, Hct? secondary, Hct? tertiary)
    {
        // Without seeds of their own the secondary and tertiary palettes come from the primary's hue.
        _primary = primary;
        _secondary = secondary ?? new Hct(primary.Hue, 16);
        _tertiary = tertiary ?? new Hct((primary.Hue + 60) % 360, 24);
    }

    /// <summary>The name of the theme's element in the source (for the report).</summary>
    public string Element { get; private init; } = string.Empty;

    /// <summary>Whether an element is the platform's design theme that this class writes.</summary>
    public static bool IsTheme(string localName) => localName is "SimpleTheme" or "SimpleToolkitTheme";

    /// <summary>Reads the theme from the application's XAML files; null when there is none (or it has no seed colors).</summary>
    public static PlatformTheme? Read(IEnumerable<string> xamlFiles, string platformRoot, Func<string, string?> findFile)
    {
        foreach (string file in xamlFiles)
        {
            string text = File.ReadAllText(file);
            if (!Regex.IsMatch(text, @"<(\w+:)?Simple(Toolkit)?Theme\b", RegexOptions.CultureInvariant))
            {
                continue;
            }

            XElement? theme;
            try
            {
                theme = XDocument.Parse(text).Descendants().FirstOrDefault(e => IsTheme(e.Name.LocalName) && e.Name.NamespaceName.Contains(platformRoot + ".", StringComparison.Ordinal));
            }
            catch (System.Xml.XmlException)
            {
                continue;
            }

            if (theme is null)
            {
                continue;
            }

            XElement? colors = theme.Descendants().FirstOrDefault(e => e.Name.LocalName == "ThemeColors");
            string? Seed(string name) => (string?)colors?.Attribute(name + "Seed") ?? (string?)colors?.Attribute(name);
            if (Hct.Parse(Seed("Primary")) is not { } primary)
            {
                // The theme's own palette: its purple.
                primary = Hct.Parse("#6750A4")!;
            }

            var read = new PlatformTheme(primary, Hct.Parse(Seed("Secondary")), Hct.Parse(Seed("Tertiary"))) { Element = theme.Name.LocalName };
            foreach (XElement font in theme.Descendants().Where(e => e.Ancestors().Any(a => a.Name.LocalName.EndsWith(".FontOverrideDictionary", StringComparison.Ordinal)) && e.Attribute(X + "Key") is not null))
            {
                read._fonts[(string)font.Attribute(X + "Key")!] = font.Value.Trim();
            }

            string? source = (string?)colors?.Attribute("OverrideSource") ?? (string?)theme.Attribute("ColorOverrideSource");
            if (source is not null && findFile(source.Replace("ms-appx:///", string.Empty, StringComparison.OrdinalIgnoreCase)) is { } overrides)
            {
                read.ReadColors(XDocument.Load(overrides).Root!);
            }

            foreach (XElement inline in theme.Descendants().Where(e => e.Name.LocalName is "ThemeColors.OverrideDictionary" || e.Name.LocalName.EndsWith(".ColorOverrideDictionary", StringComparison.Ordinal)))
            {
                read.ReadColors(inline);
            }

            return read;
        }

        return null;
    }

    private void ReadColors(XElement root)
    {
        foreach (XElement color in root.Descendants().Where(e => e.Name.LocalName == "Color" && e.Attribute(X + "Key") is not null))
        {
            string key = (string)color.Attribute(X + "Key")!;
            string? variant = color.Ancestors().Select(a => (string?)a.Attribute(X + "Key")).FirstOrDefault(k => k is "Light" or "Dark" or "Default");
            if (variant is null or "Light")
            {
                _light[key] = color.Value.Trim();
            }

            if (variant is null or "Dark" or "Default")
            {
                _dark[key] = color.Value.Trim();
            }
        }
    }

    /// <summary>Writes the dictionary with the keys used; the keys the theme has no resource for are returned.</summary>
    public List<string> Write(string path, IEnumerable<string> usedKeys)
    {
        var unknown = new List<string>();
        var light = new List<XElement>();
        var dark = new List<XElement>();
        var scales = new List<XElement>();
        var styles = new List<XElement>();
        var written = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(usedKeys);
        while (queue.Count > 0)
        {
            string key = queue.Dequeue();
            if (!written.Add(key))
            {
                continue;
            }

            if (Role(key) is { } role)
            {
                light.Add(ColorResource(key, _light.GetValueOrDefault(role.Name + "Color") ?? role.Light));
                dark.Add(ColorResource(key, _dark.GetValueOrDefault(role.Name + "Color") ?? role.Dark));
            }
            else if (Scale(key) is { } scale)
            {
                scales.Add(scale);
            }
            else if (s_text.ContainsKey(key))
            {
                styles.Add(TextStyle(key));
            }
            else if (key is "FilledCardContentControlStyle" or "ElevatedCardContentControlStyle" or "OutlinedCardContentControlStyle")
            {
                queue.Enqueue(key == "FilledCardContentControlStyle" ? "SurfaceVariantBrush" : "SurfaceBrush");
                if (key != "FilledCardContentControlStyle")
                {
                    queue.Enqueue("OutlineVariantBrush");
                }

                styles.Add(CardStyle(key));
            }
            else
            {
                unknown.Add(key);
            }
        }

        var root = new XElement(Presentation + "ResourceDictionary", new XAttribute("xmlns", Presentation.NamespaceName), new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "sys", SystemClr), new XAttribute(XNamespace.Xmlns + "m", Modern.NamespaceName),
            new XComment($" The resources of the source platform's {Element} this application uses, with its seed colors and font settings (written by wpf-nt-import). "));
        if (light.Count > 0)
        {
            root.Add(new XElement(Presentation + "ResourceDictionary.MergedDictionaries", new XElement(Modern + "ThemeDictionaries",
                new XElement(Modern + "ThemeDictionaries.Light", new XElement(Presentation + "ResourceDictionary", light.OrderBy(Key, StringComparer.Ordinal))),
                new XElement(Modern + "ThemeDictionaries.Dark", new XElement(Presentation + "ResourceDictionary", dark.OrderBy(Key, StringComparer.Ordinal))))));
        }

        root.Add(scales.OrderBy(Key, StringComparer.Ordinal), styles.OrderBy(Key, StringComparer.Ordinal));
        File.WriteAllText(path, root.ToString() + Environment.NewLine, new UTF8Encoding(true));
        return unknown;
    }

    private static string Key(XElement e) => (string)e.Attribute(X + "Key")!;

    private static XElement ColorResource(string key, string color) => key.EndsWith("Brush", StringComparison.Ordinal)
        ? new XElement(Presentation + "SolidColorBrush", new XAttribute(X + "Key", key), new XAttribute("Color", color))
        : new XElement(Presentation + "Color", new XAttribute(X + "Key", key), color);

    // The color role of a key (PrimaryBrush, PrimaryColor) with its color in the light and the dark theme.
    private (string Name, string Light, string Dark)? Role(string key)
    {
        string? name = key.EndsWith("Brush", StringComparison.Ordinal) ? key.Substring(0, key.Length - 5) : key.EndsWith("Color", StringComparison.Ordinal) ? key.Substring(0, key.Length - 5) : null;
        if (name is null)
        {
            return null;
        }

        string accent = name.Replace("On", string.Empty, StringComparison.Ordinal).Replace("Container", string.Empty, StringComparison.Ordinal);
        Hct? palette = accent switch { "Primary" => _primary, "Secondary" => _secondary, "Tertiary" => _tertiary, _ => null };
        var neutral = new Hct(_primary.Hue, 4);
        var neutralDark = new Hct(_primary.Hue, 6);
        var variant = new Hct(_primary.Hue, 8);
        (string Light, string Dark)? colors = name switch
        {
            "Primary" or "Secondary" or "Tertiary" => (palette!.Tone(40), palette.Tone(80)),
            "OnPrimary" or "OnSecondary" or "OnTertiary" => ("#FFFFFF", palette!.Tone(20)),
            "PrimaryContainer" or "SecondaryContainer" or "TertiaryContainer" => (palette!.Tone(90), palette.Tone(30)),
            "OnPrimaryContainer" or "OnSecondaryContainer" or "OnTertiaryContainer" => (palette!.Tone(10), palette.Tone(90)),
            "PrimaryInverse" => (_primary.Tone(80), _primary.Tone(40)),
            "SurfaceTint" => (_primary.Tone(40), _primary.Tone(80)),
            "Error" => ("#E8312F", "#FFB4AB"),
            "OnError" => ("#FFFFFF", "#690005"),
            "ErrorContainer" => ("#FFDAD6", "#93000A"),
            "OnErrorContainer" => ("#410002", "#FFDAD6"),
            "Background" or "Surface" => ("#FCFCFC", neutralDark.Tone(6)),
            "OnBackground" or "OnSurface" => (neutral.Tone(10), neutralDark.Tone(90)),
            "SurfaceVariant" => (variant.Tone(90), variant.Tone(30)),
            "OnSurfaceVariant" => (variant.Tone(30), variant.Tone(80)),
            "Outline" => (variant.Tone(50), variant.Tone(60)),
            "OutlineVariant" => (variant.Tone(80), variant.Tone(30)),
            "SurfaceInverse" => (neutral.Tone(20), neutralDark.Tone(90)),
            "OnSurfaceInverse" => (neutral.Tone(95), neutralDark.Tone(20)),
            _ => null,
        };
        return colors is { } c ? (name, c.Light, c.Dark) : null;
    }

    // Space200 (8 per hundred), Space200TopThickness, Radius100CornerRadius (4 per hundred).
    private static XElement? Scale(string key)
    {
        Match space = Regex.Match(key, "^Space(?<n>[0-9]{3,4})((?<side>Left|Top|Right|Bottom|Vertical|Horizontal)?(?<t>Thickness))?$", RegexOptions.CultureInvariant);
        if (space.Success)
        {
            string value = (int.Parse(space.Groups["n"].Value, CultureInfo.InvariantCulture) * 8 / 100.0).ToString(CultureInfo.InvariantCulture);
            return !space.Groups["t"].Success
                ? new XElement(XNamespace.Get(SystemClr) + "Double", new XAttribute(X + "Key", key), value)
                : new XElement(Presentation + "Thickness", new XAttribute(X + "Key", key), space.Groups["side"].Value switch
                {
                    "Left" => value + ",0,0,0",
                    "Top" => "0," + value + ",0,0",
                    "Right" => "0,0," + value + ",0",
                    "Bottom" => "0,0,0," + value,
                    "Vertical" => "0," + value,
                    "Horizontal" => value + ",0",
                    _ => value,
                });
        }

        Match radius = Regex.Match(key, "^Radius(?<n>[0-9]{3,4})CornerRadius$", RegexOptions.CultureInvariant);
        return radius.Success
            ? new XElement(Presentation + "CornerRadius", new XAttribute(X + "Key", key), (int.Parse(radius.Groups["n"].Value, CultureInfo.InvariantCulture) * 4 / 100.0).ToString(CultureInfo.InvariantCulture))
            : null;
    }

    private XElement TextStyle(string key)
    {
        (double size, double line, string weight) = s_text[key];
        string family = _fonts.GetValueOrDefault(key + "FontFamily") ?? _fonts.GetValueOrDefault("SimpleFontFamily") ?? "Segoe UI";
        var style = new XElement(Presentation + "Style", new XAttribute(X + "Key", key), new XAttribute("TargetType", "TextBlock"));
        void Set(string property, string value) => style.Add(new XElement(Presentation + "Setter", new XAttribute("Property", property), new XAttribute("Value", value)));
        Set("FontFamily", Family(family));
        Set("FontSize", _fonts.GetValueOrDefault(key + "FontSize") ?? size.ToString(CultureInfo.InvariantCulture));
        Set("FontWeight", _fonts.GetValueOrDefault(key + "FontWeight") ?? weight);
        Set("LineHeight", _fonts.GetValueOrDefault(key + "LineHeight") ?? line.ToString(CultureInfo.InvariantCulture));
        return style;
    }

    // A font of a package (ms-appx:///Fonts/Roboto-Regular.ttf#Roboto) by its family name; the CSS generic names left out.
    private static string Family(string family) => string.Join(", ", family.Split(',').Select(f => f.Trim())
        .Select(f => f.Contains("://", StringComparison.Ordinal) && f.Contains('#', StringComparison.Ordinal) ? f.Substring(f.IndexOf('#', StringComparison.Ordinal) + 1) : f)
        .Where(f => f.Length > 0 && f is not ("system-ui" or "monospace" or "sans-serif" or "serif")).Append("Segoe UI").Distinct(StringComparer.Ordinal));

    private static XElement CardStyle(string key)
    {
        bool filled = key == "FilledCardContentControlStyle";
        XElement Setter(string property, string value) => new(Presentation + "Setter", new XAttribute("Property", property), new XAttribute("Value", value));
        return new XElement(Presentation + "Style", new XAttribute(X + "Key", key), new XAttribute("TargetType", "ContentControl"),
            Setter("Focusable", "False"),
            Setter("HorizontalContentAlignment", "Stretch"),
            Setter("VerticalContentAlignment", "Stretch"),
            Setter("Background", filled ? "{DynamicResource SurfaceVariantBrush}" : "{DynamicResource SurfaceBrush}"),
            filled ? null : Setter("BorderBrush", "{DynamicResource OutlineVariantBrush}"),
            Setter("BorderThickness", filled ? "0" : "1"),
            new XElement(Presentation + "Setter", new XAttribute("Property", "Template"), new XElement(Presentation + "Setter.Value",
                new XElement(Presentation + "ControlTemplate", new XAttribute("TargetType", "ContentControl"),
                    new XElement(Presentation + "Border", new XAttribute("CornerRadius", "8"), new XAttribute("Background", "{TemplateBinding Background}"),
                        new XAttribute("BorderBrush", "{TemplateBinding BorderBrush}"), new XAttribute("BorderThickness", "{TemplateBinding BorderThickness}"), new XAttribute("Padding", "{TemplateBinding Padding}"),
                        new XElement(Presentation + "ContentPresenter", new XAttribute("HorizontalAlignment", "{TemplateBinding HorizontalContentAlignment}"), new XAttribute("VerticalAlignment", "{TemplateBinding VerticalContentAlignment}")))))));
    }

    /// <summary>
    /// A hue and chroma of the HCT color space (CAM16's hue and chroma with CIE L* as the tone), whose tones are a palette:
    /// how the theme's generator makes its colors.
    /// </summary>
    internal sealed class Hct
    {
        private static readonly double[][] s_toXyz = { new[] { 0.41233895, 0.35762064, 0.18051042 }, new[] { 0.2126, 0.7152, 0.0722 }, new[] { 0.01932141, 0.11916382, 0.95034478 } };
        private static readonly double[][] s_fromXyz =
        {
            new[] { 3.2413774792388685, -1.5376652402851851, -0.49885366846268053 }, new[] { -0.9691452513005321, 1.8758853451067872, 0.04156585616912061 },
            new[] { 0.05562093689691305, -0.20395524564742123, 1.0571799111220335 },
        };

        private static readonly double[] s_white = { 95.047, 100, 108.883 };
        private static readonly double[][] s_cam = { new[] { 0.401288, 0.650173, -0.051461 }, new[] { -0.250268, 1.204414, 0.045854 }, new[] { -0.002079, 0.048952, 0.953127 } };
        private static readonly double[][] s_camInverse = { new[] { 1.8620678, -1.0112547, 0.14918678 }, new[] { 0.38752654, 0.62144744, -0.00897398 }, new[] { -0.0158415, -0.03412294, 1.0499644 } };

        // The viewing conditions of the color space: an average surround, a background of L* 50.
        private const double C = 0.69;
        private static readonly double s_adapting = 200 / Math.PI * Luminance(50) / 100;
        private static readonly double s_n = Luminance(50) / 100;
        private static readonly double s_z = 1.48 + Math.Sqrt(s_n);
        private static readonly double s_nbb = 0.725 / Math.Pow(s_n, 0.2);
        private static readonly double s_fl = AdaptationFactor();
        private static readonly double[] s_discount = Discount();
        private static readonly double s_aw = AchromaticWhite();

        public Hct(double hue, double chroma)
        {
            Hue = hue;
            Chroma = chroma;
        }

        public double Hue { get; }

        public double Chroma { get; }

        /// <summary>The hue and chroma of a color (#RRGGBB, #AARRGGBB); null when it is not one.</summary>
        public static Hct? Parse(string? color)
        {
            string hex = color?.Trim().TrimStart('#') ?? string.Empty;
            hex = hex.Length == 8 ? hex.Substring(2) : hex;
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            {
                return null;
            }

            double[] xyz = Multiply(s_toXyz, new[] { Linear(rgb >> 16), Linear((rgb >> 8) & 255), Linear(rgb & 255) });
            double[] cone = Multiply(s_cam, xyz);
            double r = Adapt(cone[0] * s_discount[0]), g = Adapt(cone[1] * s_discount[1]), b = Adapt(cone[2] * s_discount[2]);
            double a = ((11 * r) - (12 * g) + b) / 11;
            double bb = (r + g - (2 * b)) / 9;
            double hue = ((Math.Atan2(bb, a) * 180 / Math.PI) + 360) % 360;
            double j = 100 * Math.Pow(((40 * r) + (20 * g) + b) / 20 * s_nbb / s_aw, C * s_z);
            double eccentricity = 0.25 * (Math.Cos(((hue < 20.14 ? hue + 360 : hue) * Math.PI / 180) + 2) + 3.8);
            double t = 50000.0 / 13 * eccentricity * s_nbb * Math.Sqrt((a * a) + (bb * bb)) / ((((20 * r) + (20 * g) + (21 * b)) / 20) + 0.305);
            return new Hct(hue, Math.Pow(t, 0.9) * Math.Pow(1.64 - Math.Pow(0.29, s_n), 0.73) * Math.Sqrt(j / 100));
        }

        /// <summary>The color of a tone (L*, 0 to 100) in this hue, with its chroma or the most the screen shows.</summary>
        public string Tone(double tone)
        {
            double[] rgb = At(Chroma, tone);
            if (!InGamut(rgb))
            {
                double low = 0, high = Chroma;
                for (int i = 0; i < 25; i++)
                {
                    double middle = (low + high) / 2;
                    if (InGamut(At(middle, tone)))
                    {
                        low = middle;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                rgb = At(low, tone);
            }

            return $"#{Delinear(rgb[0]):X2}{Delinear(rgb[1]):X2}{Delinear(rgb[2]):X2}";
        }

        // The linear RGB of a chroma whose luminance is the tone's.
        private double[] At(double chroma, double tone)
        {
            double y = Luminance(tone), low = 0, high = 100;
            double[] rgb = Array.Empty<double>();
            for (int i = 0; i < 40; i++)
            {
                double j = (low + high) / 2;
                rgb = ToRgb(chroma, j);
                if ((0.2126 * rgb[0]) + (0.7152 * rgb[1]) + (0.0722 * rgb[2]) < y)
                {
                    low = j;
                }
                else
                {
                    high = j;
                }
            }

            return rgb;
        }

        private double[] ToRgb(double chroma, double j)
        {
            double alpha = chroma == 0 || j == 0 ? 0 : chroma / Math.Sqrt(j / 100);
            double t = Math.Pow(alpha / Math.Pow(1.64 - Math.Pow(0.29, s_n), 0.73), 1 / 0.9);
            double hue = Hue * Math.PI / 180;
            double p1 = 0.25 * (Math.Cos(hue + 2) + 3.8) * (50000.0 / 13) * s_nbb;
            double p2 = s_aw * Math.Pow(j / 100, 1 / C / s_z) / s_nbb;
            double gamma = 23 * (p2 + 0.305) * t / ((23 * p1) + (11 * t * Math.Cos(hue)) + (108 * t * Math.Sin(hue)));
            double a = gamma * Math.Cos(hue), b = gamma * Math.Sin(hue);
            double[] cone =
            {
                Unadapt(((460 * p2) + (451 * a) + (288 * b)) / 1403) / s_discount[0],
                Unadapt(((460 * p2) - (891 * a) - (261 * b)) / 1403) / s_discount[1],
                Unadapt(((460 * p2) - (220 * a) - (6300 * b)) / 1403) / s_discount[2],
            };
            return Multiply(s_fromXyz, Multiply(s_camInverse, cone));
        }

        private static bool InGamut(double[] rgb) => rgb.All(v => v is >= -0.02 and <= 100.02);

        private static double Adapt(double v)
        {
            double f = Math.Pow(s_fl * Math.Abs(v) / 100, 0.42);
            return Math.Sign(v) * 400 * f / (f + 27.13);
        }

        private static double Unadapt(double v) =>
            Math.Sign(v) * 100 / s_fl * Math.Pow(Math.Max(0, 27.13 * Math.Abs(v) / (400 - Math.Abs(v))), 1 / 0.42);

        private static double AdaptationFactor()
        {
            double k = 1 / ((5 * s_adapting) + 1), k4 = k * k * k * k;
            return (k4 * s_adapting) + (0.1 * (1 - k4) * (1 - k4) * Math.Cbrt(5 * s_adapting));
        }

        private static double[] Discount()
        {
            double d = Math.Clamp(1 - (1 / 3.6 * Math.Exp((-s_adapting - 42) / 92)), 0, 1);
            return Multiply(s_cam, s_white).Select(w => (d * 100 / w) + 1 - d).ToArray();
        }

        private static double AchromaticWhite()
        {
            double[] w = Multiply(s_cam, s_white);
            return ((2 * Adapt(w[0] * s_discount[0])) + Adapt(w[1] * s_discount[1]) + (0.05 * Adapt(w[2] * s_discount[2]))) * s_nbb;
        }

        // The luminance (0 to 100) of an L*.
        private static double Luminance(double tone)
        {
            double f = (tone + 16) / 116, cube = f * f * f;
            return 100 * (cube > 216.0 / 24389 ? cube : ((116 * f) - 16) / (24389.0 / 27));
        }

        private static double Linear(int channel)
        {
            double v = channel / 255.0;
            return 100 * (v <= 0.040449936 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
        }

        private static int Delinear(double v)
        {
            double n = v / 100;
            return (int)Math.Clamp(Math.Round((n <= 0.0031308 ? n * 12.92 : (1.055 * Math.Pow(n, 1 / 2.4)) - 0.055) * 255), 0, 255);
        }

        private static double[] Multiply(double[][] m, double[] v) => m.Select(r => (r[0] * v[0]) + (r[1] * v[1]) + (r[2] * v[2])).ToArray();
    }
}
