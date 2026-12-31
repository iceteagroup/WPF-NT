// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace WpfNt.Accessibility;

/// <summary>The formatting of a run of text, as screen readers announce it. No color: unknown (not a solid brush).</summary>
internal readonly record struct AccessibleTextAttributes(
    string FontName, double FontSize, bool Bold, bool Italic, bool Underline, bool Strikethrough, int Baseline, Color? Foreground, Color? Background);

/// <summary>Characters with the same formatting (<paramref name="End"/> is exclusive).</summary>
internal readonly record struct AccessibleTextRun(int Start, int End, AccessibleTextAttributes Attributes);

/// <summary>
/// The text of a text box, rich text box, document or label as a screen reader reads it: its visual lines, characters,
/// formatting, selection, where each range is on the screen and which character is at a point. The macOS bridge asks it
/// live (its UI thread is AppKit's); the iOS bridge, whose questions come on another thread, asks after
/// <see cref="Freeze"/>, which measures what is visible. Offsets are UTF-16 indices; rectangles are screen device pixels.
/// </summary>
/// <remarks>This file is also compiled into WpfNt.Platform.iOS: public WPF API only.</remarks>
internal sealed class AccessibleText
{
    // Above these, lines are the text's own line breaks: laying a whole book out line by line would hold the UI thread.
    private const int MaxLaidOutLength = 200_000;
    private const int MaxLaidOutLines = 5_000;

    private readonly List<int> _lineStarts;
    private readonly LineGeometry?[] _geometry;
    private readonly Matrix _toScreen;
    private readonly Rect _bounds;
    private bool _measured;
    private int _frozenFirst;

    // The caret rectangle before a character, or (trailing) after the character before it; null: not laid out.
    private Func<int, bool, Rect>? _caretRect;

    private AccessibleText(string text, List<int> lineStarts, List<AccessibleTextRun> runs, Func<int, bool, Rect>? caretRect, Matrix toScreen, Rect bounds)
    {
        Text = text;
        _lineStarts = lineStarts;
        Runs = runs;
        _caretRect = caretRect;
        _toScreen = toScreen;
        _bounds = bounds;
        _geometry = new LineGeometry?[lineStarts.Count];
    }

    /// <summary>A measured line, in the element's coordinates: the edge before each character and after the last.</summary>
    private sealed record LineGeometry(double Top, double Height, double[] Edges);

    public string Text { get; }

    public int Length => Text.Length;

    public IReadOnlyList<AccessibleTextRun> Runs { get; }

    public int LineCount => _lineStarts.Count;

    public bool IsPassword { get; private init; }

    public bool IsMultiLine { get; private init; }

    /// <summary>Gets whether the text can be edited (<see cref="Replace"/>).</summary>
    public bool IsEditable { get; private init; }

    /// <summary>Gets whether the selection can be set (<see cref="Select"/>).</summary>
    public bool IsSelectable { get; private init; }

    public int SelectionStart { get; private set; }

    public int SelectionEnd { get; private set; }

    /// <summary>Gets the caret: the end of the selection.</summary>
    public int Caret => SelectionEnd;

    // --- Reading a control (UI thread) ---------------------------------------------------------------------------------

    /// <summary>Whether the peer of an element is one whose text can be read by line: a text or password box or a document.</summary>
    public static bool IsDocument(AutomationPeer peer, UIElement element) =>
        (peer is UIElementAutomationPeer && element is TextBox or PasswordBox) || DocumentOf(peer, element) is not null;

