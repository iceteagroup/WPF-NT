// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;

// UIKit accepts nil for these positions and ranges ("none"): the bindings declare them non-null.
#pragma warning disable CS8766

namespace WpfNt.Platform.iOS;

/// <summary>
/// The keyboard's text input while a WPF text box has the keyboard focus: a hidden view that becomes the first
/// responder (UIKit then shows the soft keyboard) and implements UIKeyInput and UITextInput (main thread). The text
/// lives in WPF: the document UIKit sees is only the marked text of a composition (kana or pinyin before conversion, a
/// dead key's accent), which is a WPF composition (<see cref="IosIme"/>): <c>setMarkedText:selectedRange:</c> updates
/// it, <c>unmarkText</c> keeps it, <c>insertText:</c> commits its result or types text, <c>deleteBackward</c> is
/// WPF's Backspace. Autocorrection, automatic capitalization and inline predictions are off (they need the text
/// around the caret). The caret and composition rectangles come from WPF (<c>SetTextInputArea</c>), so the
/// candidate bar and the text selection loupe appear at the caret.
/// </summary>
public sealed class IosTextInputView : UIView, IUITextInput
{
    private readonly IosHostView _host;
    private readonly IosPlatform _platform;
    private string _marked = string.Empty;
    private NSRange _markedSelection;
    private CGRect _caret = new(0, 0, 1, 20);
    private UITextInputStringTokenizer? _tokenizer;
    private NSObject? _inputDelegate;

    internal IosTextInputView(IosHostView host, IosPlatform platform)
    {
        _host = host;
        _platform = platform;
        UserInteractionEnabled = false;
        IsAccessibilityElement = false;
    }

    /// <summary>Gets whether a text box has the keyboard focus (the view is, or becomes, the first responder).</summary>
    internal bool Active { get; private set; }

    /// <inheritdoc/>
    public override bool CanBecomeFirstResponder => Active;

    /// <summary>A text box got (or lost) the keyboard focus: the soft keyboard shows (or hides).</summary>
    internal void SetActive(bool active, bool password)
    {
        bool reload = active && Active && password != SecureTextEntry;
        Active = active;
        SecureTextEntry = password;
        KeyboardType = password ? UIKeyboardType.ASCIICapable : UIKeyboardType.Default;
        if (active)
        {
            if (!IsFirstResponder)
            {
                BecomeFirstResponder();
            }
            else if (reload)
            {
                ReloadInputViews();
            }
        }
        else
        {
            Restart();
            if (IsFirstResponder)
            {
                ResignFirstResponder();
            }

            // The host view takes the hardware keyboard's keys.
            _host.BecomeFirstResponder();
        }
    }

    /// <summary>WPF ended the composition (focus or caret moved, text changed): the input method forgets its marked text.</summary>
    internal void Restart()
    {
        bool had = _marked.Length > 0;
        _inputDelegate?.PerformSelector(new Selector("textWillChange:"), this);
        _marked = string.Empty;
        _markedSelection = new NSRange(0, 0);
        _inputDelegate?.PerformSelector(new Selector("textDidChange:"), this);
        if (had)
        {
            IosLog.Debug("text input: composition ended by WPF");
        }
    }

    /// <summary>WPF's caret or composition (device pixels of the screen).</summary>
    internal void SetCaret(PixelRect area)
    {
        double scale = Math.Max(1.0, _platform.Density);
        _caret = new CGRect(area.X / scale, area.Y / scale, Math.Max(1, area.Width / scale), Math.Max(1, area.Height / scale));
    }

    // Hardware keys: WPF gets them as keys; text keys and every key while text is marked go to UIKit, which enters the
    // text through insertText: and the input method's marked text.

