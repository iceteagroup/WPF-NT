// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>RichTextBox editing on the managed PTS: typing, paragraphs, selection, formatting commands, clipboard.</summary>
public sealed class RichTextBoxTests : ModernTest
{
    private static readonly string NL = Environment.NewLine;

    private static RichTextBox Box(params Block[] blocks)
    {
        var box = new RichTextBox
        {
            FontFamily = TestFonts.DejaVuSans,
            FontSize = 14,
            Width = 300,
            Height = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        box.Document.Blocks.Clear();
        box.Document.Blocks.AddRange(blocks);
        return box;
    }

    /// <summary>The insertion position <paramref name="index"/> characters into the document.</summary>
    internal static TextPointer At(FlowDocument document, int index)
    {
        TextPointer p = document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        for (int i = 0; i < index; i++)
        {
            p = p.GetNextInsertionPosition(LogicalDirection.Forward);
        }

        return p;
    }

    /// <summary>The center of the character at <paramref name="index"/>, in the client coordinates of the window.</summary>
    private static Point CharacterPoint(RichTextBox box, int index)
    {
        TextPointer p = At(box.Document, index);
        Rect rect = p.GetCharacterRect(LogicalDirection.Forward);
        Rect next = p.GetNextInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Backward);
        var scope = (FrameworkElement)FlowDocumentTests.FindChild<ScrollContentPresenter>(box);
        return PointIn(scope, new Point((rect.Left + next.Left) / 2, rect.Top + (rect.Height / 2)));
    }

    private static string Text(RichTextBox box) => new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text;

