// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThemeBuilder.Generator;

/// <summary>A definition, or the definition behind a message: an error in a theme definition.</summary>
public sealed class ThemeDefinitionException : Exception
{
    public ThemeDefinitionException(string source, string detail)
        : base(source + ": " + detail)
    {
        Source = source;
        Detail = detail;
    }

    /// <summary>The definition's file name (or "untitled").</summary>
    public new string Source { get; }

    /// <summary>What is wrong, without the file name.</summary>
    public string Detail { get; }
}

/// <summary>
/// A color of the palette (a color) or a token (a color reference: a color or a palette name, either with "@opacity"):
/// one value for both variants, or a value per variant.
/// </summary>
public sealed record ColorValue(string Light, string Dark)
{
    public ColorValue(string both)
        : this(both, both)
    {
    }

    /// <summary>Whether the variants differ (written as {"light", "dark"}).</summary>
    public bool IsPair => Light != Dark;

    public string For(bool dark) => dark ? Dark : Light;

    public ColorValue With(bool dark, string value) => dark ? this with { Dark = value } : this with { Light = value };

    public override string ToString() => IsPair ? $"{Light} / {Dark}" : Light;

    internal JsonNode ToJson() => IsPair ? new JsonObject { ["light"] = Light, ["dark"] = Dark } : JsonValue.Create(Light);

    internal static ColorValue FromJson(JsonNode node, string source, string what)
    {
        switch (node)
        {
            case JsonObject pair:
                if (pair.Count != 2 || !pair.ContainsKey("light") || !pair.ContainsKey("dark"))
                {
                    throw new ThemeDefinitionException(source, what + ": a {\"light\", \"dark\"} pair has those two entries");
                }

                return new ColorValue(Text(pair["light"], source, what), Text(pair["dark"], source, what));
            default:
                return new ColorValue(Text(node, source, what));
        }
    }

    private static string Text(JsonNode node, string source, string what) =>
        node is JsonValue value && value.TryGetValue(out string text)
            ? text
            : throw new ThemeDefinitionException(source, $"{what}: {node?.ToJsonString() ?? "null"} is not a color");
}

/// <summary>A metric's value as the definition has it: a number or text.</summary>
public sealed record MetricValue(double? Number, string Text)
{
    public static MetricValue Of(double number) => new(number, null);

    public static MetricValue Of(string text) => new(null, text);

    /// <summary>
    /// A value typed in an editor: a number for a number, otherwise text (a thickness or corner radius as "8,4", a font
    /// family, a weight).
    /// </summary>
    public static MetricValue Parse(string typed)
    {
        typed = typed.Trim();
        return double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && !typed.Contains(',')
            ? Of(number)
            : Of(typed);
    }

    public override string ToString() => Number is double n ? ThemeGenerator.FormatNumber(n) : Text;

    internal JsonNode ToJson() => Number is double n
        ? (n == Math.Floor(n) && Math.Abs(n) < 1e15 ? JsonValue.Create((long)n) : JsonValue.Create(n))
        : JsonValue.Create(Text);

    internal static MetricValue FromJson(JsonNode node, string source, string metric)
    {
        if (node is JsonValue value)
        {
            if (value.GetValueKind() == JsonValueKind.Number)
            {
                return Of(value.GetValue<double>());
            }

            if (value.TryGetValue(out string text))
            {
                return Of(text);
            }
        }

        throw new ThemeDefinitionException(source, $"metrics: {metric}: {node?.ToJsonString() ?? "null"} is not a number or text");
    }
}

/// <summary>
/// A theme definition as written (docs/themes/CUSTOM.md): this definition's own entries, the entries of the one it
/// extends left out. The order of the entries is kept, so a definition is written back as it was read.
/// </summary>
public sealed class ThemeDocument
{
    public static readonly string[] Fields = { "$schema", "name", "description", "extends", "paletteKeyPrefix", "kdeColorScheme", "palette", "tokens", "metrics", "glyphs" };

    public string Schema { get; set; }

    public string Name { get; set; }

    public string Description { get; set; }

    public string Extends { get; set; }

    public string PaletteKeyPrefix { get; set; }

    public bool? KdeColorScheme { get; set; }

    public OrderedDictionary<string, ColorValue> Palette { get; private set; } = new();

    public OrderedDictionary<string, ColorValue> Tokens { get; private set; } = new();

    public OrderedDictionary<string, MetricValue> Metrics { get; private set; } = new();

    public OrderedDictionary<string, string> Glyphs { get; private set; } = new();

    /// <summary>The number of entries this definition sets (palette colors, tokens, metrics, glyphs).</summary>
    public int EntryCount => Palette.Count + Tokens.Count + Metrics.Count + Glyphs.Count;

    public static ThemeDocument Parse(string json, string source)
    {
        JsonNode root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException e)
        {
            throw new ThemeDefinitionException(source, "cannot read the definition: " + e.Message);
        }

        if (root is not JsonObject obj)
        {
            throw new ThemeDefinitionException(source, "a definition is a JSON object");
        }

        var unknown = obj.Select(p => p.Key).Where(k => Array.IndexOf(Fields, k) < 0).ToList();
        if (unknown.Count > 0)
        {
            throw new ThemeDefinitionException(source, $"unknown fields: {string.Join(", ", unknown)} (a definition has {string.Join(", ", Fields.Skip(1))})");
        }

