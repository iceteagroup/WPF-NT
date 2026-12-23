// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Documents;

namespace WpfNt.Modern.Tests;

/// <summary><see cref="RichTextBox.CaretPosition"/> beside a run of spaces.</summary>
public sealed class RichTextBoxCaretInSpacesTests : ModernTest
{
    [Test]
    public void CaretPosition_AtTheStartOfARunOfSpaces_StaysThere()
    {
        foreach (string text in new[] { "ab", "  " })
        {
            var run = new Run(text);
            var box = new RichTextBox(new FlowDocument(new Paragraph { Inlines = { new Run("before"), run, new Run("after") } }));
            Host(box, 300, 100);
            // Forward: the caret belongs to the run after it, not to the end of the one before.
            box.CaretPosition = run.ContentStart.GetPositionAtOffset(0, LogicalDirection.Forward);
            Equal(0, run.ContentStart.GetOffsetToPosition(box.CaretPosition));

            box.CaretPosition = run.ContentStart.GetPositionAtOffset(1);
            Equal(1, run.ContentStart.GetOffsetToPosition(box.CaretPosition));
        }
    }
}