    /// <inheritdoc/>
    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        _platform.ClipboardCheck();
        if (_marked.Length > 0 || !_host.HandlePresses(presses, down: true, textInput: true))
        {
            base.PressesBegan(presses, evt);
        }
    }

    /// <inheritdoc/>
    public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (_marked.Length > 0 || !_host.HandlePresses(presses, down: false, textInput: true))
        {
            base.PressesEnded(presses, evt);
        }
    }

    // UIKeyInput.

    /// <inheritdoc/>
    [Export("hasText")]
    public bool HasText => true;

    /// <inheritdoc/>
    [Export("insertText:")]
    public void InsertText(string text)
    {
        _marked = string.Empty;
        IosLog.Debug($"text input: insert '{text}'");
        _platform.PostInput(() => _platform.Ime.Commit(text));
    }

    /// <inheritdoc/>
    [Export("deleteBackward")]
    public void DeleteBackward()
    {
        if (_marked.Length > 0)
        {
            SetMarkedText(_marked[..^1], new NSRange(_marked.Length - 1, 0));
            return;
        }

        IosLog.Debug("text input: delete backward");
        _platform.PostInput(() => _platform.Ime.DeleteSurrounding(1, 0));
    }

    // UITextInputTraits.

    /// <inheritdoc/>
    public UITextAutocapitalizationType AutocapitalizationType { [Export("autocapitalizationType")] get; [Export("setAutocapitalizationType:")] set; } = UITextAutocapitalizationType.None;

    /// <inheritdoc/>
    public UITextAutocorrectionType AutocorrectionType { [Export("autocorrectionType")] get; [Export("setAutocorrectionType:")] set; } = UITextAutocorrectionType.No;

    /// <inheritdoc/>
    public UITextSpellCheckingType SpellCheckingType { [Export("spellCheckingType")] get; [Export("setSpellCheckingType:")] set; } = UITextSpellCheckingType.No;

    /// <inheritdoc/>
    public UITextSmartQuotesType SmartQuotesType { [Export("smartQuotesType")] get; [Export("setSmartQuotesType:")] set; } = UITextSmartQuotesType.No;

    /// <inheritdoc/>
    public UITextSmartDashesType SmartDashesType { [Export("smartDashesType")] get; [Export("setSmartDashesType:")] set; } = UITextSmartDashesType.No;

    /// <inheritdoc/>
    public UITextSmartInsertDeleteType SmartInsertDeleteType { [Export("smartInsertDeleteType")] get; [Export("setSmartInsertDeleteType:")] set; } = UITextSmartInsertDeleteType.No;

    /// <inheritdoc/>
    public UITextInlinePredictionType InlinePredictionType { [Export("inlinePredictionType")] get; [Export("setInlinePredictionType:")] set; } = UITextInlinePredictionType.No;

    /// <inheritdoc/>
    public UIKeyboardType KeyboardType { [Export("keyboardType")] get; [Export("setKeyboardType:")] set; } = UIKeyboardType.Default;

    /// <inheritdoc/>
    public UIReturnKeyType ReturnKeyType { [Export("returnKeyType")] get; [Export("setReturnKeyType:")] set; } = UIReturnKeyType.Default;

    /// <inheritdoc/>
    public bool SecureTextEntry { [Export("isSecureTextEntry")] get; [Export("setSecureTextEntry:")] set; }

    // UITextInput: the document is the marked text.

    /// <inheritdoc/>
    [Export("textInRange:")]
    public string TextInRange(UITextRange range)
    {
        (int start, int end) = RangeOf(range);
        return start < end ? _marked[start..end] : string.Empty;
    }

    /// <inheritdoc/>
    [Export("replaceRange:withText:")]
    public void ReplaceText(UITextRange range, string text)
    {
        // Dictation and the keyboard's replacements: the marked text (or nothing) is replaced.
        if (_marked.Length > 0)
        {
            (int start, int end) = RangeOf(range);
            string replaced = _marked[..start] + text + _marked[end..];
            _marked = string.Empty;
            _platform.PostInput(() => _platform.Ime.Commit(replaced));
        }
        else
        {
            InsertText(text);
        }
    }

    /// <inheritdoc/>
    public UITextRange? SelectedTextRange
    {
        [Export("selectedTextRange")]
        get => _marked.Length > 0
            ? new IosTextRange((int)_markedSelection.Location, (int)(_markedSelection.Location + _markedSelection.Length))
            : new IosTextRange(0, 0);
        [Export("setSelectedTextRange:")]
        set
        {
            if (value is not null && _marked.Length > 0)
            {
                (int start, int end) = RangeOf(value);
                _markedSelection = new NSRange(start, end - start);
            }
        }
    }

    /// <inheritdoc/>
    public UITextRange? MarkedTextRange
    {
        [Export("markedTextRange")]
        get => _marked.Length > 0 ? new IosTextRange(0, _marked.Length) : null;
    }

    /// <inheritdoc/>
    public NSDictionary? MarkedTextStyle { [Export("markedTextStyle")] get; [Export("setMarkedTextStyle:")] set; }

    /// <inheritdoc/>
    [Export("setMarkedText:selectedRange:")]
    public void SetMarkedText(string? markedText, NSRange selectedRange)
    {
        string text = markedText ?? string.Empty;
        _marked = text;
        _markedSelection = selectedRange;
        int caret = (int)Math.Clamp((long)selectedRange.Location, 0, text.Length);
        IosLog.Debug($"text input: marked '{text}' caret {caret}");
        _platform.PostInput(() => _platform.Ime.Compose(text, caret));
    }

    /// <inheritdoc/>
    [Export("unmarkText")]
    public void UnmarkText()
    {
        if (_marked.Length == 0)
        {
            return;
        }

        _marked = string.Empty;
        IosLog.Debug("text input: unmark");
        _platform.PostInput(() => _platform.Ime.EndComposition());
    }

    /// <inheritdoc/>
    public UITextPosition BeginningOfDocument { [Export("beginningOfDocument")] get => new IosTextPosition(0); }

    /// <inheritdoc/>
    public UITextPosition EndOfDocument { [Export("endOfDocument")] get => new IosTextPosition(_marked.Length); }

    /// <inheritdoc/>
    [Export("textRangeFromPosition:toPosition:")]
    public UITextRange GetTextRange(UITextPosition fromPosition, UITextPosition toPosition) => new IosTextRange(Offset(fromPosition), Offset(toPosition));

    /// <inheritdoc/>
    [Export("positionFromPosition:offset:")]
    public UITextPosition? GetPosition(UITextPosition fromPosition, nint offset)
    {
        long target = Offset(fromPosition) + (long)offset;
        return target < 0 || target > _marked.Length ? null : new IosTextPosition((int)target);
    }

    /// <inheritdoc/>
    [Export("positionFromPosition:inDirection:offset:")]
    public UITextPosition? GetPosition(UITextPosition fromPosition, UITextLayoutDirection inDirection, nint offset)
    {
        long step = inDirection is UITextLayoutDirection.Left or UITextLayoutDirection.Up ? -(long)offset : (long)offset;
        return GetPosition(fromPosition, (nint)step);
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
    public NSObject? WeakInputDelegate
    {
        [Export("inputDelegate")]
        get => _inputDelegate;
        [Export("setInputDelegate:")]
        set => _inputDelegate = value;
    }

    /// <inheritdoc/>
    public NSObject WeakTokenizer
    {
        [Export("tokenizer")]
        get => _tokenizer ??= new UITextInputStringTokenizer(this);
    }

    /// <inheritdoc/>
    public UIView TextInputView
    {
        [Export("textInputView")]
        get => _host;
    }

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
        return direction is UITextLayoutDirection.Left or UITextLayoutDirection.Up
            ? new IosTextRange(Math.Max(0, offset - 1), offset)
            : new IosTextRange(offset, Math.Min(_marked.Length, offset + 1));
    }

    /// <inheritdoc/>
    [Export("baseWritingDirectionForPosition:inDirection:")]
    public NSWritingDirection GetBaseWritingDirection(UITextPosition forPosition, UITextStorageDirection direction) => NSWritingDirection.LeftToRight;

    /// <inheritdoc/>
    [Export("setBaseWritingDirection:forRange:")]
    public void SetBaseWritingDirectionforRange(NSWritingDirection writingDirection, UITextRange range)
    {
    }

    /// <inheritdoc/>
    [Export("firstRectForRange:")]
    public CGRect GetFirstRectForRange(UITextRange range) => _caret;

    /// <inheritdoc/>
    [Export("caretRectForPosition:")]
    public CGRect GetCaretRectForPosition(UITextPosition? position) => new(_caret.Right, _caret.Y, 2, _caret.Height);

    /// <inheritdoc/>
    [Export("selectionRectsForRange:")]
    public UITextSelectionRect[] GetSelectionRects(UITextRange range) => [];

    /// <inheritdoc/>
    [Export("closestPositionToPoint:")]
    public UITextPosition? GetClosestPositionToPoint(CGPoint point) => new IosTextPosition(_marked.Length);

    /// <inheritdoc/>
    [Export("closestPositionToPoint:withinRange:")]
    public UITextPosition? GetClosestPositionToPoint(CGPoint point, UITextRange withinRange) => GetPositionWithinRange(withinRange, UITextLayoutDirection.Right);

    /// <inheritdoc/>
    [Export("characterRangeAtPoint:")]
    public UITextRange? GetCharacterRangeAtPoint(CGPoint point) => null;

    private static int Offset(UITextPosition? position) => position is IosTextPosition p ? p.Offset : 0;

    private (int Start, int End) RangeOf(UITextRange? range)
    {
        if (range is not IosTextRange r)
        {
            return (0, 0);
        }

        int start = Math.Clamp(Math.Min(r.From, r.To), 0, _marked.Length);
        int end = Math.Clamp(Math.Max(r.From, r.To), 0, _marked.Length);
        return (start, end);
    }
}

/// <summary>A position in the text input's document (the marked text): an offset in UTF-16 code units.</summary>
internal sealed class IosTextPosition : UITextPosition
{
    internal IosTextPosition(int offset) => Offset = offset;

    internal int Offset { get; }
}

/// <summary>A range of the text input's document.</summary>
internal sealed class IosTextRange : UITextRange
{
    internal IosTextRange(int from, int to)
    {
        From = from;
        To = to;
    }

    internal int From { get; }

    internal int To { get; }

    /// <inheritdoc/>
    public override UITextPosition Start => new IosTextPosition(Math.Min(From, To));

    /// <inheritdoc/>
    public override UITextPosition End => new IosTextPosition(Math.Max(From, To));

    /// <inheritdoc/>
    public override bool IsEmpty => From == To;
}
