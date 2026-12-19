// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The document of WPF NT's TSF text store (the pure part of <see cref="TsfTextStore"/>, tested without Windows): a
/// transitory store (<c>TS_SS_TRANSITORY</c>) that holds only what the input method is composing, as Chromium's TSF
/// text store does. The input method edits it under its locks (<c>SetText</c>, <c>InsertTextAtSelection</c>,
/// <c>SetSelection</c>) and reports the composition's range; when the lock is released, <see cref="Flush"/> turns the
/// edits into WPF NT composition events: text before the composition was committed, the composition's text is updated
/// with its caret and clauses. When no composition is left the document is emptied, and the input method is told.
/// </summary>
internal sealed class TsfDocument
{
    private string _text = string.Empty;
    private int _selectionStart;
    private int _selectionEnd;
    private int _compositionStart = -1;
    private int _compositionEnd = -1;
    private int _reportedCommitted;
    private bool _edited;
    private bool _composingReported;
    private string _reportedComposition = string.Empty;
    private IReadOnlyList<CompositionClause>? _clauses;

    /// <summary>Gets the document's text.</summary>
    internal string Text => _text;

    internal int Length => _text.Length;

    internal int SelectionStart => _selectionStart;

    internal int SelectionEnd => _selectionEnd;

    /// <summary>Gets whether the input method has a composition (between its start and end notifications).</summary>
    internal bool InComposition => _compositionStart >= 0;

    /// <summary>Gets whether WPF was told of a composition that has not ended yet.</summary>
    internal bool ComposingReported => _composingReported;

    /// <summary>Checks a range of the document (<c>TS_E_INVALIDPOS</c> when false); an end of -1 is the document's end.</summary>
    internal bool ValidRange(int start, ref int end)
    {
        if (end == -1)
        {
            end = _text.Length;
        }

        return start >= 0 && start <= end && end <= _text.Length;
    }

    /// <summary>Replaces a range (<c>ITextStoreACP::SetText</c>); the selection becomes the end of the new text.</summary>
    internal bool SetText(int start, int end, string text)
    {
        if (!ValidRange(start, ref end))
        {
            return false;
        }

        _text = string.Concat(_text.AsSpan(0, start), text, _text.AsSpan(end));
        AdjustComposition(start, end, text.Length);
        _selectionStart = _selectionEnd = start + text.Length;
        _edited = true;
        return true;
    }

    /// <summary>Replaces the selection (<c>InsertTextAtSelection</c>); returns the inserted range.</summary>
    internal (int Start, int End) InsertAtSelection(string text)
    {
        int start = _selectionStart;
        SetText(_selectionStart, _selectionEnd, text);
        return (start, start + text.Length);
    }

    /// <summary>Selects a range (<c>SetSelection</c>).</summary>
    internal bool SetSelection(int start, int end)
    {
        if (!ValidRange(start, ref end))
        {
            return false;
        }

        _selectionStart = start;
        _selectionEnd = end;
        _edited = true;
        return true;
    }

    /// <summary>The input method started a composition (<c>OnStartComposition</c>) or moved it (<c>OnUpdateComposition</c>).</summary>
    internal void SetComposition(int start, int length)
    {
        start = Math.Clamp(start, 0, _text.Length);
        _compositionStart = start;
        _compositionEnd = Math.Clamp(start + Math.Max(0, length), start, _text.Length);
        _edited = true;
    }

    /// <summary>The composition ended (<c>OnEndComposition</c>): its text is committed.</summary>
    internal void EndComposition()
    {
        _compositionStart = _compositionEnd = -1;
        _clauses = null;
        _edited = true;
    }

