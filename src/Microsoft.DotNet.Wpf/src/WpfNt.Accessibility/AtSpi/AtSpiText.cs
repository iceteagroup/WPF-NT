// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Accessibility.AtSpi;

/// <summary>
/// Text boundaries for AT-SPI2's Text interface (<c>GetTextAtOffset</c> and friends, <c>GetStringAtOffset</c>):
/// characters, words, sentences, lines (at line breaks) and paragraphs. Offsets are UTF-16 indices.
/// </summary>
internal static class AtSpiText
{
    // AtspiTextBoundaryType.
    public const uint BoundaryChar = 0;
    public const uint BoundaryWordStart = 1;
    public const uint BoundaryWordEnd = 2;
    public const uint BoundarySentenceStart = 3;
    public const uint BoundarySentenceEnd = 4;
    public const uint BoundaryLineStart = 5;
    public const uint BoundaryLineEnd = 6;

    // AtspiTextGranularity.
    public const uint GranularityChar = 0;
    public const uint GranularityWord = 1;
    public const uint GranularitySentence = 2;
    public const uint GranularityLine = 3;
    public const uint GranularityParagraph = 4;

    public static string Substring(string text, int start, int end)
    {
        if (end < 0 || end > text.Length)
        {
            end = text.Length;
        }

        start = Math.Clamp(start, 0, text.Length);
        return end <= start ? string.Empty : text[start..end];
    }

    /// <summary>The range of the unit at an offset (<c>GetStringAtOffset</c>).</summary>
    public static (int Start, int End) UnitAt(string text, int offset, uint granularity)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        switch (granularity)
        {
            case GranularityChar:
                return offset < text.Length ? (offset, offset + (char.IsHighSurrogate(text[offset]) && offset + 1 < text.Length ? 2 : 1)) : (offset, offset);
            case GranularityWord:
            {
                int start = offset;
                while (start > 0 && IsWord(text[start - 1]))
                {
                    start--;
                }

                int end = offset;
                while (end < text.Length && IsWord(text[end]))
                {
                    end++;
                }

                return (start, end);
            }

            case GranularitySentence:
            {
                int start = offset;
                while (start > 0 && !IsSentenceEnd(text, start - 1))
                {
                    start--;
                }

                int end = offset;
                while (end < text.Length && !IsSentenceEnd(text, end))
                {
                    end++;
                }

                return (start, Math.Min(text.Length, end + 1));
            }

            default:
            {
                int start = offset;
                while (start > 0 && text[start - 1] != '\n')
                {
                    start--;
                }

                int end = offset;
                while (end < text.Length && text[end] != '\n')
                {
                    end++;
                }

                return (start, Math.Min(text.Length, end + 1));
            }
        }
    }

    /// <summary>
    /// <c>GetTextAtOffset</c>/<c>BeforeOffset</c>/<c>AfterOffset</c>: <paramref name="shift"/> is -1 (before), 0 (at)
    /// or 1 (after).
    /// </summary>
    public static (string Text, int Start, int End) TextAt(string text, int offset, uint boundary, int shift)
    {
        uint granularity = boundary switch
        {
            BoundaryChar => GranularityChar,
            BoundaryWordStart or BoundaryWordEnd => GranularityWord,
            BoundarySentenceStart or BoundarySentenceEnd => GranularitySentence,
            _ => GranularityLine,
        };
        (int start, int end) = UnitAt(text, offset, granularity);
        if (granularity == GranularityWord)
        {
            // A word with its following spaces (word start boundaries).
            while (end < text.Length && !IsWord(text[end]) && text[end] != '\n')
            {
                end++;
            }
        }

        if (shift < 0)
        {
            if (start == 0)
            {
                return (string.Empty, 0, 0);
            }

            return TextAt(text, PreviousUnitOffset(text, start, granularity), boundary, 0);
        }

        if (shift > 0)
        {
            if (end >= text.Length)
            {
                return (string.Empty, text.Length, text.Length);
            }

            return TextAt(text, end, boundary, 0);
        }

        return (Substring(text, start, end), start, end);
    }

    private static int PreviousUnitOffset(string text, int start, uint granularity)
    {
        int offset = start - 1;
        if (granularity == GranularityWord)
        {
            while (offset > 0 && !IsWord(text[offset]))
            {
                offset--;
            }
        }

        return Math.Max(0, offset);
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '\'' || char.IsSurrogate(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark;

    private static bool IsSentenceEnd(string text, int i) => text[i] is '.' or '!' or '?' or '\n' && (i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1]));
}
