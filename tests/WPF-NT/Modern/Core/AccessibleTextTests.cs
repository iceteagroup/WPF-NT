// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WpfNt.Accessibility;
using WpfNt.Accessibility.MacOS;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The text the macOS and iOS accessibility bridges give VoiceOver (<see cref="AccessibleText"/>): lines, characters,
/// formatting, selection, the place of a range on the screen and the character at a point, and edits.
/// </summary>
public sealed class AccessibleTextTests : ModernTest
{
    private static readonly Point s_origin = new(40, 40);

    private static AccessibleText Read(UIElement element, string name = "")
    {
        Rect bounds = element.TransformToAncestor(Window.GetWindow(element)).TransformBounds(new Rect(element.RenderSize));
        bounds.Offset(s_origin.X, s_origin.Y);
        return AccessibleText.Create(UIElementAutomationPeer.CreatePeerForElement(element), element, name, s_origin, 1, bounds);
    }

    private static string[] Lines(AccessibleText text) =>
        Enumerable.Range(0, text.LineCount).Select(i => text.Substring(text.LineRange(i).Start, text.LineContentEnd(i))).ToArray();

    // Every character is found again at the middle of its rectangle, and lines go down.
    private static void CheckGeometry(AccessibleText text)
    {
        double top = double.MinValue;
        for (int line = 0; line < text.LineCount; line++)
        {
            for (int i = text.LineRange(line).Start; i < text.LineContentEnd(line); i = text.Next(i))
            {
                Rect r = text.Bounds(i, text.Next(i)).Single();
                if (r.Width <= 0)
                {
                    continue; // a list marker
                }

                True(r.Height > 5, $"character {i} has a height: {r}");
                Equal(i, text.IndexAt(new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2))));
                True(r.Y > top, $"line {line} is below the line before");
            }

