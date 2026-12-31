// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;
using WpfNt.Accessibility;

// UIKit accepts nil for these positions and ranges ("none"): the bindings declare them non-null.
#pragma warning disable CS8766

namespace WpfNt.Platform.iOS;

/// <summary>
/// The element of a text box, rich text box or document: VoiceOver reads it line by line
/// (<c>UIAccessibilityReadingContent</c>), says its formatting (<c>accessibilityAttributedValue</c>) and, through its
/// text input responder (<see cref="WpfAccessibleTextInput"/>), moves the caret and selects by character, word and line.
/// </summary>
internal sealed class WpfAccessibilityTextElement : WpfAccessibilityElement, IUIAccessibilityReadingContent
{
    // Kept here: accessibilityTextInputResponder is a weak reference.
    private readonly WpfAccessibleTextInput? _input;
    private readonly UIView _view;

    internal WpfAccessibilityTextElement(UIView view, AccessibilityBridge bridge, int id)
        : base(view, bridge, id)
    {
        _view = view;
        if (bridge.TextOf(id) is { IsSelectable: true })
        {
            _input = new WpfAccessibleTextInput(bridge, id, view);
            this.SetAccessibilityTextInputResponder(_input);
        }
    }

    private AccessibleText? Text => Bridge.TextOf(Id);

    /// <summary>A new snapshot has the text.</summary>
    internal void Update(AccessibleText text)
    {
        AccessibilityTextualContext = text.IsMultiLine
            ? UIAccessibilityTextualContextExtensions.GetConstant(UIAccessibilityTextualContext.WordProcessing)?.ToString()
            : null;
        _input?.Update(text);
    }

    /// <inheritdoc/>
    [Export("accessibilityLineNumberForPoint:")]
    public nint GetAccessibilityLineNumber(CGPoint point)
    {
        if (Text is not { } text || _view.Window is not { } window)
        {
            return -1;
        }

        // The point is in screen coordinates.
        CGPoint inView = _view.ConvertPointFromCoordinateSpace(point, window.Screen.CoordinateSpace);
        double scale = Bridge.PixelsPerPoint;
        int index = text.IndexAt(new Point(inView.X * scale, inView.Y * scale));
        return index < 0 ? -1 : text.LineOf(index);
    }

    /// <inheritdoc/>
    [Export("accessibilityContentForLineNumber:")]
    public string? GetAccessibilityContent(nint lineNumber) =>
        Text is { } text && lineNumber >= 0 && lineNumber < text.LineCount
            ? text.Substring(text.LineRange((int)lineNumber).Start, text.LineContentEnd((int)lineNumber))
            : null;

    /// <inheritdoc/>
    [Export("accessibilityFrameForLineNumber:")]
    public CGRect GetAccessibilityFrame(nint lineNumber)
    {
        if (Text is not { } text || lineNumber < 0 || lineNumber >= text.LineCount)
        {
            return CGRect.Empty;
        }

        List<Rect> rects = text.Bounds(text.LineRange((int)lineNumber).Start, text.LineContentEnd((int)lineNumber));
        return rects.Count == 0 ? CGRect.Empty : UIAccessibility.ConvertFrameToScreenCoordinates(WpfAccessibleTextInput.ToView(rects[0], Bridge.PixelsPerPoint), _view);
    }

    /// <inheritdoc/>
    [Export("accessibilityPageContent")]
    public string? GetAccessibilityPageContent() => Text?.Text;

