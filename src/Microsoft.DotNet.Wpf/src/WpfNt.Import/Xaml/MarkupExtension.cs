// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text;

namespace WpfNt.Import.Xaml;

/// <summary>
/// A markup extension of an attribute value (<c>{Binding Name, Mode=TwoWay, Converter={StaticResource C}}</c>): its
/// name, positional arguments and named arguments (in order), nested extensions as text. Parsed and written back.
/// </summary>
internal sealed class MarkupExtension
{
    public MarkupExtension(string name) => Name = name;

    public string Name { get; set; }

    public List<string> Positional { get; } = new();

    public List<KeyValuePair<string, string>> Named { get; } = new();

    /// <summary>Whether an attribute value is a markup extension (not an escaped <c>{}</c> literal).</summary>
    public static bool IsExtension(string value) => value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal) && value.TrimEnd().EndsWith('}');

    /// <summary>Parses an extension; null when the text is not one.</summary>
    public static MarkupExtension? Parse(string text)
    {
        text = text.Trim();
        if (!IsExtension(text))
        {
            return null;
        }

        string body = text.Substring(1, text.Length - 2).Trim();
        int i = 0;
        while (i < body.Length && !char.IsWhiteSpace(body[i]) && body[i] != ',')
        {
            i++;
        }

        var ext = new MarkupExtension(body.Substring(0, i));
        foreach (string part in Split(body.Substring(i)))
        {
            string item = part.Trim();
            if (item.Length == 0)
            {
                continue;
            }

            int eq = TopLevelEquals(item);
            if (eq > 0 && IsIdentifier(item.Substring(0, eq).Trim()))
            {
                ext.Named.Add(new KeyValuePair<string, string>(item.Substring(0, eq).Trim(), Unquote(item.Substring(eq + 1).Trim())));
            }
            else
            {
                ext.Positional.Add(Unquote(item));
            }
        }

        return ext;
    }

    /// <summary>Gets a named argument (null when missing).</summary>
    public string? Get(string name) => Named.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.Ordinal)).Value;

    /// <summary>Sets a named argument (replacing it, else adding it at the end).</summary>
    public void Set(string name, string value)
    {
        int i = Named.FindIndex(p => p.Key == name);
        if (i >= 0)
        {
            Named[i] = new KeyValuePair<string, string>(name, value);
        }
        else
        {
            Named.Add(new KeyValuePair<string, string>(name, value));
        }
    }

    /// <summary>Removes a named argument.</summary>
    public bool Remove(string name) => Named.RemoveAll(p => p.Key == name) > 0;

    /// <summary>The path: the first positional argument, else <c>Path=</c>.</summary>
    public string? Path
    {
        get => Positional.Count > 0 ? Positional[0] : Get("Path");
        set
        {
            Remove("Path");
            if (Positional.Count > 0)
            {
                if (string.IsNullOrEmpty(value))
                {
                    Positional.RemoveAt(0);
                }
                else
                {
                    Positional[0] = value!;
                }
            }
            else if (!string.IsNullOrEmpty(value))
            {
                Positional.Insert(0, value!);
            }
        }
    }

    public override string ToString()
    {
        var sb = new StringBuilder("{").Append(Name);
        bool first = true;
        foreach (string p in Positional)
        {
            sb.Append(first ? " " : ", ").Append(Quote(p));
            first = false;
        }

        foreach (KeyValuePair<string, string> p in Named)
        {
            sb.Append(first ? " " : ", ").Append(p.Key).Append('=').Append(Quote(p.Value));
            first = false;
        }

        return sb.Append('}').ToString();
    }

    // Values with a comma or an equals sign outside braces are quoted.
    private static string Quote(string value)
    {
        if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal))
        {
            return value; // a nested extension
        }

        bool needs = value.IndexOfAny(new[] { ',', '=', '{', '}' }) >= 0 || (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])));
        return needs ? "'" + value.Replace("'", "\\'") + "'" : value;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && ((value[0] == '\'' && value[^1] == '\'') || (value[0] == '"' && value[^1] == '"')))
        {
            return value.Substring(1, value.Length - 2).Replace("\\'", "'");
        }

        return value;
    }

    private static bool IsIdentifier(string s) => s.Length > 0 && s.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or ':');

    private static int TopLevelEquals(string item)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = 0; i < item.Length; i++)
        {
            char c = item[i];
            if (c == '\'' && (i == 0 || item[i - 1] != '\\'))
            {
                quoted = !quoted;
            }
            else if (!quoted && c == '{')
            {
                depth++;
            }
            else if (!quoted && c == '}')
            {
                depth--;
            }
            else if (!quoted && depth == 0 && c == '=')
            {
                return i;
            }
        }

        return -1;
    }

    // Splits at top-level commas (not inside braces or quotes).
    private static IEnumerable<string> Split(string s)
    {
        int depth = 0, start = 0;
        bool quoted = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\'' && (i == 0 || s[i - 1] != '\\'))
            {
                quoted = !quoted;
            }
            else if (!quoted && c == '{')
            {
                depth++;
            }
            else if (!quoted && c == '}')
            {
                depth--;
            }
            else if (!quoted && depth == 0 && c == ',')
            {
                yield return s.Substring(start, i - start);
                start = i + 1;
            }
        }

        yield return s.Substring(start);
    }
}