    /// <summary>
    /// Reads the text of a peer. <paramref name="name"/> is what is read when the element shows no text of its own (the
    /// peer's name, a password's bullets), <paramref name="origin"/> and <paramref name="scale"/> place the element's
    /// window on the screen and <paramref name="bounds"/> are the element's visible bounds there.
    /// </summary>
    public static AccessibleText Create(AutomationPeer peer, UIElement element, string name, Point origin, double scale, Rect bounds)
    {
        if (peer is UIElementAutomationPeer && element is TextBox box)
        {
            return OfTextBox(box, ToScreen(box, origin, scale, bounds), bounds);
        }

        if (peer is UIElementAutomationPeer && element is PasswordBox)
        {
            return new AccessibleText(name, [0], [], null, Matrix.Identity, bounds) { IsPassword = true, SelectionStart = name.Length, SelectionEnd = name.Length };
        }

        if (DocumentOf(peer, element) is { } document)
        {
            var map = new TextMap(document.ContentStart, document.ContentEnd);
            var rich = peer is UIElementAutomationPeer ? element as RichTextBox : null;
            return new AccessibleText(map.Text, map.Lines(), map.Runs(), map.CaretRect, ToScreen(element, origin, scale, bounds), bounds)
            {
                IsMultiLine = true,
                IsEditable = rich is { IsReadOnly: false, IsEnabled: true },
                IsSelectable = rich is not null,
                SelectionStart = rich is null ? 0 : map.IndexOf(rich.Selection.Start),
                SelectionEnd = rich is null ? 0 : map.IndexOf(rich.Selection.End),
            };
        }

        // A label: the text block that shows its text, or (a drawn part, another name set by the application) the element.
        if (peer is UIElementAutomationPeer && name.Length > 0 && TextBlockIn(element) is { } block)
        {
            var map = new TextMap(block.ContentStart, block.ContentEnd);
            if (map.Text == name)
            {
                List<int> lines = map.Lines();
                return new AccessibleText(map.Text, lines, map.Runs(), map.CaretRect, ToScreen(block, origin, scale, bounds), bounds) { IsMultiLine = lines.Count > 1 };
            }
        }

        return new AccessibleText(name, LineBreaks(name), [], null, Matrix.Identity, bounds);
    }