    /// <summary>Gets the value with its fonts, colors, underlines and strikethroughs.</summary>
    [Export("accessibilityAttributedValue")]
    public NSAttributedString? AttributedValue
    {
        get
        {
            if (Text is not { } text)
            {
                return AccessibilityValue is { } value ? new NSAttributedString(value) : null;
            }

            var result = new NSMutableAttributedString(text.Text);
            foreach (AccessibleTextRun run in text.Runs)
            {
                AccessibleTextAttributes a = run.Attributes;
                var size = (System.Runtime.InteropServices.NFloat)a.FontSize;
                UIFont font = UIFont.FromName(a.FontName, size) ?? UIFont.SystemFontOfSize(size);
                UIFontDescriptorSymbolicTraits traits = (a.Bold ? UIFontDescriptorSymbolicTraits.Bold : 0) | (a.Italic ? UIFontDescriptorSymbolicTraits.Italic : 0);
                if (traits != 0 && font.FontDescriptor.CreateWithTraits(traits) is { } descriptor)
                {
                    font = UIFont.FromDescriptor(descriptor, size);
                }

                var attributes = new UIStringAttributes { Font = font };
                if (a.Foreground is { } fore)
                {
                    attributes.ForegroundColor = UIColor.FromRGBA(fore.R, fore.G, fore.B, fore.A);
                }

                if (a.Background is { } back)
                {
                    attributes.BackgroundColor = UIColor.FromRGBA(back.R, back.G, back.B, back.A);
                }

                if (a.Underline)
                {
                    attributes.UnderlineStyle = NSUnderlineStyle.Single;
                }

                if (a.Strikethrough)
                {
                    attributes.StrikethroughStyle = NSUnderlineStyle.Single;
                }

                result.AddAttributes(attributes, new NSRange(run.Start, run.End - run.Start));
            }

            return result;
        }
    }
}

/// <summary>
/// The text of an element for VoiceOver (<c>accessibilityTextInputResponder</c>): a UITextInput over the latest
/// snapshot's <see cref="AccessibleText"/> (main thread). Selections and edits go to the control on WPF's UI thread. The
/// keyboard has its own (<see cref="IosTextInputView"/>).
/// </summary>
internal sealed class WpfAccessibleTextInput : UIResponder, IUITextInput
{
    private readonly AccessibilityBridge _bridge;
    private readonly int _id;
    private readonly UIView _view;
    private AccessibleText? _text;
    private UITextInputStringTokenizer? _tokenizer;
    private NSObject? _inputDelegate;

    internal WpfAccessibleTextInput(AccessibilityBridge bridge, int id, UIView view)
    {
        _bridge = bridge;
        _id = id;
        _view = view;
        _text = bridge.TextOf(id);
    }

    private int Length => _text?.Length ?? 0;

    internal static CGRect ToView(Rect rect, double scale) => new(rect.X / scale, rect.Y / scale, rect.Width / scale, rect.Height / scale);

    /// <summary>A new snapshot: VoiceOver is told when the text or the selection is not what it last saw.</summary>
    internal void Update(AccessibleText text)
    {
        AccessibleText? old = _text;
        bool textChanged = old?.Text != text.Text;
        bool selectionChanged = old?.SelectionStart != text.SelectionStart || old?.SelectionEnd != text.SelectionEnd;
        if (textChanged)
        {
            _inputDelegate?.PerformSelector(new Selector("textWillChange:"), this);
        }

        if (selectionChanged)
        {
            _inputDelegate?.PerformSelector(new Selector("selectionWillChange:"), this);
        }

        _text = text;
        if (selectionChanged)
        {
            _inputDelegate?.PerformSelector(new Selector("selectionDidChange:"), this);
        }

        if (textChanged)
        {
            _inputDelegate?.PerformSelector(new Selector("textDidChange:"), this);
        }
    }

    private static int Offset(UITextPosition? position) => position is IosTextPosition p ? p.Offset : 0;

    private (int Start, int End) RangeOf(UITextRange? range) =>
        range is IosTextRange r && _text is { } text ? text.Clamp(Math.Min(r.From, r.To), Math.Max(r.From, r.To)) : (0, 0);

    private void Replace(int start, int end, string text)
    {
        if (_text is { IsEditable: true })
        {
            _bridge.ReplaceText(_id, start, end, text);
        }
    }

    // UIKeyInput.

    /// <inheritdoc/>
    [Export("hasText")]
    public bool HasText => Length > 0;

    /// <inheritdoc/>
    [Export("insertText:")]
    public void InsertText(string text)
    {
        if (_text is { } t)
        {
            Replace(t.SelectionStart, t.SelectionEnd, text);
        }
    }

    /// <inheritdoc/>
    [Export("deleteBackward")]
    public void DeleteBackward()
    {
        if (_text is { } t && t.SelectionEnd > 0)
        {
            Replace(t.SelectionStart < t.SelectionEnd ? t.SelectionStart : t.Previous(t.SelectionStart), t.SelectionEnd, string.Empty);
        }
    }

    // Text and selection.

