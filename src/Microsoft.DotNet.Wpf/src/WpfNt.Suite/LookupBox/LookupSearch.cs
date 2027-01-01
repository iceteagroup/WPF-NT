// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Text;

namespace System.Windows.Controls.Suite;

/// <summary>What the user searches for, compared without case and accents.</summary>
internal sealed class LookupSearch
{
    /// <summary>Stands between the columns of an item.</summary>
    internal const char Border = '\u0001';

    // What each character is compared as; 0 is not known yet.
    private static readonly char[] s_folded = new char[char.MaxValue + 1];

    private readonly string[] _words;
    private readonly LookupSearchMode _mode;

    internal LookupSearch(string text, LookupSearchMode mode)
    {
        _mode = mode;
        string folded = Fold(text.Trim());
        _words = mode == LookupSearchMode.Words ? folded.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : folded.Length > 0 ? [folded] : [];
    }

    internal bool IsEmpty => _words.Length == 0;

    /// <summary>A text as it is compared. It is as long as the text, unless that has combined characters.</summary>
    internal static string Fold(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        if (!Ascii.IsValid(text))
        {
            try
            {
                text = text.Normalize(NormalizationForm.FormC);
            }
            catch (ArgumentException)
            {
                // Half a surrogate pair: compared as it is.
            }
        }

        return string.Create(text.Length, text, static (span, from) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                char c = s_folded[from[i]];
                span[i] = c != 0 ? c : Fold(from[i]);
            }
        });
    }

    private static char Fold(char c)
    {
        char result = c;
        if (c >= 0x80 && !char.IsSurrogate(c) && char.IsLetter(c))
        {
            string parts = c.ToString().Normalize(NormalizationForm.FormD);
            bool accents = parts.Length > 1;
            for (int i = 1; i < parts.Length; i++)
            {
                accents &= CharUnicodeInfo.GetUnicodeCategory(parts[i]) == UnicodeCategory.NonSpacingMark;
            }

            result = accents ? parts[0] : c;
        }

        result = char.IsWhiteSpace(result) ? ' ' : char.ToUpperInvariant(result);
        s_folded[c] = result;
        return result;
    }

    /// <summary>Whether an item is found: its columns, folded, with <see cref="Border"/> between them.</summary>
    internal bool Matches(string folded)
    {
        foreach (string word in _words)
        {
            if (!(_mode == LookupSearchMode.StartsWith ? BeginsAColumn(folded, word) : folded.Contains(word, StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool BeginsAColumn(string folded, string word)
    {
        for (int i = folded.IndexOf(word, StringComparison.Ordinal); i >= 0; i = folded.IndexOf(word, i + 1, StringComparison.Ordinal))
        {
            if (i == 0 || folded[i - 1] == Border)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a text begins with what was searched for.</summary>
    internal bool Begins(string folded) => _words.Length > 0 && folded.StartsWith(_words[0], StringComparison.Ordinal);

    /// <summary>The parts of a text that were searched for.</summary>
    internal IEnumerable<(int Start, int Length)> PartsOf(string text)
    {
        string folded = Fold(text);
        if (folded.Length != text.Length)
        {
            // (combined characters: the places aren't those of the text)
            yield break;
        }

        foreach (string word in _words)
        {
            int at = folded.IndexOf(word, StringComparison.Ordinal);
            if (at >= 0 && (_mode != LookupSearchMode.StartsWith || at == 0))
            {
                yield return (at, word.Length);
            }
        }
    }
}
