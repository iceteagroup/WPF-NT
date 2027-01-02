// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ThemeBuilder.Generator;

/// <summary>
/// The tables of eng/WPF-NT/generate-desktop-themes.py (src/Microsoft.DotNet.Wpf/src/Themes/DesktopShared/
/// theme-tables.json, which that script writes), the shared styles and the built-in definitions, embedded in the builder.
/// </summary>
public static class ThemeTables
{
    private static readonly Assembly s_assembly = typeof(ThemeTables).Assembly;

    static ThemeTables()
    {
        JsonObject tables = JsonNode.Parse(ReadResource("ThemeBuilder.Shared.theme-tables.json")).AsObject();
        Tokens = Strings(tables["tokens"]);
        TokenGroups = tables["tokenGroups"].AsArray().Select(g => (g["name"].GetValue<string>(), Strings(g["tokens"]))).ToArray();
        MetricSections = tables["metrics"].AsArray()
            .Select(s => (s["title"].GetValue<string>(), s["entries"].AsArray().Select(e => (e["name"].GetValue<string>(), e["type"].GetValue<string>())).ToArray()))
            .ToArray();
        MetricTypes = new OrderedDictionary<string, string>();
        foreach ((_, (string Name, string Type)[] entries) in MetricSections)
        {
            foreach ((string name, string type) in entries)
            {
                MetricTypes[name] = type;
            }
        }

        FontWeights = Strings(tables["fontWeights"]);
        ModernTokens = tables["modernTokens"].AsArray().Select(p => (p[0].GetValue<string>(), p[1].GetValue<string>())).ToArray();
        SystemColors = tables["systemColors"].AsArray().Select(p => (p[0].GetValue<string>(), p[1].GetValue<string>())).ToArray();
        StyleOrder = Strings(tables["styleOrder"]);
        ReservedNames = Strings(tables["reservedNames"]);
        BuiltinThemes = Strings(tables["builtinThemes"]);
        SharedStyles = s_assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith("ThemeBuilder.Shared.Styles.", StringComparison.Ordinal))
            .Select(n => n.Substring("ThemeBuilder.Shared.Styles.".Length))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Glyphs = Regex.Matches(SharedStyle("Glyphs.xaml"), "<Geometry x:Key=\"Theme\\.(\\w+)Glyph\">([^<]*)</Geometry>")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value))
            .ToArray();
    }

    /// <summary>The tokens the shared styles use, in order.</summary>
    public static string[] Tokens { get; }

    /// <summary>The tokens in groups (docs/themes/CUSTOM.md).</summary>
    public static (string Name, string[] Tokens)[] TokenGroups { get; }

    /// <summary>The metrics in sections, each with its XAML type.</summary>
    public static (string Title, (string Name, string Type)[] Entries)[] MetricSections { get; }

    public static OrderedDictionary<string, string> MetricTypes { get; }

    public static string[] FontWeights { get; }

    /// <summary>The palette names of the modern controls and the token each takes.</summary>
    public static (string Name, string Token)[] ModernTokens { get; }

    /// <summary>The system brushes the themes set and their tokens.</summary>
    public static (string Key, string Token)[] SystemColors { get; }

    public static string[] StyleOrder { get; }

    public static string[] ReservedNames { get; }

    /// <summary>The built-in definitions ("Bootstrap", "Breeze").</summary>
    public static string[] BuiltinThemes { get; }

    /// <summary>The file names of the shared styles (Themes/DesktopShared/Styles), in ordinal order.</summary>
    public static string[] SharedStyles { get; }

    /// <summary>The shared glyphs ("Check") and their path data.</summary>
    public static (string Name, string Data)[] Glyphs { get; }

    public static string SharedStyle(string file) => ReadResource("ThemeBuilder.Shared.Styles." + file);

    /// <summary>The text of a built-in definition, or null.</summary>
    public static string BuiltinDefinition(string name)
    {
        string builtin = BuiltinThemes.FirstOrDefault(t => t == name);
        return builtin is null ? null : ReadResource("ThemeBuilder.Themes." + builtin + ".theme.json");
    }

    private static string[] Strings(JsonNode node) => node.AsArray().Select(n => n.GetValue<string>()).ToArray();

    private static string ReadResource(string name)
    {
        using Stream stream = s_assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException("no resource " + name);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// A definition with the entries of the definitions it extends, checked: what a theme's dictionaries are generated
/// from.
/// </summary>
public sealed class ResolvedTheme
{
    public string Name { get; init; }

    public string Description { get; init; }

    public string PaletteKeyPrefix { get; set; }

    public bool KdeColorScheme { get; init; }

    /// <summary>The path of the definition, or a file name for one not saved.</summary>
    public string Source { get; init; }

    /// <summary>The name of the theme it extends, or null.</summary>
    public string Extends { get; init; }

    /// <summary>The theme it extends, resolved (its values are the "base" values of an editor), or null.</summary>
    public ResolvedTheme Base { get; init; }

    /// <summary>The folder of the definition's own Styles/*.xaml, or null.</summary>
    public string StylesFolder { get; init; }

    public OrderedDictionary<string, ColorValue> Palette { get; init; }

    public OrderedDictionary<string, ColorValue> Tokens { get; init; }

    public OrderedDictionary<string, MetricValue> Metrics { get; init; }

    public OrderedDictionary<string, string> Glyphs { get; init; }

    /// <summary>The definition's file name.</summary>
    public string DefinitionName => Path.GetFileName(Source);

    /// <summary>The theme under another name (its resource keys: the preview's dictionaries).</summary>
    public ResolvedTheme Renamed(string name) => new()
    {
        Name = name,
        Description = Description,
        PaletteKeyPrefix = name + ".Color.",
        KdeColorScheme = false,
        Source = Source,
        Extends = Extends,
        Base = Base,
        StylesFolder = StylesFolder,
        Palette = Palette,
        Tokens = Tokens,
        Metrics = Metrics,
        Glyphs = Glyphs,
    };

    /// <summary>A token's color in a variant ("#RRGGBB" or "#AARRGGBB").</summary>
    public string TokenColor(string token, bool dark) => ThemeGenerator.Resolve(this, Tokens[token].For(dark), dark);
}

/// <summary>
/// The theme generator of eng/WPF-NT/generate-desktop-themes.py in C#: reads and checks a definition and writes the
/// XAML that script writes, character for character (the builder's self-test compares them).
/// </summary>
public static class ThemeGenerator
{
    /// <summary>The generator named in the files: the script's, so that both write the same files.</summary>
    public const string Script = "eng/WPF-NT/generate-desktop-themes.py";

    private const string Header = "<!-- Copyright (c) Ice Tea Group LLC. Licensed under the MIT license. -->\n";

    private const string RootOpen = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n"
        + "                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n"
        + "                    xmlns:sys=\"clr-namespace:System;assembly=System.Runtime\">\n";

    // The root of a whole theme: its text boxes use a type of WPF NT (root_open of the script).
    private const string ThemeRootOpen = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n"
        + "                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n"
        + "                    xmlns:nt=\"clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework\"\n"
        + "                    xmlns:sys=\"clr-namespace:System;assembly=System.Runtime\">\n";

    private static readonly Dictionary<string, string> AllowedNamespaces = new()
    {
        [""] = "http://schemas.microsoft.com/winfx/2006/xaml/presentation",
        ["x"] = "http://schemas.microsoft.com/winfx/2006/xaml",
        ["sys"] = "clr-namespace:System;assembly=System.Runtime",
        ["nt"] = "clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework",
    };

    public static readonly Regex NameRegex = new(@"^[A-Za-z][A-Za-z0-9_]*$");
    public static readonly Regex ColorRegex = new(@"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$");
    public static readonly Regex PaletteNameRegex = new(@"^[A-Za-z][A-Za-z0-9_.]*$");
    private const string Number = @"-?(\d+(\.\d*)?|\.\d+)";
    public static readonly Regex LengthsRegex = new($@"^\s*{Number}(\s*,\s*{Number}){{0,3}}\s*$");
    public static readonly Regex PathRegex = new(@"^(F[01]\s*)?[MmLlHhVvCcSsQqTtAaZz0-9.,\s+\-eE]+$");

    // ------------------------------------------------------------------------------------------------ definitions

    /// <summary>
    /// Reads a definition with the entries of the one it extends (a built-in theme, or a definition file next to
    /// <paramref name="sourcePath"/>) and checks it.
    /// </summary>
    /// <param name="document">The definition.</param>
    /// <param name="sourcePath">Its path, or a file name when it is not saved.</param>
    /// <param name="builtin">Whether it is one of the built-in themes (which may have their names).</param>
    public static ResolvedTheme Resolve(ThemeDocument document, string sourcePath, bool builtin = false)
    {
        ResolvedTheme theme = Merge(document, sourcePath, new List<string>());
        Validate(theme, builtin);
        return theme;
    }

    /// <summary>Reads a built-in definition ("Bootstrap"), checked.</summary>
    public static ResolvedTheme ResolveBuiltin(string name) =>
        Resolve(ThemeDocument.Parse(ThemeTables.BuiltinDefinition(name), name + ".theme.json"), name + ".theme.json", builtin: true);

    private static ResolvedTheme Merge(ThemeDocument doc, string path, List<string> chain)
    {
        string full = Path.IsPathRooted(path) ? Path.GetFullPath(path) : path;
        if (chain.Contains(full))
        {
            throw new ThemeDefinitionException(Path.GetFileName(path), "extends itself");
        }

        ResolvedTheme baseTheme = null;
        if (doc.Extends is not null)
        {
            if (doc.Extends.Length == 0)
            {
                throw new ThemeDefinitionException(Path.GetFileName(path), "\"extends\" is a theme name or the path of a definition");
            }

            chain.Add(full);
            if (ThemeTables.BuiltinDefinition(doc.Extends) is string text)
            {
                string name = doc.Extends + ".theme.json";
                baseTheme = Merge(ThemeDocument.Parse(text, name), name, chain);
            }
            else
            {
                string folder = Path.IsPathRooted(path) ? Path.GetDirectoryName(full) : Environment.CurrentDirectory;
                string basePath = Path.GetFullPath(Path.Combine(folder, doc.Extends));
                string json;
                try
                {
                    json = File.ReadAllText(basePath);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new ThemeDefinitionException(Path.GetFileName(path), $"\"extends\": cannot read {doc.Extends}: {e.Message}");
                }

                baseTheme = Merge(ThemeDocument.Parse(json, Path.GetFileName(basePath)), basePath, chain);
            }
        }

        static OrderedDictionary<string, T> Over<T>(OrderedDictionary<string, T> under, OrderedDictionary<string, T> over)
        {
            var merged = under is null ? new OrderedDictionary<string, T>() : new OrderedDictionary<string, T>(under);
            foreach ((string key, T value) in over)
            {
                merged[key] = value;
            }

            return merged;
        }

        string styles = Path.IsPathRooted(path) ? Path.Combine(Path.GetDirectoryName(full), "Styles") : null;
        return new ResolvedTheme
        {
            Name = doc.Name,
            Description = doc.Description ?? "",
            PaletteKeyPrefix = doc.PaletteKeyPrefix,
            KdeColorScheme = doc.KdeColorScheme ?? false,
            Source = full,
            Extends = baseTheme?.Name,
            Base = baseTheme,
            StylesFolder = styles is not null && Directory.Exists(styles) ? styles : null,
            Palette = Over(baseTheme?.Palette, doc.Palette),
            Tokens = Over(baseTheme?.Tokens, doc.Tokens),
            Metrics = WithMaterials(Over(baseTheme?.Metrics, doc.Metrics)),
            Glyphs = Over(baseTheme?.Glyphs, doc.Glyphs),
        };
    }

    // A complete definition may leave these out: no material (no key), and the corners of LargeCornerRadius. Their keys
    // are the same in every theme ("Nt.BarMaterial").
    private static OrderedDictionary<string, MetricValue> WithMaterials(OrderedDictionary<string, MetricValue> metrics)
    {
        metrics.TryAdd("BarMaterial", MetricValue.Of("None"));
        metrics.TryAdd("PanelMaterial", MetricValue.Of("None"));
        if (metrics.TryGetValue("LargeCornerRadius", out MetricValue radius))
        {
            metrics.TryAdd("MaterialCornerRadius", radius);
        }

        return metrics;
    }

    private static void Validate(ResolvedTheme theme, bool builtin)
    {
        string src = theme.DefinitionName;
        void Fail(string message) => throw new ThemeDefinitionException(src, message);

        string name = theme.Name;
        if (name is null || !NameRegex.IsMatch(name))
        {
            Fail($"\"name\" is a letter followed by letters, digits or underscores: '{name}'");
        }

        if (ThemeTables.ReservedNames.Contains(name.ToLowerInvariant())
            || (!builtin && ThemeTables.BuiltinThemes.Any(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase))))
        {
            Fail($"\"{name}\" is the name of a theme or theme mode of WPF or WPF NT");
        }

        theme.PaletteKeyPrefix ??= name + ".Color.";
        if (!Regex.IsMatch(theme.PaletteKeyPrefix, @"^[A-Za-z][A-Za-z0-9_.]*\.$"))
        {
            Fail($"\"paletteKeyPrefix\" is a key prefix ending with a dot: '{theme.PaletteKeyPrefix}'");
        }

        foreach ((string key, ColorValue value) in theme.Palette)
        {
            if (!PaletteNameRegex.IsMatch(key))
            {
                Fail($"palette: '{key}' is not a name (letters, digits, underscores and dots)");
            }

            foreach (string v in new[] { value.Light, value.Dark })
            {
                if (v is null || !ColorRegex.IsMatch(v))
                {
                    Fail($"palette: {key}: '{v}' is not \"#RRGGBB\" or \"#AARRGGBB\"");
                }
            }
        }

        var unknown = theme.Tokens.Keys.Where(t => Array.IndexOf(ThemeTables.Tokens, t) < 0).ToList();
        if (unknown.Count > 0)
        {
            Fail("tokens: unknown tokens " + string.Join(", ", unknown));
        }

        var missing = ThemeTables.Tokens.Where(t => !theme.Tokens.ContainsKey(t)).ToList();
        if (missing.Count > 0)
        {
            Fail("tokens without a color: " + string.Join(", ", missing));
        }

        foreach ((string token, ColorValue value) in theme.Tokens)
        {
            ParseReference(src, token, value.Light, theme.Palette);
            ParseReference(src, token, value.Dark, theme.Palette);
        }

        unknown = theme.Metrics.Keys.Where(m => !ThemeTables.MetricTypes.ContainsKey(m)).ToList();
        if (unknown.Count > 0)
        {
            Fail("metrics: unknown metrics " + string.Join(", ", unknown));
        }

        missing = ThemeTables.MetricTypes.Keys.Where(m => !theme.Metrics.ContainsKey(m)).ToList();
        if (missing.Count > 0)
        {
            Fail("metrics without a value: " + string.Join(", ", missing));
        }

        foreach ((string metric, MetricValue value) in theme.Metrics)
        {
            MetricText(src, metric, value);
        }

        foreach ((string glyph, string data) in theme.Glyphs)
        {
            if (!ThemeTables.Glyphs.Any(g => g.Name == glyph))
            {
                Fail($"glyphs: unknown glyph {glyph} (the glyphs are {string.Join(", ", ThemeTables.Glyphs.Select(g => g.Name))})");
            }

            if (data is null || !PathRegex.IsMatch(data))
            {
                Fail($"glyphs: {glyph}: '{data}' is not path data");
            }
        }

        if (theme.KdeColorScheme && name != "Breeze")
        {
            Fail("\"kdeColorScheme\" is the Breeze theme's: only it takes the colors of a KDE color scheme");
        }
    }

    /// <summary>A color reference: (palette name or null, color or null, opacity).</summary>
    public static (string Ref, string Color, double Opacity) ParseReference(string src, string token, string spec, IDictionary<string, ColorValue> palette)
    {
        if (spec is null)
        {
            throw new ThemeDefinitionException(src, $"tokens: {token}: no color reference");
        }

        int at = spec.IndexOf('@');
        string reference = at < 0 ? spec : spec.Substring(0, at);
        double opacity = 1.0;
        if (at >= 0 && at + 1 < spec.Length)
        {
            if (!double.TryParse(spec.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out opacity))
            {
                opacity = -1;
            }

            if (!(opacity >= 0 && opacity <= 1))
            {
                throw new ThemeDefinitionException(src, $"tokens: {token}: the opacity of '{spec}' is a number from 0 to 1");
            }
        }

        if (reference.StartsWith('#'))
        {
            if (!ColorRegex.IsMatch(reference))
            {
                throw new ThemeDefinitionException(src, $"tokens: {token}: '{reference}' is not \"#RRGGBB\" or \"#AARRGGBB\"");
            }

            return (null, reference, opacity);
        }

        if (!palette.ContainsKey(reference))
        {
            throw new ThemeDefinitionException(src, $"tokens: {token}: '{reference}' is not a palette name or a color");
        }

        return (reference, null, opacity);
    }

    /// <summary>The color of a reference in a variant ("#RRGGBB" or "#AARRGGBB").</summary>
    public static string Resolve(ResolvedTheme theme, string spec, bool dark)
    {
        (string reference, string literal, double opacity) = ParseReference(theme.DefinitionName, "?", spec, theme.Palette);
        string color = reference is null ? literal : theme.Palette[reference].For(dark);
        string hex = color.Substring(1).ToUpperInvariant();
        int a = 255;
        string rgb = hex;
        if (hex.Length == 8)
        {
            a = int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            rgb = hex.Substring(2);
        }

        a = (int)Math.Round(a * opacity, MidpointRounding.ToEven);
        return a == 255 ? "#" + rgb : "#" + a.ToString("X2", CultureInfo.InvariantCulture) + rgb;
    }

    /// <summary>A number as the generator writes it: "16", "13.333".</summary>
    public static string FormatNumber(double value) =>
        value == Math.Floor(value) && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A metric's value as XAML text.</summary>
    public static string MetricText(string src, string metric, MetricValue value)
    {
        string type = ThemeTables.MetricTypes[metric];
        void Fail(string message) => throw new ThemeDefinitionException(src, message);
        switch (type)
        {
            case "sys:Double":
                if (value.Number is not double n || n < 0 || double.IsNaN(n) || double.IsInfinity(n))
                {
                    Fail($"metrics: {metric} is a number of pixels (not negative): '{value}'");
                    return null;
                }

                return FormatNumber(n);
            case "Thickness":
            case "CornerRadius":
                string text = value.Number is double d ? FormatNumber(d) : value.Text;
                if (text is null || !LengthsRegex.IsMatch(text) || text.Count(c => c == ',') == 2)
                {
                    Fail($"metrics: {metric} is a {type}: one, two or four numbers (\"8\", \"8,4\", \"8,4,8,4\"): '{value}'");
                }

                return text.Trim();
            case "SurfaceMaterial":
                if (value.Text is not ("None" or "Glass" or "FrostedGlass" or "Acrylic" or "Metal"
                    or "Wood" or "CarbonFiber" or "Leather" or "Paper" or "Stone" or "Plastic" or "Soft" or "Holographic"))
                {
                    Fail($"metrics: {metric} is one of None, Glass, FrostedGlass, Acrylic, Metal, Wood, CarbonFiber, Leather, Paper, Stone, Plastic, Soft, Holographic: '{value}'");
                }

                return value.Text;
            case "FontWeight":
                if (value.Text is null || Array.IndexOf(ThemeTables.FontWeights, value.Text) < 0)
                {
                    Fail($"metrics: {metric} is one of {string.Join(", ", ThemeTables.FontWeights)}: '{value}'");
                }

                return value.Text;
            default:
                if (string.IsNullOrWhiteSpace(value.Text))
                {
                    Fail($"metrics: {metric} is a font family list (\"Segoe UI, Arial\"): '{value}'");
                }

                return Escape(value.Text.Trim());
        }
    }

    // ------------------------------------------------------------------------------------------------------ output

    /// <summary>The palette dictionary of a variant (Resources/Light.xaml of a built-in theme).</summary>
    public static string ColorsXaml(ResolvedTheme theme, bool dark)
    {
        string name = theme.Name, prefix = theme.PaletteKeyPrefix, mode = dark ? "Dark" : "Light";
        var sb = new StringBuilder();
        sb.Append(Header).Append($"<!-- GENERATED by {Script} from {theme.DefinitionName}: the {name} {mode.ToLowerInvariant()} palette. -->\n").Append(RootOpen);
        if (theme.Palette.Count > 0)
        {
            sb.Append($"  <!-- The palette ({prefix}<Name> Color, {prefix}<Name>Brush). -->\n");
        }

        foreach (string key in theme.Palette.Keys)
        {
            string color = Resolve(theme, key, dark);
            sb.Append($"  <Color x:Key=\"{prefix}{key}\">{color}</Color>\n");
            sb.Append($"  <SolidColorBrush x:Key=\"{prefix}{key}Brush\" Color=\"{color}\" />\n");
        }

        var values = ThemeTables.Tokens.ToDictionary(t => t, t => Resolve(theme, theme.Tokens[t].For(dark), dark));
        string Role(string token)
        {
            string reference = theme.Tokens[token].For(dark);
            return reference.StartsWith('#') ? null : reference;
        }

        var roles = theme.KdeColorScheme
            ? ThemeTables.Tokens.Where(t => Role(t) is not null).Select(t => (name + "." + t, Role(t))).ToList()
            : new List<(string, string)>();
        sb.Append($"  <!-- Tokens of the shared styles ({name}.<Token> Color, {name}.<Token>Brush). -->\n");
        foreach (string t in ThemeTables.Tokens)
        {
            sb.Append($"  <Color x:Key=\"{name}.{t}\">{values[t]}</Color>\n");
            sb.Append($"  <SolidColorBrush x:Key=\"{name}.{t}Brush\" Color=\"{values[t]}\" />\n");
        }

        string isDark = dark ? "True" : "False";
        sb.Append($"  <sys:Boolean x:Key=\"{name}.IsDark\">{isDark}</sys:Boolean>\n");
        sb.Append("  <!-- The modern controls (WpfNt.Modern): dark palette defaults, and the palette names with a token. -->\n");
        sb.Append($"  <sys:Boolean x:Key=\"ModernTheme.IsDark\">{isDark}</sys:Boolean>\n");
        foreach ((string modern, string token) in ThemeTables.ModernTokens)
        {
            sb.Append($"  <Color x:Key=\"{modern}\">{values[token]}</Color>\n");
            if (theme.KdeColorScheme && Role(token) is string role)
            {
                roles.Add((modern, role));
            }
        }

        sb.Append("  <!-- System colors, for the parts the theme does not style. -->\n");
        foreach ((string key, string token) in ThemeTables.SystemColors)
        {
            sb.Append($"  <SolidColorBrush x:Key=\"{{x:Static SystemColors.{key}}}\" Color=\"{values[token]}\" />\n");
        }

        if (roles.Count > 0)
        {
            sb.Append("  <!-- The colors derived from KDE roles, for the user's color scheme (KdeColorScheme.Apply). -->\n");
            sb.Append($"  <sys:String x:Key=\"{name}.Roles\">{string.Join(";", roles.Select(r => r.Item1 + "=" + r.Item2))}</sys:String>\n");
        }

        sb.Append("</ResourceDictionary>\n");
        return sb.ToString();
    }

    /// <summary>The metrics dictionary (Resources/Common.xaml of a built-in theme).</summary>
    public static string CommonXaml(ResolvedTheme theme)
    {
        var sb = new StringBuilder(Header);
        string intro = $"GENERATED by {Script} from {theme.DefinitionName}: the metrics of the {theme.Name} theme.";
        sb.Append("<!--\n").Append(Wrap(intro + " " + theme.Description)).Append("\n-->\n").Append(RootOpen);
        foreach ((string title, (string Name, string Type)[] entries) in ThemeTables.MetricSections)
        {
            sb.Append($"\n  <!-- {title} -->\n");
            foreach ((string metric, string type) in entries)
            {
                if (type == "SurfaceMaterial")
                {
                    string material = MetricText(theme.DefinitionName, metric, theme.Metrics[metric]);
                    if (material != "None")
                    {
                        sb.Append($"  <{material}Material x:Key=\"Nt.{metric}\" />\n");
                    }

                    continue;
                }

                sb.Append($"  <{type} x:Key=\"{(metric == "MaterialCornerRadius" ? "Nt." : "Theme.")}{metric}\">{MetricText(theme.DefinitionName, metric, theme.Metrics[metric])}</{type}>\n");
            }
        }

        sb.Append("</ResourceDictionary>\n");
        return sb.ToString();
    }

    /// <summary>
    /// A self-contained theme dictionary (Themes/&lt;Name&gt;.Light.xaml or .Dark.xaml): the palette, the metrics and
    /// every shared style, with the theme's own styles.
    /// </summary>
    public static string ThemeXaml(ResolvedTheme theme, bool dark, bool builtin = false)
    {
        string name = theme.Name, mode = dark ? "Dark" : "Light";
        var styles = new SortedDictionary<string, (string Text, string Label)>(StringComparer.Ordinal);
        foreach (string file in ThemeTables.SharedStyles)
        {
            if (file.EndsWith(".xaml", StringComparison.Ordinal))
            {
                styles[file[..^5]] = (ThemeTables.SharedStyle(file), "DesktopShared/Styles/" + file);
            }
        }

        if (theme.StylesFolder is not null)
        {
            foreach (string path in Directory.GetFiles(theme.StylesFolder, "*.xaml").OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
            {
                string file = Path.GetFileName(path);
                styles[file[..^5]] = (File.ReadAllText(path).TrimStart('﻿'), "Styles/" + file);
            }
        }

        var names = styles.Keys.ToList();
        var ordered = ThemeTables.StyleOrder.Where(names.Contains).Concat(names.Where(n => Array.IndexOf(ThemeTables.StyleOrder, n) < 0)).ToList();
        string sources, colorsLabel, commonLabel;
        if (builtin)
        {
            sources = $"{theme.DefinitionName} (Resources/{mode}.xaml, Resources/Common.xaml),";
            colorsLabel = $"Resources/{mode}.xaml";
            commonLabel = "Resources/Common.xaml";
        }
        else
        {
            sources = theme.DefinitionName + ",";
            colorsLabel = $"{mode} palette ({theme.DefinitionName})";
            commonLabel = $"metrics ({theme.DefinitionName})";
        }

        string extends = theme.Extends is not null ? ", based on " + theme.Extends : "";
        string intro = $"The {name} theme of WPF NT{extends}, {mode.ToLowerInvariant()}. GENERATED by {Script} from {sources} Themes/DesktopShared/Styles/*.xaml and "
            + "Styles/*.xaml: edit those and run the script.";
        var sb = new StringBuilder(Header);
        sb.Append("<!--\n").Append(Wrap(intro)).Append("\n-->\n").Append(ThemeRootOpen);
        sb.Append(Inner(ColorsXaml(theme, dark), colorsLabel, name, colorsLabel));
        sb.Append(Inner(CommonXaml(theme), commonLabel, name, commonLabel));
        foreach (string n in ordered)
        {
            (string text, string label) = styles[n];
            if (n == "Glyphs")
            {
                foreach ((string glyph, string data) in theme.Glyphs)
                {
                    text = Regex.Replace(text, $"(<Geometry x:Key=\"Theme\\.{glyph}Glyph\">)[^<]*(</Geometry>)", m => m.Groups[1].Value + Escape(data.Trim()) + m.Groups[2].Value);
                }
            }

            sb.Append(Inner(text, label, name, label));
        }

        sb.Append("</ResourceDictionary>\n");
        string result = sb.ToString();
        var keys = Regex.Matches(result, "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        var duplicates = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (duplicates.Count > 0)
        {
            throw new ThemeDefinitionException(theme.DefinitionName, $"{name}.{mode}: keys defined twice: {string.Join(", ", duplicates)}");
        }

        return result;
    }

    private static string Inner(string text, string source, string name, string label)
    {
        Match m = Regex.Match(text, @"<ResourceDictionary\b([^>]*)>(.*)</ResourceDictionary>", RegexOptions.Singleline);
        if (!m.Success)
        {
            throw new ThemeDefinitionException(source, "no ResourceDictionary");
        }

        foreach (Match ns in Regex.Matches(m.Groups[1].Value, "xmlns:?(\\w*)=\"([^\"]*)\""))
        {
            if (!AllowedNamespaces.TryGetValue(ns.Groups[1].Value, out string allowed) || allowed != ns.Groups[2].Value)
            {
                throw new ThemeDefinitionException(source, $"namespace {ns.Groups[1].Value}={ns.Groups[2].Value} is not one of the theme's");
            }
        }

        string body = Regex.Replace(m.Groups[2].Value, @"\bTheme\.", name + ".");
        return $"\n  <!-- ===== {label} ===== -->" + body.TrimEnd() + "\n";
    }

    internal static string Wrap(string text, string indent = "  ", int width = 118)
    {
        var lines = new List<string>();
        string line = indent;
        foreach (string word in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length + word.Length + 1 > width && line.Trim().Length > 0)
            {
                lines.Add(line.TrimEnd());
                line = indent;
            }

            line += word + " ";
        }

        if (line.Trim().Length > 0)
        {
            lines.Add(line.TrimEnd());
        }

        return string.Join("\n", lines);
    }

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