            top = text.Bounds(text.LineRange(line).Start, text.LineRange(line).Start).Single().Y;
        }
    }

    [Test]
    public void TextBox_WrappedLinesCharactersAndSelection()
    {
        var box = new TextBox { Text = "The quick brown fox jumps over the lazy dog\r\ne\u0301 \U0001F600!", TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontWeight = FontWeights.Bold };
        Host(new Grid { Children = { box } }, 160, 160);
        box.Select(4, 5);
        AccessibleText text = Read(box);
        True(text.LineCount >= 3, $"{text.LineCount} lines");
        Equal(box.Text, string.Concat(Enumerable.Range(0, text.LineCount).Select(i => text.Substring(text.LineRange(i).Start, text.LineRange(i).End))));
        Equal((4, 9), (text.SelectionStart, text.SelectionEnd));
        CheckGeometry(text);

        // A letter with its accent, an emoji and a line break are one character each.
        int last = box.Text.IndexOf('\n') + 1;
        Equal((last, last + 2), text.CharacterAt(last + 1));
        Equal((last + 3, last + 5), text.CharacterAt(last + 4));
        Equal(last + 3, text.Previous(last + 5));
        Equal((last - 2, last), text.CharacterAt(last - 1));
        Equal(text.LineCount - 1, text.LineOf(text.Length));
        True(text.Runs.Single().Attributes is { Bold: true, Italic: false }, "bold");

        // A range over two lines has a rectangle in each, and they match the control's.
        Equal(2, text.Bounds(text.LineRange(1).Start - 2, text.LineRange(1).Start + 2).Count);
        Rect expected = box.GetRectFromCharacterIndex(4);
        Point corner = box.PointToScreen(expected.TopLeft);
        Near(corner.X, text.Bounds(4, 5)[0].X, 0.01);
        Near(corner.Y, text.Bounds(4, 5)[0].Y, 0.01);
    }

    [Test]
    public void TextBox_FrozenHasTheVisibleLinesOnly()
    {
        var box = new TextBox { Text = string.Join("\r\n", Enumerable.Range(1, 200).Select(i => "Line " + i)), AcceptsReturn = true, Height = 100 };
        Host(new Grid { Children = { box } }, 200, 140);
        box.ScrollToLine(100);
        DoEvents();
        box.CaretIndex = box.GetCharacterIndexFromLineIndex(100) + 3;
        DoEvents();
        AccessibleText live = Read(box);
        AccessibleText frozen = Read(box).Freeze(characters: true);
        Equal(200, frozen.LineCount);
        Equal(live.VisibleRange(), frozen.VisibleRange());
        int first = frozen.LineOf(frozen.VisibleRange().Start);
        int last = frozen.LineOf(frozen.VisibleRange().End - 1);
        True(first >= 90 && last <= 110 && first <= 100 && last >= 100, $"visible lines {first} to {last}");
        int caret = live.Caret;
        Equal(live.Bounds(caret, caret + 2).Single(), frozen.Bounds(caret, caret + 2).Single());
        Rect r = frozen.Bounds(caret, caret + 1).Single();
        Equal(caret, frozen.IndexAt(new Point(r.X + (r.Width / 2), r.Y + (r.Height / 2))));
        Equal(0, frozen.Bounds(0, 4).Count); // scrolled out: not measured
        Equal("Line 200", Lines(frozen)[^1]);
    }

    [Test]
    public void TextBox_SelectAndReplace()
    {
        var box = new TextBox { Text = "one two three" };
        Host(new Grid { Children = { box } }, 200, 60);
        True(AccessibleText.Select(box, 4, 7), "selects");
        Equal("two", box.SelectedText);
        True(AccessibleText.Replace(box, 4, 7, "2"), "replaces");
        Equal("one 2 three", box.Text);
        Equal((5, 0), (box.CaretIndex, box.SelectionLength));
        True(AccessibleText.Select(box, 500, 900), "past the end");
        Equal(box.Text.Length, box.CaretIndex);
        box.IsReadOnly = true;
        True(!AccessibleText.Replace(box, 0, 3, "x") && !Read(box).IsEditable, "read-only");
        Equal("one 2 three", box.Text);
    }

    private static FlowDocument Document()
    {
        var list = new List(new ListItem(new Paragraph(new Run("first item")))) { MarkerStyle = TextMarkerStyle.Decimal };
        list.ListItems.Add(new ListItem(new Paragraph(new Run("second item"))));
        return new FlowDocument(new Paragraph { Inlines = { new Run("Plain "), new Bold(new Run("bold")), new Run(" and "), new Underline(new Run("under") { Foreground = Brushes.Red }) } })
        {
            Blocks = { new Paragraph(), new Paragraph { Inlines = { new Run("before"), new LineBreak(), new Run("after") } }, list, new Paragraph(new Run("a long paragraph that wraps over several lines of the box")) },
            PagePadding = new Thickness(0),
        };
    }

    [Test]
    public void RichTextBox_LinesFormattingAndEdits()
    {
        var box = new RichTextBox(Document());
        Host(new Grid { Children = { box } }, 220, 320);
        AccessibleText text = Read(box);
        Equal(new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text, text.Text);
        string[] lines = Lines(text);
        Equal("Plain bold and under||before|after|1.\tfirst item|2.\tsecond item", string.Join('|', lines.Take(6)));
        True(lines.Length > 7 && string.Concat(lines.Skip(6)) == "a long paragraph that wraps over several lines of the box", string.Join('|', lines));
        CheckGeometry(text);

        // Formatting.
        int bold = text.Text.IndexOf("bold", StringComparison.Ordinal);
        Equal((bold, bold + 4), text.StyleRange(bold + 1));
        True(text.Runs.Single(r => r.Start == bold).Attributes is { Bold: true, Underline: false }, "bold run");
        AccessibleTextRun under = text.Runs.Single(r => text.Substring(r.Start, r.End) == "under");
        True(under.Attributes is { Bold: false, Underline: true } && under.Attributes.Foreground == Colors.Red, under.ToString());

        // Selection both ways, in and after the list; an edit.
        foreach (string word in new[] { "bold", "after", "second", "wraps" })
        {
            int at = text.Text.IndexOf(word, StringComparison.Ordinal);
            True(AccessibleText.Select(box, at, at + word.Length), word);
            True(box.Selection.Text.EndsWith(word, StringComparison.Ordinal), box.Selection.Text); // WPF puts an item's marker before it
            AccessibleText selected = Read(box);
            Equal((at, at + word.Length), (selected.SelectionStart, selected.SelectionEnd));
        }

        True(AccessibleText.Replace(box, bold, bold + 4, "strong"), "replaces");
        DoEvents();
        text = Read(box);
        Equal("Plain strong and under", Lines(text)[0]);
        Equal(bold + 6, text.Caret);
    }

    [Test]
    public void DocumentViewerAndLabels()
    {
        var viewer = new FlowDocumentScrollViewer { Document = Document() };
        Host(new Grid { Children = { viewer } }, 260, 320);
        AccessibleText document = Read(viewer);
        Equal("Plain bold and under", Lines(document)[0]);
        True(!document.IsSelectable && !document.IsEditable, "a viewer's text is read");
        CheckGeometry(document);

        var block = new TextBlock { Text = "A label that wraps over two lines", TextWrapping = TextWrapping.Wrap };
        var label = new Label { Content = "Name" };
        var named = new TextBlock { Text = "shown" };
        Host(new StackPanel { Children = { block, label, named } }, 120, 160);
        AccessibleText wrapped = Read(block, block.Text);
        True(wrapped.LineCount >= 2, "wraps");
        CheckGeometry(wrapped);
        AccessibleText inner = Read(label, "Name");
        CheckGeometry(inner);
        True(inner.Bounds(0, 4).Single().Width < label.ActualWidth, "the text block in the label");

        // Another name than the text shown: the element's bounds.
        AccessibleText other = Read(named, "Another name");
        Equal(named.ActualHeight, other.Bounds(2, 4).Single().Height);
        Equal(-1, other.IndexAt(new Point(50, 50)));
    }

    [Test]
    public void EmptyAndPassword()
    {
        var box = new TextBox();
        var rich = new RichTextBox();
        var password = new PasswordBox { Password = "secret" };
        Host(new StackPanel { Children = { box, rich, password } }, 200, 160);
        foreach (AccessibleText text in new[] { Read(box), Read(rich), Read(box).Freeze(true) })
        {
            Equal(1, text.LineCount == 2 ? 1 : text.LineCount); // a rich text box's empty paragraph ends with a line break
            Equal((0, 0), (text.SelectionStart, text.SelectionEnd));
            True(text.Bounds(0, 0).Single().Height > 5, "the caret");
        }

        AccessibleText bullets = Read(password, "●●●●●●");
        True(bullets.IsPassword && !bullets.IsSelectable && !bullets.Text.Contains("secret"), "bullets");
        True(!AccessibleText.Select(password, 0, 1), "a password's selection stays");
    }

    [Test]
    public void MacOS_TextSelectors()
    {
        static AccessibleNode Node(UIElement element, NodeFeatures features, string text) =>
            new(1, 0, new ButtonAutomationPeer(new Button()), element) { Features = features, Text = text, Enabled = true };

        AccessibleNode box = Node(new TextBox(), NodeFeatures.Text | NodeFeatures.EditableText, "text");
        AccessibleNode label = Node(new TextBlock(), NodeFeatures.Text, "text");
        AccessibleNode button = Node(new Button(), NodeFeatures.Invoke, null);
        Equal((bool?)true, MacAccessibilityBridge.TextSelectorAllowed(box, "accessibilityStringForRange:"));
        Equal((bool?)true, MacAccessibilityBridge.TextSelectorAllowed(label, "accessibilityFrameForRange:"));
        Equal((bool?)false, MacAccessibilityBridge.TextSelectorAllowed(button, "accessibilityStringForRange:"));
        Equal((bool?)true, MacAccessibilityBridge.TextSelectorAllowed(box, "setAccessibilitySelectedTextRange:"));
        Equal((bool?)false, MacAccessibilityBridge.TextSelectorAllowed(label, "setAccessibilitySelectedTextRange:"));
        Equal((bool?)null, MacAccessibilityBridge.TextSelectorAllowed(box, "accessibilityPerformPress"));
    }
}