    [Test]
    public void Typing_Enter_Backspace()
    {
        RichTextBox box = Box();
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 200);
        Point p = CenterOf(box);
        window.Click(p.X, p.Y);
        DoEvents();
        True(box.IsKeyboardFocusWithin, "focused");
        window.Type("Hello");
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Enter));
        window.Type("World");
        DoEvents();
        Equal("Hello" + NL + "World" + NL, Text(box));
        Equal(2, box.Document.Blocks.Count);

        // Backspace at the start of the second paragraph joins the paragraphs.
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Home));
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Back));
        DoEvents();
        Equal("HelloWorld" + NL, Text(box));
        Equal(1, box.Document.Blocks.Count);
        Snapshot(window, "RichTextBox", "typing");
    }

    [Test]
    public void Bold_Italic_Commands()
    {
        RichTextBox box = Box(new Paragraph(new Run("make this bold and that italic")));
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 200);
        box.Focus();
        DoEvents();
        box.Selection.Select(At(box.Document, 5), At(box.Document, 9));
        Equal("this", box.Selection.Text);
        window.Key(KeyInterop.VirtualKeyFromKey(Key.B), KeyModifiers.Control);
        DoEvents();
        Equal(FontWeights.Bold, box.Selection.GetPropertyValue(TextElement.FontWeightProperty));

        box.Selection.Select(At(box.Document, 19), At(box.Document, 23));
        Equal("that", box.Selection.Text);
        EditingCommands.ToggleItalic.Execute(null, box);
        DoEvents();
        Equal(FontStyles.Italic, box.Selection.GetPropertyValue(TextElement.FontStyleProperty));
        Snapshot(window, "RichTextBox", "bold-italic");
    }

    [Test]
    public void Formatting_Commands()
    {
        RichTextBox box = Box(new Paragraph(new Run("Title")), new Paragraph(new Run("underline me and grow me")));
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 200);
        box.Focus();
        DoEvents();

        // Center the first paragraph.
        box.CaretPosition = At(box.Document, 2);
        window.Key(KeyInterop.VirtualKeyFromKey(Key.E), KeyModifiers.Control);
        DoEvents();
        Equal(TextAlignment.Center, ((Paragraph)box.Document.Blocks.FirstBlock).TextAlignment);

        // Underline and enlarge words of the second paragraph.
        box.Selection.Select(At(box.Document, 6), At(box.Document, 15));
        Equal("underline", box.Selection.Text);
        window.Key(KeyInterop.VirtualKeyFromKey(Key.U), KeyModifiers.Control);
        DoEvents();
        Equal(TextDecorations.Underline, box.Selection.GetPropertyValue(Inline.TextDecorationsProperty));
        box.Selection.Select(At(box.Document, 23), At(box.Document, 27));
        Equal("grow", box.Selection.Text);
        EditingCommands.IncreaseFontSize.Execute(null, box);
        EditingCommands.IncreaseFontSize.Execute(null, box);
        DoEvents();
        True((double)box.Selection.GetPropertyValue(TextElement.FontSizeProperty) > 14, "font size increased");

        // Bold toggled at the caret applies to the text typed next.
        box.CaretPosition = box.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        window.Key(KeyInterop.VirtualKeyFromKey(Key.B), KeyModifiers.Control);
        window.Type(" bold");
        DoEvents();
        TextPointer end = box.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        var typed = new TextRange(end.GetPositionAtOffset(-4), end);
        Equal("bold", typed.Text);
        Equal(FontWeights.Bold, typed.GetPropertyValue(TextElement.FontWeightProperty));
        Snapshot(window, "RichTextBox", "formatting");
    }

    [Test]
    public void Mouse_Selection_And_Caret()
    {
        RichTextBox box = Box(new Paragraph(new Run("Select some words here")));
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 200);
        Point a = CharacterPoint(box, 7);
        a.X -= 3;
        Point b = CharacterPoint(box, 16);
        b.X += 3;
        window.MouseMove(a.X, a.Y);
        window.MouseDown(a.X, a.Y);
        window.MouseMove((a.X + b.X) / 2, a.Y);
        window.MouseMove(b.X, b.Y);
        window.MouseUp(b.X, b.Y);
        DoEvents();
        Equal("some words", box.Selection.Text.TrimEnd()); // word selection takes the trailing space
        Snapshot(window, "RichTextBox", "selection");

        // A click puts the caret there (after the double-click time); typing replaces nothing and inserts.
        Wait(600);
        window.Click(a.X, a.Y);
        DoEvents();
        True(box.Selection.IsEmpty, "caret");
        window.Type("X");
        DoEvents();
        Equal("Select Xsome words here" + NL, Text(box));
    }

    [Test]
    public void Lists_Tables_Undo()
    {
        RichTextBox box = Box(new Paragraph(new Run("first")), new Paragraph(new Run("second")));
        box.Height = 260;
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 300);
        box.Focus();
        box.SelectAll();
        EditingCommands.ToggleBullets.Execute(null, box);
        DoEvents();
        True(box.Document.Blocks.FirstBlock is List, "bulleted list");
        Equal(2, ((List)box.Document.Blocks.FirstBlock).ListItems.Count);

        // Typing at the end of the last item and Enter make a third item.
        box.CaretPosition = box.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Enter));
        window.Type("third");
        DoEvents();
        Equal(3, ((List)box.Document.Blocks.FirstBlock).ListItems.Count);

        // A table typed into.
        var table = FlowDocumentTests.Grid(2, 2, (r, c) => $"cell {r}{c}");
        box.Document.Blocks.Add(table);
        DoEvents();
        TextPointer inCell = ((Paragraph)table.RowGroups[0].Rows[1].Cells[1].Blocks.FirstBlock).ContentEnd;
        box.CaretPosition = inCell;
        window.Type("!");
        DoEvents();
        Equal("cell 11!", new TextRange(table.RowGroups[0].Rows[1].Cells[1].ContentStart, table.RowGroups[0].Rows[1].Cells[1].ContentEnd).Text.Trim());
        Snapshot(window, "RichTextBox", "lists-table");

        // Undo removes the typed character.
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Z), KeyModifiers.Control);
        DoEvents();
        Equal("cell 11", new TextRange(table.RowGroups[0].Rows[1].Cells[1].ContentStart, table.RowGroups[0].Rows[1].Cells[1].ContentEnd).Text.Trim());
    }

    [Test]
    public void Typing_InLongDocument_IsFast()
    {
        var blocks = new List<Block>();
        for (int i = 0; i < 200; i++)
        {
            blocks.Add(new Paragraph(new Run($"Paragraph {i}. " + FlowDocumentTests.Lorem)));
        }

        RichTextBox box = Box(blocks.ToArray());
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 200);
        box.Focus();
        box.CaretPosition = box.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        DoEvents();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 10; i++)
        {
            window.Type("x");
            DoEvents();
        }

        double perKey = watch.Elapsed.TotalMilliseconds / 10;
        Console.WriteLine($"  typing in a 200-paragraph document: {perKey:0} ms per key");
        True(Text(box).StartsWith("xxxxxxxxxxParagraph 0.", StringComparison.Ordinal), "typed");
        True(perKey < Budget(500), $"{perKey} ms per key");

        // The paragraphs kept by the incremental update move with the ones above them.
        double Top(int index) => ((Paragraph)box.Document.Blocks.ElementAt(index)).ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward).Top;
        double before = Top(3);
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Enter));
        DoEvents();
        double after = Top(4);
        True(after > before + 10, $"moved down: {before} -> {after}");
        window.Key(KeyInterop.VirtualKeyFromKey(Key.Back));
        DoEvents();
        Equal(200, box.Document.Blocks.Count);
        Equal(before, Top(3));
    }

    [Test]
    public void Copy_Paste_Rich()
    {
        RichTextBox box = Box(new Paragraph(new Run("plain ")), new Paragraph(new Bold(new Run("bold text"))));
        HeadlessWindow window = Host(new Grid { Children = { box } }, 340, 200);
        box.Focus();
        box.SelectAll();
        window.Key(KeyInterop.VirtualKeyFromKey(Key.C), KeyModifiers.Control);
        DoEvents();
        True(Clipboard.ContainsText(), "text on the clipboard");
        True(Clipboard.ContainsData(DataFormats.Xaml) || Clipboard.ContainsData(DataFormats.Rtf), "rich formats");

        box.CaretPosition = box.Document.ContentEnd;
        window.Key(KeyInterop.VirtualKeyFromKey(Key.V), KeyModifiers.Control);
        DoEvents();
        string text = Text(box);
        True(text.Split("bold text").Length == 3, text);
        int bold = 0;
        foreach (Block block in box.Document.Blocks)
        {
            if (block is Paragraph p)
            {
                foreach (Inline inline in p.Inlines)
                {
                    if (new TextRange(inline.ContentStart, inline.ContentEnd).GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w && w == FontWeights.Bold)
                    {
                        bold++;
                    }
                }
            }
        }

        True(bold >= 2, $"pasted bold run ({bold})");
        Snapshot(window, "RichTextBox", "paste");
    }
}
