// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>Line and character indexes of a long <see cref="TextBox"/>.</summary>
public sealed class TextBoxLineIndexTests : ModernTest
{
    [Test]
    public void LineStarts_StayRightInALongText()
    {
        const int Lines = 30000;
        var box = new TextBox { AcceptsReturn = true, Text = string.Join("\n", Enumerable.Range(0, Lines).Select(i => i.ToString("D5"))) };
        Host(box, 300, 200);
        DoEvents();
        Equal(Lines, box.LineCount);
        foreach (int line in new[] { 0, 1, 4000, 4651, 8512, 16312, 25536, 29000, Lines - 1 })
        {
            Equal(line * 6, box.GetCharacterIndexFromLineIndex(line));
            Equal(line, box.GetLineIndexFromCharacterIndex(line * 6));
        }

        box.ScrollToLine(25000);
        DoEvents();
        int first = box.GetFirstVisibleLineIndex(), last = box.GetLastVisibleLineIndex();
        True(first <= 25000 && 25000 <= last, $"line 25000 was scrolled into view, but the visible lines are {first} to {last}");
    }
}