    /// <summary>
    /// Sets the composition's clauses from the input method's display attributes (ranges of the document with their
    /// TSF attribute, <c>TF_DA_ATTR_INFO</c>).
    /// </summary>
    internal void SetAttributes(IReadOnlyList<(int Start, int Length, int Attribute)> ranges)
    {
        if (_compositionStart < 0)
        {
            return;
        }

        var clauses = new List<CompositionClause>();
        foreach ((int start, int length, int attribute) in ranges)
        {
            int s = Math.Max(start, _compositionStart);
            int e = Math.Min(start + length, _compositionEnd);
            if (e > s)
            {
                clauses.Add(new CompositionClause(s - _compositionStart, e - s, ClauseKind(attribute)));
            }
        }

        clauses.Sort((a, b) => a.Start.CompareTo(b.Start));
        _clauses = clauses.Count > 0 ? clauses : null;
        _edited = true;
    }

    /// <summary>A TSF display attribute (<c>TF_DA_ATTR_INFO</c>) as a clause kind.</summary>
    internal static CompositionClauseKind ClauseKind(int attribute) => attribute switch
    {
        1 /* TF_ATTR_TARGET_CONVERTED */ or 3 /* TF_ATTR_TARGET_NOTCONVERTED */ => CompositionClauseKind.Target,
        2 /* TF_ATTR_CONVERTED */ or 5 /* TF_ATTR_FIXEDCONVERTED */ => CompositionClauseKind.Converted,
        _ => CompositionClauseKind.Input,
    };

    /// <summary>
    /// Turns the edits since the last flush into composition events. <paramref name="reset"/> is true when the document
    /// was emptied (no composition is left): the input method must be told of the text and selection change
    /// (<paramref name="oldLength"/> characters removed).
    /// </summary>
    internal List<CompositionEvent> Flush(out bool reset, out int oldLength)
    {
        var events = new List<CompositionEvent>();
        reset = false;
        oldLength = _text.Length;
        if (!_edited)
        {
            return events;
        }

        _edited = false;
        int committedEnd = _compositionStart >= 0 ? _compositionStart : _text.Length;
        committedEnd = Math.Max(committedEnd, _reportedCommitted);
        if (committedEnd > _reportedCommitted)
        {
            string committed = _text[_reportedCommitted..committedEnd];
            if (!_composingReported)
            {
                events.Add(CompositionEvent.Start());
            }

            events.Add(CompositionEvent.Commit(committed));
            _composingReported = false;
            _reportedComposition = string.Empty;
            _reportedCommitted = committedEnd;
        }

        string composition = _compositionStart >= 0 ? _text[_compositionStart.._compositionEnd] : string.Empty;
        if (composition.Length > 0)
        {
            if (!_composingReported)
            {
                events.Add(CompositionEvent.Start());
                _composingReported = true;
            }

            int caret = Math.Clamp(_selectionEnd - _compositionStart, 0, composition.Length);
            events.Add(CompositionEvent.Update(composition, caret, _clauses));
            _reportedComposition = composition;
        }
        else if (_composingReported)
        {
            // The composition was emptied (deleted or canceled) without a result.
            events.Add(CompositionEvent.Cancel());
            _composingReported = false;
            _reportedComposition = string.Empty;
        }

        if (_compositionStart < 0 && _text.Length > 0)
        {
            Reset();
            reset = true;
        }

        return events;
    }

    /// <summary>Empties the document (the composition was ended by the application or flushed).</summary>
    internal void Reset()
    {
        _text = string.Empty;
        _selectionStart = _selectionEnd = 0;
        _compositionStart = _compositionEnd = -1;
        _reportedCommitted = 0;
        _composingReported = false;
        _reportedComposition = string.Empty;
        _clauses = null;
        _edited = false;
    }

    // Keeps the composition's range over a replacement of [start, end) by length characters.
    private void AdjustComposition(int start, int end, int length)
    {
        if (_compositionStart < 0)
        {
            return;
        }

        int delta = length - (end - start);
        if (end <= _compositionStart)
        {
            _compositionStart += delta;
            _compositionEnd += delta;
        }
        else if (start <= _compositionEnd)
        {
            _compositionStart = Math.Min(_compositionStart, start);
            _compositionEnd = Math.Max(_compositionEnd + delta, start + length);
        }

        _compositionStart = Math.Clamp(_compositionStart, 0, _text.Length);
        _compositionEnd = Math.Clamp(_compositionEnd, _compositionStart, _text.Length);
    }
}
