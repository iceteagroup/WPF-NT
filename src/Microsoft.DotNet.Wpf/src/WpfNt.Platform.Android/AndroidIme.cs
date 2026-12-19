// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Android;

/// <summary>
/// The input method's text on WPF's UI thread, as WPF compositions (<see cref="IPlatformWindowClient.OnComposition"/>):
/// composing text (<c>setComposingText</c>, a word the input method is still guessing) is a composition, shown
/// underlined in place in text boxes with WPF's <c>TextInputStart</c>/<c>TextInputUpdate</c> events;
/// <c>finishComposingText</c> commits it as it is, <c>commitText</c> commits its result (<c>TextInput</c>), or is typed
/// text when nothing is composed. New lines are the Enter key.
/// <para>
/// The focused <see cref="TextBox"/>'s text and selection are shown to the input method (<see cref="EditorState"/>,
/// sent to the main thread after every change): the input connection keeps a copy that the input method reads
/// (<c>getTextBeforeCursor</c>, <c>getExtractedText</c>, ...) and edits ahead of WPF, so input methods that need the
/// text around the caret (Gboard) compose words, recompose a word the caret returns to (<c>setComposingRegion</c>),
/// move the caret (<c>setSelection</c>) and delete exactly around it. Other editors (password boxes, rich text boxes)
/// show the input method no text.
/// </para>
/// <para>
/// The input method edits its copy on the main thread while WPF applies the edits (and key events, which do not go
/// through the copy) later on the UI thread, so an edit can arrive for text that has moved on: Gboard on Android 14
/// recomposes the word before the caret (<c>setComposingRegion</c>) as soon as it learns of a typed letter, and the
/// region can arrive after the next letter was typed. As in Android's editors, marking a region never moves the caret:
/// a region around WPF's caret is shown as a composition at once; a region away from it is only remembered (WPF shows
/// compositions at the caret), and becomes the composition, or is replaced, when the input method sets composing text
/// or commits text; a key, a selection or a deletion forgets it.
/// </para>
/// <para>
/// This class only uses WPF and the platform layer (<see cref="IAndroidImeHost"/>), so its logic is tested on every
/// operating system (tests/WPF-NT/Modern, AndroidImeTests).
/// </para>
/// </summary>
internal sealed class AndroidIme
{
    private readonly IAndroidImeHost _host;
    private string _composing = string.Empty;
    private IPlatformWindowClient? _window;
    private TextBox? _box;
    private (int Start, int End)? _region;
    private int _appliedSeq;
    private bool _stateQueued;

    internal AndroidIme(IAndroidImeHost host) => _host = host;

    /// <summary>Gets whether a composition is shown.</summary>
    internal bool IsComposing => _window is not null;

    /// <summary>Gets the composing region the input method marked away from the caret, if any (not shown in WPF).</summary>
    internal (int Start, int End)? PendingRegion => _region;

    /// <summary>Gets the text box whose text the input method sees, if any.</summary>
    internal TextBox? Editor => _box;

    /// <summary>Starts following WPF (UI thread, once WPF runs).</summary>
    internal void Initialize()
    {
    }

    /// <summary>
    /// The keyboard focus moved: the input method sees the text of the newly focused text box (none for other
    /// elements); the state is sent to the main thread at once, ahead of the input method's restart.
    /// </summary>
    internal void Attach(IInputElement? focused)
    {
        TextBox? box = focused is TextBox { IsReadOnly: false } t ? t : null;
        if (!ReferenceEquals(box, _box))
        {
            if (_box is not null)
            {
                _box.TextChanged -= OnEditorChanged;
                _box.SelectionChanged -= OnEditorChanged;
            }

            _box = box;
            if (box is not null)
            {
                box.TextChanged += OnEditorChanged;
                box.SelectionChanged += OnEditorChanged;
            }
        }

        SendState();
    }

    /// <summary>The main thread's input connection sent an edit (<paramref name="seq"/>): it ran here.</summary>
    internal void Applied(int seq)
    {
        _appliedSeq = seq;

        // Even an edit that changed nothing is answered, so the connection's copy is checked against WPF.
        QueueState();
    }

    private void OnEditorChanged(object? sender, RoutedEventArgs e) => QueueState();

