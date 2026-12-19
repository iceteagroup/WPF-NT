// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Import.Xaml;

/// <summary>
/// One compound of a style selector (<c>Button.primary:pointerover[IsDefault=True]</c>) and the combinator before it
/// (empty for the first; <c>" "</c> descendant, <c>"&gt;"</c> child, <c>"/template/"</c> a template part).
/// </summary>
internal sealed class SelectorPart
{
    public string Combinator { get; private set; } = string.Empty;

    /// <summary>The type (a prefixed type as <c>local:Card</c>), or null.</summary>
    public string? Type { get; private set; }

    public List<string> Classes { get; } = new();

    public List<string> Pseudos { get; } = new();

    public string? Name { get; private set; }

    /// <summary>The [Property=value] conditions (a null value: [Property] alone).</summary>
    public List<(string Property, string Value)> Attributes { get; } = new();

    /// <summary>Parses a selector; null when it uses what this parser does not know (functions such as :not(), :nth-child()).</summary>
    public static SelectorPart[]? Parse(string selector)
    {
        var parts = new List<SelectorPart>();
        string s = selector.Trim();
        int i = 0;
        string combinator = string.Empty;
        while (i < s.Length)
        {
            // Combinators.
            if (s.AsSpan(i).StartsWith("/template/", StringComparison.Ordinal))
            {
                combinator = "/template/";
                i += 10;
                continue;
            }

            if (s[i] == '>')
            {
                combinator = ">";
                i++;
                continue;
            }

            if (char.IsWhiteSpace(s[i]))
            {
                if (combinator.Length == 0 && parts.Count > 0)
                {
                    combinator = " ";
                }

                i++;
                continue;
            }

            var part = new SelectorPart { Combinator = parts.Count == 0 ? string.Empty : combinator };
            combinator = string.Empty;
            int start = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '|' or '-'))
            {
                i++;
            }

            if (i > start)
            {
                part.Type = s.Substring(start, i - start).Replace('|', ':');
            }

            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '>' && !s.AsSpan(i).StartsWith("/template/", StringComparison.Ordinal))
            {
                char c = s[i];
                if (c is '.' or ':' or '#')
                {
                    i++;
                    int n = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '-'))
                    {
                        i++;
                    }

                    string ident = s.Substring(n, i - n);
                    if (i < s.Length && s[i] == '(')
                    {
                        return null; // a function
                    }

                    if (c == '.')
                    {
                        part.Classes.Add(ident);
                    }
                    else if (c == ':')
                    {
                        part.Pseudos.Add(ident);
                    }
                    else
                    {
                        part.Name = ident;
                    }
                }
                else if (c == '[')
                {
                    int close = s.IndexOf(']', i);
                    if (close < 0)
                    {
                        return null;
                    }

                    string body = s.Substring(i + 1, close - i - 1);
                    int eq = body.IndexOf('=');
                    part.Attributes.Add(eq < 0 ? (body.Trim(), null!) : (body.Substring(0, eq).Trim(), body.Substring(eq + 1).Trim().Trim('\'', '"')));
                    i = close + 1;
                }
                else
                {
                    return null;
                }
            }

            parts.Add(part);
        }

        return parts.ToArray();
    }
}