    /// <summary>Selects a range of a text box or rich text box; an empty one moves the caret.</summary>
    public static bool Select(UIElement element, int start, int end)
    {
        switch (element)
        {
            case TextBox { IsEnabled: true } box:
                start = Math.Clamp(start, 0, box.Text.Length);
                box.Select(start, Math.Clamp(end, start, box.Text.Length) - start);
                return true;
            case RichTextBox { IsEnabled: true } rich:
                var map = new TextMap(rich.Document.ContentStart, rich.Document.ContentEnd);
                start = Math.Clamp(start, 0, map.Text.Length);
                rich.Selection.Select(map.PointerAt(start), map.PointerAt(Math.Clamp(end, start, map.Text.Length)));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Replaces a range of an editable text box or rich text box; the caret goes after the new text.</summary>
    public static bool Replace(UIElement element, int start, int end, string text)
    {
        if (element is TextBox { IsReadOnly: true } or RichTextBox { IsReadOnly: true } || !Select(element, start, end))
        {
            return false;
        }

        if (element is TextBox box)
        {
            box.SelectedText = text;
            box.Select(box.SelectionStart + box.SelectionLength, 0);
        }
        else if (element is RichTextBox rich)
        {
            rich.Selection.Text = text;
            rich.Selection.Select(rich.Selection.End, rich.Selection.End);
        }

        return true;
    }

    private static AccessibleText OfTextBox(TextBox box, Matrix toScreen, Rect bounds)
    {
        string text = box.Text ?? string.Empty;
        var lines = new List<int> { 0 };
        int count = box.LineCount;
        bool laidOut = count > 0;
        if (laidOut)
        {
            for (int i = 1; i < count; i++)
            {
                int start = box.GetCharacterIndexFromLineIndex(i);
                if (start > lines[^1] && start <= text.Length)
                {
                    lines.Add(start);
                }
            }
        }
        else
        {
            lines = LineBreaks(text);
        }

        Rect CaretRect(int index, bool trailing)
        {
            // The text may have changed since; the next snapshot has the new one.
            int length = box.Text?.Length ?? 0;
            return trailing && index > 0 && index <= length
                ? box.GetRectFromCharacterIndex(index - 1, trailingEdge: true)
                : box.GetRectFromCharacterIndex(Math.Clamp(index, 0, length));
        }

        List<AccessibleTextRun> runs = text.Length == 0 ? [] : [new AccessibleTextRun(0, text.Length, Attributes(box))];
        return new AccessibleText(text, lines, runs, laidOut ? CaretRect : null, toScreen, bounds)
        {
            IsMultiLine = box.AcceptsReturn || lines.Count > 1,
            IsEditable = !box.IsReadOnly && box.IsEnabled,
            IsSelectable = true,
            SelectionStart = Math.Min(box.SelectionStart, text.Length),
            SelectionEnd = Math.Min(box.SelectionStart + box.SelectionLength, text.Length),
        };
    }

    private static FlowDocument? DocumentOf(AutomationPeer peer, UIElement element) => peer switch
    {
        ContentElementAutomationPeer { Owner: FlowDocument document } => document,
        UIElementAutomationPeer => element switch
        {
            RichTextBox rich => rich.Document,
            FlowDocumentScrollViewer viewer => viewer.Document,
            FlowDocumentReader reader => reader.Document,
            FlowDocumentPageViewer { Document: FlowDocument paged } => paged,
            _ => null,
        },
        _ => null,
    };

    private static TextBlock? TextBlockIn(DependencyObject element, int depth = 0)
    {
        if (element is TextBlock block)
        {
            return block.IsVisible ? block : null;
        }

        for (int i = 0, count = depth < 8 ? VisualTreeHelper.GetChildrenCount(element) : 0; i < count; i++)
        {
            if (TextBlockIn(VisualTreeHelper.GetChild(element, i), depth + 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static Matrix ToScreen(UIElement element, Point origin, double scale, Rect bounds)
    {
        Matrix matrix = Matrix.Identity;
        if (PresentationSource.FromVisual(element)?.RootVisual is { } root && (ReferenceEquals(root, element) || root.IsAncestorOf(element)))
        {
            if (!ReferenceEquals(root, element))
            {
                if (element.TransformToAncestor(root) is not Transform transform)
                {
                    matrix.Scale(scale, scale);
                    matrix.Translate(bounds.X, bounds.Y);
                    return matrix;
                }

                matrix = transform.Value;
            }

            matrix.Scale(scale, scale);
            matrix.Translate(origin.X, origin.Y);
        }

        return matrix;
    }

    private static List<int> LineBreaks(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = text.IndexOf('\n'); i >= 0; i = text.IndexOf('\n', i + 1))
        {
            starts.Add(i + 1);
        }

        return starts;
    }

    private static AccessibleTextAttributes Attributes(DependencyObject source)
    {
        string font = TextElement.GetFontFamily(source)?.Source ?? string.Empty;
        int comma = font.IndexOf(',');
        FontStyle style = TextElement.GetFontStyle(source);
        bool underline = false;
        bool strikethrough = false;
        int baseline = 0;
        Color? background = null;

        // Decorations, the baseline and the background are not inherited properties: the nearest elements around count.
        for (DependencyObject? d = source; d is not null; d = d is Inline or Block or ListItem ? LogicalTreeHelper.GetParent(d) : null)
        {
            TextDecorationCollection? decorations = d switch
            {
                Inline inline => inline.TextDecorations,
                Paragraph paragraph => paragraph.TextDecorations,
                TextBlock block => block.TextDecorations,
                TextBox box => box.TextDecorations,
                _ => null,
            };
            if (decorations is not null)
            {
                foreach (TextDecoration decoration in decorations)
                {
                    underline |= decoration.Location == TextDecorationLocation.Underline;
                    strikethrough |= decoration.Location == TextDecorationLocation.Strikethrough;
                }
            }

            if (baseline == 0 && d is Inline { BaselineAlignment: var alignment })
            {
                baseline = alignment switch { BaselineAlignment.Superscript => 1, BaselineAlignment.Subscript => -1, _ => 0 };
            }

            Brush? brush = d switch { TextElement e => e.Background, TextBlock block => block.Background, Control control => control.Background, _ => null };
            background ??= (brush as SolidColorBrush)?.Color is { A: > 0 } color ? color : null;
        }

        return new AccessibleTextAttributes(
            (comma < 0 ? font : font[..comma]).Trim(), TextElement.GetFontSize(source), TextElement.GetFontWeight(source).ToOpenTypeWeight() >= 600,
            style == FontStyles.Italic || style == FontStyles.Oblique, underline, strikethrough, baseline,
            (TextElement.GetForeground(source) as SolidColorBrush)?.Color, background);
    }

    // --- Answers -------------------------------------------------------------------------------------------------------

    public string Substring(int start, int end)
    {
        (start, end) = Clamp(start, end);
        return Text[start..end];
    }

    public (int Start, int End) Clamp(long start, long end)
    {
        int from = (int)Math.Clamp(start, 0, Length);
        return (from, (int)Math.Clamp(end, from, Length));
    }

    /// <summary>The line an index is in (the end of the text is in the last line).</summary>
    public int LineOf(int index)
    {
        int found = _lineStarts.BinarySearch(Math.Clamp(index, 0, Length));
        return found >= 0 ? found : ~found - 1;
    }

    /// <summary>The range of a line, with its line break.</summary>
    public (int Start, int End) LineRange(int line) => (_lineStarts[line], line + 1 < _lineStarts.Count ? _lineStarts[line + 1] : Length);

    /// <summary>The end of a line without its line break.</summary>
    public int LineContentEnd(int line)
    {
        (int start, int end) = LineRange(line);
        while (end > start && Text[end - 1] is '\r' or '\n')
        {
            end--;
        }

        return end;
    }

    /// <summary>The character a person sees at an index (surrogate pairs, combining marks and CR LF are one); empty at the end.</summary>
    public (int Start, int End) CharacterAt(int index)
    {
        index = Math.Clamp(index, 0, Length);
        if (index == Length)
        {
            return (index, index);
        }

        for (int at = LineRange(LineOf(index)).Start; ; )
        {
            int next = at + StringInfo.GetNextTextElementLength(Text.AsSpan(at));
            if (index < next)
            {
                return (at, next);
            }

            at = next;
        }
    }

    /// <summary>The start of the character before an index.</summary>
    public int Previous(int index) => index <= 0 ? 0 : CharacterAt(index - 1).Start;

    /// <summary>The end of the character at an index.</summary>
    public int Next(int index) => CharacterAt(index).End;

    /// <summary>The run of formatting at an index; without formatting, all of the text.</summary>
    public (int Start, int End) StyleRange(int index)
    {
        foreach (AccessibleTextRun run in Runs)
        {
            if (index < run.End || run.End == Length)
            {
                return index >= run.Start ? (run.Start, run.End) : (index, run.Start);
            }
        }

        return (0, Length);
    }

    /// <summary>The rectangles of a range on the screen, one for each line; an empty range has the caret's.</summary>
    public List<Rect> Bounds(int start, int end)
    {
        (start, end) = Clamp(start, end);
        var result = new List<Rect>();
        for (int line = LineOf(start); line < LineCount; line++)
        {
            (int from, int to) = LineRange(line);
            if (line > LineOf(start) && from >= end)
            {
                break;
            }

            if (_caretRect is null && _geometry[line] is null)
            {
                // Nothing measured: the element, once.
                if (!_measured)
                {
                    result.Add(_bounds);
                    break;
                }

                continue;
            }

            if (Measure(line) is { } geometry)
            {
                double[] edges = geometry.Edges;
                int a = Math.Clamp(start - from, 0, edges.Length - 1);
                int b = Math.Clamp(end - from, a, edges.Length - 1);
                double left = edges[a];
                double right = left;
                for (int i = a; i <= b; i++)
                {
                    left = Math.Min(left, edges[i]);
                    right = Math.Max(right, edges[i]);
                }

                result.Add(Rect.Transform(new Rect(left, geometry.Top, right - left, geometry.Height), _toScreen));
            }

            if (to >= end)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>The character at a point of the screen (the nearest one of the line there), or -1 when nothing is laid out.</summary>
    public int IndexAt(Point point)
    {
        Matrix inverse = _toScreen;
        if ((_caretRect is null && !_measured) || !inverse.HasInverse)
        {
            return -1;
        }

        inverse.Invert();
        Point local = inverse.Transform(point);
        int line = FirstLineBelow(local.Y);
        if (Measure(line) is not { } geometry)
        {
            return -1;
        }

        int start = LineRange(line).Start;
        double[] edges = geometry.Edges;
        int nearest = 0;
        double distance = double.MaxValue;
        for (int i = 0; i + 1 < edges.Length; i++)
        {
            double left = Math.Min(edges[i], edges[i + 1]);
            double right = Math.Max(edges[i], edges[i + 1]);
            double d = local.X < left ? left - local.X : local.X >= right ? local.X - right : -1;
            if (d < distance)
            {
                (nearest, distance) = (i, d);
            }
        }

        return CharacterAt(start + nearest).Start;
    }

    /// <summary>The lines in the visible part of the element: from the first one's start to the last one's end.</summary>
    public (int Start, int End) VisibleRange()
    {
        (int first, int last) = VisibleLines();
        return (LineRange(first).Start, LineRange(last).End);
    }

    private (int First, int Last) VisibleLines()
    {
        Matrix inverse = _toScreen;
        if ((_caretRect is null && !_measured) || !inverse.HasInverse)
        {
            return (0, LineCount - 1);
        }

        inverse.Invert();
        Rect visible = Rect.Transform(_bounds, inverse);
        int first = FirstLineBelow(visible.Top + 0.5);
        int last = first;
        while (last + 1 < LineCount && Vertical(last + 1) is { } next && next.Top < visible.Bottom - 0.5)
        {
            last++;
        }

        return (first, last);
    }

    // The first line whose bottom is below a height, or the last line.
    private int FirstLineBelow(double y)
    {
        int low = 0;
        int high = LineCount - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            bool above = Vertical(middle) is { } line ? line.Top + line.Height <= y : middle < _frozenFirst;
            (low, high) = above ? (middle + 1, high) : (low, middle);
        }

        return low;
    }

    private (double Top, double Height)? Vertical(int line)
    {
        if (_geometry[line] is { } known)
        {
            return (known.Top, known.Height);
        }

        return _caretRect?.Invoke(LineRange(line).Start, false) is { IsEmpty: false } rect ? (rect.Top, rect.Height) : null;
    }

    private LineGeometry? Measure(int line, bool everyCharacter = true)
    {
        if (_geometry[line] is { } known || _caretRect is null)
        {
            return _geometry[line];
        }

        int start = LineRange(line).Start;
        int length = LineContentEnd(line) - start;
        Rect first = _caretRect(start, false);
        Rect last = length == 0 ? first : _caretRect(start + length, true);
        if (first.IsEmpty || last.IsEmpty)
        {
            return null;
        }

        double[] edges = new double[length + 1];
        for (int i = 0; i <= length; i++)
        {
            if (i == 0 || i == length || !everyCharacter)
            {
                // Between the measured ends of the line, in proportion.
                edges[i] = length == 0 ? first.X : first.X + ((last.X - first.X) * i / length);
            }
            else
            {
                Rect rect = _caretRect(start + i, false);
                edges[i] = rect.IsEmpty ? edges[i - 1] : rect.X;
            }
        }

        double top = Math.Min(first.Top, last.Top);
        var geometry = new LineGeometry(top, Math.Max(first.Bottom, last.Bottom) - top, edges);
        if (everyCharacter)
        {
            _geometry[line] = geometry;
        }

        return geometry;
    }

    /// <summary>
    /// Measures the visible lines (the characters of the caret's line and its neighbors when <paramref name="characters"/>,
    /// the ends of the others), after which any thread can ask; WPF is not asked again.
    /// </summary>
    public AccessibleText Freeze(bool characters)
    {
        if (_caretRect is not null)
        {
            (int first, int last) = VisibleLines();
            int caret = LineOf(Caret);
            for (int line = first; line <= last; line++)
            {
                _geometry[line] = Measure(line, characters && Math.Abs(line - caret) <= 1);
                _measured |= _geometry[line] is not null;
            }

            _frozenFirst = first;
            _caretRect = null;
        }

        return this;
    }

    /// <summary>The selection a client set: it reads it back before the next snapshot has the control's.</summary>
    public void SetSelection(int start, int end) => (SelectionStart, SelectionEnd) = Clamp(start, end);

    /// <summary>
    /// The plain text between two positions of a document or a text block (as <see cref="TextRange.Text"/> gives it, with
    /// line breaks and list markers) and the positions of its characters.
    /// </summary>
    private sealed class TextMap
    {
        private readonly TextPointer _start;
        private readonly List<(int Index, int Length, TextPointer Pointer)> _segments = [];

        internal TextMap(TextPointer start, TextPointer end)
        {
            _start = start;
            Text = new TextRange(start, end).Text;
            int at = 0;
            for (TextPointer? p = start; p is not null && p.CompareTo(end) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                DependencyObject? next = p.GetAdjacentElement(LogicalDirection.Forward);
                switch (p.GetPointerContext(LogicalDirection.Forward))
                {
                    case TextPointerContext.Text:
                        string run = p.GetTextInRun(LogicalDirection.Forward);
                        int found = Text.IndexOf(run, at, StringComparison.Ordinal);
                        if (found >= 0)
                        {
                            _segments.Add((found, run.Length, p));
                            at = found + run.Length;
                        }

                        break;
                    case TextPointerContext.EmbeddedElement:
                        _segments.Add((at, 0, p));
                        Skip(" ");
                        break;
                    case TextPointerContext.ElementStart when next is ListItem:
                        // The marker ends with a tab. The first item's is missing when the text starts inside it.
                        int tab = Text.IndexOf('\t', at);
                        string content = new TextRange(((ListItem)next).ContentStart, ((ListItem)next).ContentEnd).Text;
                        if (tab >= 0 && tab - at < 24 && string.CompareOrdinal(Text, tab + 1, content, 0, content.Length) == 0)
                        {
                            at = tab + 1;
                        }

                        break;
                    case TextPointerContext.ElementStart when next is AnchoredBlock:
                        SkipLineBreak();
                        break;
                    case TextPointerContext.ElementEnd when p.Parent is LineBreak:
                        SkipLineBreak();
                        if (p.GetNextContextPosition(LogicalDirection.Forward) is { } after)
                        {
                            _segments.Add((at, 0, after));
                        }

                        break;
                    case TextPointerContext.ElementEnd when p.Parent is Paragraph or BlockUIContainer:
                        // The end of the paragraph: the position of an empty one.
                        _segments.Add((at, 0, p));
                        if (!SkipLineBreak())
                        {
                            Skip("\t");
                        }

                        break;
                }
            }

            bool SkipLineBreak() => Skip("\r\n") || Skip("\n");

            bool Skip(string separator)
            {
                bool there = string.CompareOrdinal(Text, at, separator, 0, separator.Length) == 0;
                at += there ? separator.Length : 0;
                return there;
            }
        }

        internal string Text { get; }

        internal int IndexOf(TextPointer position)
        {
            int low = 0;
            int high = _segments.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                (low, high) = _segments[middle].Pointer.CompareTo(position) <= 0 ? (middle + 1, high) : (low, middle);
            }

            if (low == 0)
            {
                return 0;
            }

            (int index, int length, TextPointer pointer) = _segments[low - 1];
            return index + Math.Min(length, pointer.GetOffsetToPosition(position));
        }

        // How many segments start at an index or before it.
        private int SegmentsUpTo(int index)
        {
            int low = 0;
            int high = _segments.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                (low, high) = _segments[middle].Index <= index ? (middle + 1, high) : (low, middle);
            }

            return low;
        }

        internal TextPointer PointerAt(int index)
        {
            int low = SegmentsUpTo(index);
            if (low == 0)
            {
                return _segments.Count > 0 ? _segments[0].Pointer : _start;
            }

            (int start, int length, TextPointer pointer) = _segments[low - 1];
            if (index > start + length && low < _segments.Count && !Text.AsSpan(index, _segments[low].Index - index).Contains('\n'))
            {
                // In a list marker: the item's text.
                return _segments[low].Pointer;
            }

            return pointer.GetPositionAtOffset(Math.Min(index - start, length)) ?? pointer;
        }

        internal Rect CaretRect(int index, bool trailing) =>
            PointerAt(index).GetCharacterRect(trailing ? LogicalDirection.Backward : LogicalDirection.Forward);

        internal List<int> Lines()
        {
            if (Text.Length > MaxLaidOutLength || _start.GetLineStartPosition(0) is not { } line)
            {
                return LineBreaks(Text);
            }

            var starts = new List<int> { 0 };
            while (line.GetLineStartPosition(1, out int moved) is { } next && moved == 1)
            {
                // It may be between two paragraphs: the insertion position after it is in the line.
                int index = IndexOf(next.GetInsertionPosition(LogicalDirection.Forward) ?? next);

                // A line of a list starts with its marker.
                int before = SegmentsUpTo(index - 1);
                if (before > 0 && _segments[before - 1] is var (at, length, _) && at + length < index)
                {
                    int lineBreak = Text.LastIndexOf('\n', index - 1, index - at - length);
                    index = lineBreak < 0 ? index : lineBreak + 1;
                }

                if (index > starts[^1])
                {
                    starts.Add(index);
                }

                if (starts.Count > MaxLaidOutLines)
                {
                    return LineBreaks(Text);
                }

                line = next;
            }

            return starts;
        }

        internal List<AccessibleTextRun> Runs()
        {
            var runs = new List<AccessibleTextRun>();
            foreach ((int index, int length, TextPointer pointer) in _segments)
            {
                if (length == 0 || pointer.Parent is not { } parent)
                {
                    continue;
                }

                AccessibleTextAttributes attributes = Attributes(parent);
                if (runs.Count > 0 && runs[^1].Attributes == attributes)
                {
                    runs[^1] = runs[^1] with { End = index + length };
                }
                else
                {
                    runs.Add(new AccessibleTextRun(index, index + length, attributes));
                }
            }

            return runs;
        }
    }
}