    /// <inheritdoc/>
    [Export("textInRange:")]
    public string TextInRange(UITextRange range)
    {
        (int start, int end) = RangeOf(range);
        return _text?.Substring(start, end) ?? string.Empty;
    }

    /// <inheritdoc/>
    [Export("replaceRange:withText:")]
    public void ReplaceText(UITextRange range, string text)
    {
        (int start, int end) = RangeOf(range);
        Replace(start, end, text);
    }

    /// <inheritdoc/>
    public UITextRange? SelectedTextRange
    {
        [Export("selectedTextRange")]
        get => _text is { } t ? new IosTextRange(t.SelectionStart, t.SelectionEnd) : null;
        [Export("setSelectedTextRange:")]
        set
        {
            if (value is not null && _text is { } t)
            {
                (int start, int end) = RangeOf(value);
                t.SetSelection(start, end);
                _bridge.SelectText(_id, start, end);
            }
        }
    }

    /// <inheritdoc/>
    public UITextRange? MarkedTextRange { [Export("markedTextRange")] get => null; }

    /// <inheritdoc/>
    public NSDictionary? MarkedTextStyle { [Export("markedTextStyle")] get; [Export("setMarkedTextStyle:")] set; }

    /// <summary>Compositions go through the keyboard's text input.</summary>
    [Export("setMarkedText:selectedRange:")]
    public void SetMarkedText(string? markedText, NSRange selectedRange)
    {
    }

    /// <inheritdoc/>
    [Export("unmarkText")]
    public void UnmarkText()
    {
    }

    // Positions.

    /// <inheritdoc/>
    public UITextPosition BeginningOfDocument { [Export("beginningOfDocument")] get => new IosTextPosition(0); }

    /// <inheritdoc/>
    public UITextPosition EndOfDocument { [Export("endOfDocument")] get => new IosTextPosition(Length); }

    /// <inheritdoc/>
    [Export("textRangeFromPosition:toPosition:")]
    public UITextRange GetTextRange(UITextPosition fromPosition, UITextPosition toPosition) => new IosTextRange(Offset(fromPosition), Offset(toPosition));

    /// <inheritdoc/>
    [Export("positionFromPosition:offset:")]
    public UITextPosition? GetPosition(UITextPosition fromPosition, nint offset)
    {
        long target = Offset(fromPosition) + (long)offset;
        return target < 0 || target > Length ? null : new IosTextPosition((int)target);
    }

    /// <summary>Left and right by characters, up and down by visual lines.</summary>
    [Export("positionFromPosition:inDirection:offset:")]
    public UITextPosition? GetPosition(UITextPosition fromPosition, UITextLayoutDirection inDirection, nint offset)
    {
        if (inDirection is UITextLayoutDirection.Left or UITextLayoutDirection.Right)
        {
            return GetPosition(fromPosition, inDirection == UITextLayoutDirection.Left ? -offset : offset);
        }

        if (_text is not { } text)
        {
            return null;
        }

        int index = Offset(fromPosition);
        int line = text.LineOf(index);
        long target = line + (inDirection == UITextLayoutDirection.Up ? -(long)offset : (long)offset);
        return target < 0 || target >= text.LineCount
            ? null
            : new IosTextPosition(Math.Min(text.LineRange((int)target).Start + index - text.LineRange(line).Start, text.LineContentEnd((int)target)));
    }

    /// <inheritdoc/>
    [Export("comparePosition:toPosition:")]
    public NSComparisonResult ComparePosition(UITextPosition first, UITextPosition second) =>
        Offset(first).CompareTo(Offset(second)) switch
        {
            < 0 => NSComparisonResult.Ascending,
            > 0 => NSComparisonResult.Descending,
            _ => NSComparisonResult.Same,
        };

    /// <inheritdoc/>
    [Export("offsetFromPosition:toPosition:")]
    public nint GetOffsetFromPosition(UITextPosition fromPosition, UITextPosition toPosition) => Offset(toPosition) - Offset(fromPosition);

    /// <inheritdoc/>
    [Export("positionWithinRange:farthestInDirection:")]
    public UITextPosition? GetPositionWithinRange(UITextRange range, UITextLayoutDirection direction)
    {
        (int start, int end) = RangeOf(range);
        return new IosTextPosition(direction is UITextLayoutDirection.Left or UITextLayoutDirection.Up ? start : end);
    }

