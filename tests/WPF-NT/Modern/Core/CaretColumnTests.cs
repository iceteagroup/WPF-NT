// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Documents;

namespace WpfNt.Modern.Tests;

/// <summary>The column that the caret keeps when it moves up and down.</summary>
public sealed class CaretColumnTests : ModernTest
{
    [Test]
    public void TextBox_MovesDownFromACaretThatCodeHasSet()
    {
        var box = new TextBox { AcceptsReturn = true, FontFamily = new System.Windows.Media.FontFamily("Courier New"), Text = "aaaaaaaaaa\naaaaaaaaaa\naaaaaaaaaa\naaaaaaaaaa" };
        Host(box, 300, 200);
        box.Focus();
        EditingCommands.MoveDownByLine.Execute(null, box);
        Equal(11, box.CaretIndex);

        box.CaretIndex = 5;
        EditingCommands.MoveDownByLine.Execute(null, box);
        Equal(16, box.CaretIndex);
        EditingCommands.MoveDownByLine.Execute(null, box);
        Equal(27, box.CaretIndex);
        EditingCommands.MoveUpByLine.Execute(null, box);
        Equal(16, box.CaretIndex);
    }

    [Test]
    public void TextBox_KeepsTheColumnAcrossAShortLine()
    {
        var box = new TextBox { AcceptsReturn = true, FontFamily = new System.Windows.Media.FontFamily("Courier New"), Text = "aaaaaaaaaa\naa\naaaaaaaaaa" };
        Host(box, 300, 200);
        box.Focus();
        box.CaretIndex = 7;
        EditingCommands.MoveDownByLine.Execute(null, box);
        Equal(13, box.CaretIndex);
        EditingCommands.MoveDownByLine.Execute(null, box);
        Equal(21, box.CaretIndex);
        EditingCommands.SelectUpByLine.Execute(null, box);
        EditingCommands.SelectUpByLine.Execute(null, box);
        Equal(7, box.SelectionStart);
        Equal(14, box.SelectionLength);
    }

    [Test]
    public void RichTextBox_MovesDownFromACaretThatCodeHasSet()
    {
        var first = new Run("aaaaaaaaaa");
        var second = new Run("aaaaaaaaaa");
        var box = new RichTextBox(new FlowDocument(new Paragraph(first)) { FontFamily = new System.Windows.Media.FontFamily("Courier New") });
        box.Document.Blocks.Add(new Paragraph(second));
        Host(box, 300, 200);
        box.Focus();
        box.CaretPosition = first.ContentStart;
        EditingCommands.MoveDownByLine.Execute(null, box);
        box.CaretPosition = first.ContentStart.GetPositionAtOffset(5);
        EditingCommands.MoveDownByLine.Execute(null, box);
        Equal(5, second.ContentStart.GetOffsetToPosition(box.CaretPosition));
    }
}
