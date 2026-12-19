// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The content view's <c>NSTextInputClient</c>: text typed through the key bindings and input methods. Inserted text is
/// WPF text input; marked text (an input method's composition: Japanese, Chinese, Korean, and dead keys such as
/// Option+E) becomes WPF NT composition events, with clauses from the marked text's underlines (thick: the clause being
/// converted) and the caret from its selected range. The candidate window is placed at the text input area WPF NT
/// reports (<see cref="IPlatformWindow.SetTextInputArea"/>).
/// </summary>
internal sealed unsafe class MacTextInput
{
    private readonly MacWindow _window;
    private string _marked = string.Empty;
    private int _caret;
    private bool _composing;
    private bool _discarding;
    private bool _inKey;

    internal MacTextInput(MacWindow window) => _window = window;

    internal bool HasMarkedText => _marked.Length > 0;

    internal NSRange MarkedRange => _marked.Length > 0 ? new NSRange(0, _marked.Length) : NSRange.Empty;

    internal NSRange SelectedRange => _marked.Length > 0 ? new NSRange(_caret, 0) : new NSRange(0, 0);

    /// <summary>A key is about to be interpreted by the text system.</summary>
    internal void BeginKey() => _inKey = true;

    /// <summary>The key was interpreted.</summary>
    internal void EndKey() => _inKey = false;

    /// <summary>Gets whether the text system interprets a key of the view now (text it inserts is that key's).</summary>
    internal bool InKey => _inKey;

    /// <summary><c>setMarkedText:selectedRange:replacementRange:</c>: the composition changed.</summary>
    internal void SetMarkedText(nint text, NSRange selected)
    {
        if (_discarding)
        {
            return;
        }

        string marked = ObjC.ToManagedString(text) ?? string.Empty;
        if (marked.Length == 0)
        {
            _marked = string.Empty;
            _caret = 0;
            if (_composing)
            {
                _composing = false;
                _window.Client.OnComposition(CompositionEvent.Cancel());
            }

            return;
        }

        if (!_composing)
        {
            _composing = true;
            _window.Client.OnComposition(CompositionEvent.Start());
        }

        _marked = marked;
        _caret = selected.Location >= 0 && selected.Location <= marked.Length ? (int)selected.Location : marked.Length;
        IReadOnlyList<CompositionClause>? clauses = Clauses(text, marked.Length);
        _window.Client.OnComposition(CompositionEvent.Update(marked, _caret, clauses));
    }

    /// <summary><c>unmarkText</c>: the input method accepts the composition as it is.</summary>
    internal void UnmarkText()
    {
        string marked = _marked;
        _marked = string.Empty;
        _caret = 0;
        if (_composing && !_discarding)
        {
            _composing = false;
            _window.Client.OnComposition(CompositionEvent.Commit(marked));
        }
    }

    /// <summary><c>insertText:replacementRange:</c>: text is entered (ending a composition when there is one).</summary>
    internal void InsertText(nint text)
    {
        string inserted = ObjC.ToManagedString(text) ?? string.Empty;
        _marked = string.Empty;
        _caret = 0;
        if (_composing)
        {
            _composing = false;
            _window.Client.OnComposition(CompositionEvent.Commit(inserted));
            return;
        }

        if (MacInput.FilterText(inserted) is { } filtered)
        {
            _window.Client.OnTextInput(filtered);
        }
    }

    /// <summary>The application ended the composition: the input method forgets it (<c>discardMarkedText</c>).</summary>
    internal void Discard()
    {
        if (!_composing && _marked.Length == 0)
        {
            return;
        }

        _composing = false;
        _marked = string.Empty;
        _caret = 0;
        if (_window.NSView != 0)
        {
            _discarding = true;
            try
            {
                nint context = ObjC.Send(_window.NSView, "inputContext");
                if (context != 0)
                {
                    ObjC.Send(context, "discardMarkedText");
                }
            }
            finally
            {
                _discarding = false;
            }
        }
    }

    /// <summary>The attributes marked text may carry (underlines and clause segments).</summary>
    internal static nint ValidAttributes() => ObjC.NSArray([ObjC.NSString("NSUnderline"), ObjC.NSString("NSMarkedClauseSegment")]);

    // Clauses from an attributed string's underline styles: thick (or double) underlines are the clause being converted.
    private static IReadOnlyList<CompositionClause>? Clauses(nint text, int length)
    {
        if (!ObjC.SendBool(text, "isKindOfClass:", ObjC.Class("NSAttributedString")))
        {
            return null;
        }

        var runs = new List<(int Start, int Length, long Style)>();
        nint attribute = ObjC.NSString("NSUnderline");
        int index = 0;
        while (index < length)
        {
            NSRange range;
            nint value = AttributeAt(text, attribute, index, &range);
            long style = value == 0 ? 0 : (long)ObjC.Send(value, "integerValue");
            int start = (int)range.Location;
            int runLength = Math.Max(1, (int)range.Length - (index - start));
            runs.Add((index, Math.Min(runLength, length - index), style));
            index += runLength;
        }

        return ClausesFromUnderlines(runs);
    }

    /// <summary>Clauses from underline runs (NSUnderlineStyle: 1 single, 2 thick, 9 double): one run is the input itself.</summary>
    internal static IReadOnlyList<CompositionClause>? ClausesFromUnderlines(IReadOnlyList<(int Start, int Length, long Style)> runs)
    {
        if (runs.Count <= 1)
        {
            return null;
        }

        var clauses = new List<CompositionClause>(runs.Count);
        foreach ((int start, int length, long style) in runs)
        {
            CompositionClauseKind kind = (style & 0xFF) is 2 or 9 ? CompositionClauseKind.Target : CompositionClauseKind.Converted;
            clauses.Add(new CompositionClause(start, length, kind));
        }

        return clauses;
    }

    private static nint AttributeAt(nint text, nint attribute, int index, NSRange* range) =>
        ObjC.Send(text, "attribute:atIndex:effectiveRange:", attribute, index, (nint)range);
}