    /// <inheritdoc/>
    [Export("characterRangeByExtendingPosition:inDirection:")]
    public UITextRange? GetCharacterRange(UITextPosition byExtendingPosition, UITextLayoutDirection direction)
    {
        int offset = Offset(byExtendingPosition);
        return _text is not { } text ? null
            : direction is UITextLayoutDirection.Left or UITextLayoutDirection.Up ? new IosTextRange(text.Previous(offset), offset)
            : new IosTextRange(offset, text.Next(offset));
    }

    /// <inheritdoc/>
    [Export("baseWritingDirectionForPosition:inDirection:")]
    public NSWritingDirection GetBaseWritingDirection(UITextPosition forPosition, UITextStorageDirection direction) => NSWritingDirection.Natural;

    /// <inheritdoc/>
    [Export("setBaseWritingDirection:forRange:")]
    public void SetBaseWritingDirectionforRange(NSWritingDirection writingDirection, UITextRange range)
    {
    }

    // Geometry, in the coordinates of the host view.

    private CGRect[] Rects(int start, int end) => _text is { } text ? text.Bounds(start, end).ConvertAll(r => ToView(r, _bridge.PixelsPerPoint)).ToArray() : [];

    private int IndexAt(CGPoint point)
    {
        double scale = _bridge.PixelsPerPoint;
        return Math.Max(0, _text?.IndexAt(new Point(point.X * scale, point.Y * scale)) ?? 0);
    }

    /// <inheritdoc/>
    [Export("firstRectForRange:")]
    public CGRect GetFirstRectForRange(UITextRange range)
    {
        (int start, int end) = RangeOf(range);
        return Rects(start, end) is { Length: > 0 } rects ? rects[0] : CGRect.Null;
    }

    /// <inheritdoc/>
    [Export("caretRectForPosition:")]
    public CGRect GetCaretRectForPosition(UITextPosition? position)
    {
        int index = Offset(position);
        return Rects(index, index) is { Length: > 0 } rects ? new CGRect(rects[0].X, rects[0].Y, 2, rects[0].Height) : CGRect.Empty;
    }

    /// <inheritdoc/>
    [Export("selectionRectsForRange:")]
    public UITextSelectionRect[] GetSelectionRects(UITextRange range)
    {
        (int start, int end) = RangeOf(range);
        CGRect[] rects = Rects(start, end);
        var result = new UITextSelectionRect[rects.Length];
        for (int i = 0; i < rects.Length; i++)
        {
            result[i] = new SelectionRect(rects[i], i == 0, i == rects.Length - 1);
        }

        return result;
    }

    /// <inheritdoc/>
    [Export("closestPositionToPoint:")]
    public UITextPosition? GetClosestPositionToPoint(CGPoint point) => new IosTextPosition(IndexAt(point));

    /// <inheritdoc/>
    [Export("closestPositionToPoint:withinRange:")]
    public UITextPosition? GetClosestPositionToPoint(CGPoint point, UITextRange withinRange)
    {
        (int start, int end) = RangeOf(withinRange);
        return new IosTextPosition(Math.Clamp(IndexAt(point), start, end));
    }

    /// <inheritdoc/>
    [Export("characterRangeAtPoint:")]
    public UITextRange? GetCharacterRangeAtPoint(CGPoint point)
    {
        int index = IndexAt(point);
        return new IosTextRange(index, _text?.Next(index) ?? index);
    }

    /// <inheritdoc/>
    public UIView TextInputView { [Export("textInputView")] get => _view; }

    /// <inheritdoc/>
    public NSObject? WeakInputDelegate
    {
        [Export("inputDelegate")]
        get => _inputDelegate;
        [Export("setInputDelegate:")]
        set => _inputDelegate = value;
    }

    /// <summary>Gets UIKit's words, sentences, lines and paragraphs over <see cref="TextInRange"/>.</summary>
    public NSObject WeakTokenizer { [Export("tokenizer")] get => _tokenizer ??= new UITextInputStringTokenizer(this); }

    private sealed class SelectionRect(CGRect rect, bool start, bool end) : UITextSelectionRect
    {
        public override CGRect Rect => rect;

        public override NSWritingDirection WritingDirection => NSWritingDirection.LeftToRight;

        public override bool ContainsStart => start;

        public override bool ContainsEnd => end;

        public override bool IsVertical => false;
    }
}