        var doc = new ThemeDocument
        {
            Schema = Str(obj, "$schema", source),
            Name = Str(obj, "name", source),
            Description = Str(obj, "description", source),
            Extends = Str(obj, "extends", source),
            PaletteKeyPrefix = Str(obj, "paletteKeyPrefix", source),
        };
        if (obj["kdeColorScheme"] is JsonNode kde)
        {
            doc.KdeColorScheme = kde.GetValueKind() switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new ThemeDefinitionException(source, "\"kdeColorScheme\" is true or false"),
            };
        }

        foreach ((string key, JsonNode value) in Section(obj, "palette", source))
        {
            doc.Palette[key] = ColorValue.FromJson(value, source, "palette: " + key);
        }

        foreach ((string key, JsonNode value) in Section(obj, "tokens", source))
        {
            doc.Tokens[key] = ColorValue.FromJson(value, source, "tokens: " + key);
        }

        foreach ((string key, JsonNode value) in Section(obj, "metrics", source))
        {
            doc.Metrics[key] = MetricValue.FromJson(value, source, key);
        }

        foreach ((string key, JsonNode value) in Section(obj, "glyphs", source))
        {
            doc.Glyphs[key] = value is JsonValue v && v.TryGetValue(out string data)
                ? data
                : throw new ThemeDefinitionException(source, $"glyphs: {key}: {value?.ToJsonString() ?? "null"} is not path data");
        }

        return doc;
    }

    private static string Str(JsonObject obj, string field, string source) => obj[field] switch
    {
        null => null,
        JsonValue v when v.TryGetValue(out string s) => s,
        JsonNode other => throw new ThemeDefinitionException(source, $"\"{field}\" is text, not {other.ToJsonString()}"),
    };

    private static IEnumerable<KeyValuePair<string, JsonNode>> Section(JsonObject obj, string field, string source) => obj[field] switch
    {
        null => Enumerable.Empty<KeyValuePair<string, JsonNode>>(),
        JsonObject section => section.ToList(),
        _ => throw new ThemeDefinitionException(source, $"\"{field}\" is an object"),
    };

    public ThemeDocument Clone()
    {
        var copy = (ThemeDocument)MemberwiseClone();
        copy.Palette = new OrderedDictionary<string, ColorValue>(Palette);
        copy.Tokens = new OrderedDictionary<string, ColorValue>(Tokens);
        copy.Metrics = new OrderedDictionary<string, MetricValue>(Metrics);
        copy.Glyphs = new OrderedDictionary<string, string>(Glyphs);
        return copy;
    }

    /// <summary>The definition as JSON: the fields in their usual order, one entry per line in the sections.</summary>
    public string ToJson()
    {
        var fields = new List<(string Key, string Value)>();
        void Add(string key, JsonNode value) => fields.Add((key, value.ToJsonString(WriteOptions)));
        if (Schema is not null)
        {
            Add("$schema", Schema);
        }

        if (Name is not null)
        {
            Add("name", Name);
        }

        if (!string.IsNullOrEmpty(Description))
        {
            Add("description", Description);
        }

        if (!string.IsNullOrEmpty(Extends))
        {
            Add("extends", Extends);
        }

        if (!string.IsNullOrEmpty(PaletteKeyPrefix))
        {
            Add("paletteKeyPrefix", PaletteKeyPrefix);
        }

        if (KdeColorScheme is bool kde)
        {
            Add("kdeColorScheme", kde);
        }

        var sb = new StringBuilder("{\n");
        var sections = new List<(string Key, List<(string, JsonNode)> Entries)>
        {
            ("palette", Palette.Select(p => (p.Key, p.Value.ToJson())).ToList()),
            ("tokens", Tokens.Select(p => (p.Key, p.Value.ToJson())).ToList()),
            ("metrics", Metrics.Select(p => (p.Key, p.Value.ToJson())).ToList()),
            ("glyphs", Glyphs.Select(p => (p.Key, (JsonNode)JsonValue.Create(p.Value))).ToList()),
        };
        var parts = new List<string>();
        foreach ((string key, string value) in fields)
        {
            parts.Add("  " + Quote(key) + ": " + value);
        }

        foreach ((string key, List<(string, JsonNode)> entries) in sections)
        {
            if (entries.Count == 0)
            {
                continue;
            }

            parts.Add("  " + Quote(key) + ": {\n" + string.Join(",\n", entries.Select(e => "    " + Quote(e.Item1) + ": " + Compact(e.Item2))) + "\n  }");
        }

        sb.Append(string.Join(",\n", parts));
        sb.Append("\n}\n");
        return sb.ToString();
    }

    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Quote(string s) => JsonValue.Create(s).ToJsonString(WriteOptions);

    // {"light": "#FFFFFF", "dark": "#000000"} on one line.
    private static string Compact(JsonNode node) => node is JsonObject obj
        ? "{" + string.Join(", ", obj.Select(p => Quote(p.Key) + ": " + p.Value.ToJsonString(WriteOptions))) + "}"
        : node.ToJsonString(WriteOptions);
}