    private void QueueState()
    {
        if (_stateQueued || _box is not { } box)
        {
            return;
        }

        _stateQueued = true;
        box.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            _stateQueued = false;
            SendState();
        }));
    }

    /// <summary>Gets what the input method sees now (UI thread).</summary>
    internal EditorState CurrentState()
    {
        if (_box is { } box && box.IsKeyboardFocused)
        {
            int start = box.SelectionStart;
            return new EditorState(true, box.Text ?? string.Empty, start, start + box.SelectionLength, _appliedSeq, IsComposing || _region is not null);
        }

        return new EditorState(false, string.Empty, 0, 0, _appliedSeq, IsComposing);
    }

    private void SendState() => _host.SendEditorState(CurrentState());

    /// <summary>The input method set the composing text.</summary>
    internal void Compose(string text, int caret = -1)
    {
        if (_window is null)
        {
            if (text.Length == 0 || _host.ActiveClient is not { } window)
            {
                _region = null;
                return;
            }

            // A region marked away from the caret: the composing text replaces it (selected, then composed over).
            SelectRegion();
            _window = window;
            _window.OnComposition(CompositionEvent.Start());
        }

        // A new line in composing text ends the composition at it (Enter), the rest starts a new one.
        if (text.Contains('\n', StringComparison.Ordinal))
        {
            Commit(text);
            return;
        }

        _composing = text;
        _window.OnComposition(CompositionEvent.Update(text, caret));
    }

    /// <summary>The input method committed text: the composition's result, or typed text.</summary>
    internal void Commit(string text)
    {
        // Committed text replaces a region marked away from the caret.
        if (_window is null)
        {
            SelectRegion();
        }

        IPlatformWindowClient? window = _window ?? _host.ActiveClient;
        bool composing = _window is not null;
        _window = null;
        _composing = string.Empty;
        if (window is null)
        {
            return;
        }

        // A new line is the Enter key; the rest is text.
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                SendKey(window, 0x0D);
            }

            if (i == 0 && composing)
            {
                window.OnComposition(CompositionEvent.Commit(lines[0]));
            }
            else if (lines[i].Length > 0)
            {
                window.OnTextInput(lines[i]);
            }
        }
    }

    /// <summary>The input method finished composing: the composition is kept as it is shown.</summary>
    internal void EndComposition()
    {
        _region = null;
        if (_window is not null)
        {
            Commit(_composing);
        }
    }

    /// <summary>WPF ended the composition (focus moved, the caret moved, the text changed): it is forgotten here.</summary>
    internal void Reset()
    {
        _window = null;
        _region = null;
        _composing = string.Empty;
    }

    // Selects the region marked away from the caret (so the next composition or text replaces it), and forgets it.
    private void SelectRegion()
    {
        if (_region is not { } region)
        {
            return;
        }

        _region = null;
        if (_box is { IsKeyboardFocused: true } box && region.End <= (box.Text ?? string.Empty).Length)
        {
            box.Select(region.Start, region.End - region.Start);
        }
    }

    /// <summary>
    /// The input method made existing text the composition (<c>setComposingRegion</c>: a word it recomposes, for
    /// example after a backspace into it): the range is selected and shown as a composition of its text, with the caret
    /// where it was in it. <paramref name="word"/> is the region's text in the input connection's copy.
    /// </summary>
    /// <remarks>
    /// WPF shows a composition at the caret, so a region is composed at once only when WPF's caret is in it (no
    /// selection). A region away from the caret is remembered without moving the caret (<see cref="PendingRegion"/>):
    /// selecting it would put the caret back in the word, and when the region was stale (Gboard answering the editor
    /// state of a letter while the next letter was already typed), the next letters would go there ("hello" typed as
    /// "hlloe"). A region whose text in WPF is no longer <paramref name="word"/> is ignored.
    /// </remarks>
    internal void ComposeRegion(int start, int end, string? word = null)
    {
        EndComposition();
        if (_box is not { IsKeyboardFocused: true } box)
        {
            return;
        }

        string text = box.Text ?? string.Empty;
        if (end < start)
        {
            (start, end) = (end, start);
        }

        if (start < 0 || end > text.Length || end == start)
        {
            return;
        }

        string region = text.Substring(start, end - start);
        if (word is not null && !string.Equals(word, region, StringComparison.Ordinal))
        {
            return;
        }

        int caret = box.SelectionStart;
        if (box.SelectionLength != 0 || caret < start || caret > end)
        {
            _region = (start, end);
            return;
        }

        box.Select(start, end - start);
        Compose(region, caret - start);
    }

    /// <summary>The input method moved the caret or selected text (<c>setSelection</c>).</summary>
    internal void Select(int start, int end)
    {
        if (_box is not { IsKeyboardFocused: true } box)
        {
            return;
        }

        // The composition stays as it is shown (WPF ends it when the selection moves).
        EndComposition();
        int length = (box.Text ?? string.Empty).Length;
        start = Math.Clamp(start, 0, length);
        end = Math.Clamp(end, 0, length);
        box.Select(Math.Min(start, end), Math.Abs(end - start));
    }

    /// <summary>The input method deleted text around the caret (UTF-16 code units before the selection and after it).</summary>
    internal void DeleteSurrounding(int before, int after)
    {
        _region = null;

        // A text box whose text the input method sees: exactly the code units it means, the selection kept.
        if (_window is null && _box is { IsKeyboardFocused: true } box)
        {
            string text = box.Text ?? string.Empty;
            int start = box.SelectionStart, end = start + box.SelectionLength;
            int from = Math.Max(0, start - Math.Max(0, before));
            int to = Math.Min(text.Length, end + Math.Max(0, after));
            if (from == start && to == end)
            {
                return;
            }

            box.BeginChange();
            try
            {
                if (to > end)
                {
                    box.Select(end, to - end);
                    box.SelectedText = string.Empty;
                }

                if (from < start)
                {
                    box.Select(from, start - from);
                    box.SelectedText = string.Empty;
                }

                box.Select(from, end - start);
            }
            finally
            {
                box.EndChange();
            }

            return;
        }

        EndComposition();
        if (_host.ActiveClient is not { } window)
        {
            return;
        }

        IInputElement? focused = Keyboard.FocusedElement;
        for (int i = 0; i < before; i++)
        {
            Delete(window, focused, forward: false);
        }

        for (int i = 0; i < after; i++)
        {
            Delete(window, focused, forward: true);
        }
    }

    // A text editor deletes through its editing command (a synthesized key that WPF handles would make the platform
    // drop the next text input, as Win32 does not translate a handled key into WM_CHAR); anything else gets the key.
    private static void Delete(IPlatformWindowClient window, IInputElement? focused, bool forward)
    {
        RoutedUICommand command = forward ? EditingCommands.Delete : EditingCommands.Backspace;
        if (focused is not null && command.CanExecute(null, focused))
        {
            command.Execute(null, focused);
            return;
        }

        SendKey(window, forward ? 0x2E : 0x08);
    }

    /// <summary>A key press and release (a virtual key) for a window.</summary>
    internal static void SendKey(IPlatformWindowClient window, int virtualKey, KeyModifiers modifiers = KeyModifiers.None)
    {
        int time = Environment.TickCount;
        window.OnKey(new KeyEvent(true, virtualKey, 0, false, modifiers, time));
        window.OnKey(new KeyEvent(false, virtualKey, 0, false, modifiers, time));
    }
}

/// <summary>What <see cref="AndroidIme"/> needs of the platform (UI thread).</summary>
internal interface IAndroidImeHost
{
    /// <summary>Gets the client of the window that has the keyboard focus, if any.</summary>
    IPlatformWindowClient? ActiveClient { get; }

    /// <summary>Sends the editor's state to the input connection (main thread).</summary>
    void SendEditorState(EditorState state);
}

/// <summary>
/// The focused editor as the input method sees it: whether its text is shown (<paramref name="Exposed"/>), the text and
/// the selection (UTF-16 offsets), the last input connection edit WPF had applied (<paramref name="Seq"/>), and whether
/// WPF shows a composition (<paramref name="Composing"/>).
/// </summary>
internal readonly record struct EditorState(bool Exposed, string Text, int SelectionStart, int SelectionEnd, int Seq, bool Composing = false);
