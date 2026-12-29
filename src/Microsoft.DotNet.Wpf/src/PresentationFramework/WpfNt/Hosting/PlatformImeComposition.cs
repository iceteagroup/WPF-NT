// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MS.Internal.Documents;
using MS.Win32;
using CompositionClause = global::WpfNt.Platform.Windowing.CompositionClause;
using CompositionClauseKind = global::WpfNt.Platform.Windowing.CompositionClauseKind;
using CompositionEvent = global::WpfNt.Platform.Windowing.CompositionEvent;
using CompositionEventKind = global::WpfNt.Platform.Windowing.CompositionEventKind;
using PixelRect = global::WpfNt.Platform.PixelRect;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// An input method's composition in a text editor on a platform window: WPF NT's <c>ImmComposition</c> (which
    /// handles IMM32's messages on Windows). The composition text is put into the editor's text through WPF's
    /// <see cref="FrameworkTextComposition"/> path (<c>TextInputStart</c>, <c>TextInputUpdate</c>, then
    /// <c>TextInput</c> with the result, as IMM32 and TSF raise them), in one undo unit, and underlined by a
    /// <see cref="CompositionAdorner"/> per clause; committing replaces it with the result, canceling removes it. The
    /// composition ends with its text kept (and the platform's input method is told) when the editor loses the
    /// focus, the caret is moved away from it, or the text is changed by someone else. One instance per UI thread.
    /// </summary>
    internal sealed class PlatformImeComposition : IPlatformCompositionHandler
    {
        private static readonly bool s_trace = Environment.GetEnvironmentVariable("WPFNT_TRACE_IME") is not null;

        [ThreadStatic]
        private static PlatformImeComposition s_current;

        private TextEditor _editor;
        private PlatformPresentationSource _source;
        private ITextPointer _startComposition;
        private ITextPointer _endComposition;
        private int _caretOffset = -1;
        private CompositionAdorner _compositionAdorner;
        private TextParentUndoUnit _compositionUndoUnit;
        private bool _handlingComposition;
        private bool _compositionModifiedByEventListener;
        private bool _areaUpdatePending;

        // The focused editor whose caret moves are followed (over-the-spot input methods, Fcitx 5's XIM, place their
        // preedit and candidates at the caret before any composition starts).
        private TextEditor _followed;
        private bool _hooked;
        private bool _updatingText;
        private bool _updatingComposition;

        private PlatformImeComposition()
        {
        }

        /// <summary>Gets this thread's instance (registering it with PresentationCore's platform input).</summary>
        internal static PlatformImeComposition Current
        {
            get
            {
                EnsureRegistered();
                return s_current ??= new PlatformImeComposition();
            }
        }

        /// <summary>Makes PresentationCore's platform input hand compositions to the editors.</summary>
        internal static void EnsureRegistered() => PlatformTextComposition.HandlerFactory ??= static () => Current;

        /// <inheritdoc/>
        public bool IsComposing => _startComposition is not null;

        /// <summary>
        /// Gets whether <paramref name="editor"/> shows a composition whose result isn't in its text yet, as
        /// <c>TextStore.IsEffectivelyComposing</c> tells for TSF.
        /// </summary>
        internal static bool IsComposingIn(TextEditor editor) =>
            s_current is { } current && current._editor == editor && (current._updatingComposition || current.IsComposing);

        /// <summary>Called by <c>TextEditor</c> when an editor gets the keyboard focus (outside Win32).</summary>
        internal static void OnGotFocus(TextEditor editor)
        {

            PlatformImeComposition current = Current;
            if (current._editor != editor)
            {
                current.CompleteComposition();
            }

            current.Follow(editor);
            current.ScheduleTextInputArea(editor);
        }

        /// <summary>
        /// Called by <c>TextEditor</c> when an editor loses the keyboard focus (outside Win32): its composition ends, and
        /// nothing here keeps the editor, whose window may have closed.
        /// </summary>
        internal static void OnLostFocus(TextEditor editor)
        {
            // A listener of the composition's own events may move the focus: the composition still needs its editor.
            if (s_current is not { _handlingComposition: false } current)
            {
                return;
            }

            if (current._followed == editor)
            {
                if (editor.Selection is { } selection)
                {
                    selection.Changed -= current.OnFollowedSelectionChanged;
                }

                current._followed = null;
            }

            if (current._editor == editor)
            {
                current.CompleteComposition();
                current._editor = null;
                current._source = null;
                current._compositionUndoUnit = null;
            }
        }

        private void Follow(TextEditor editor)
        {
            if (_followed == editor)
            {
                return;
            }

            if (_followed?.Selection is { } previous)
            {
                previous.Changed -= OnFollowedSelectionChanged;
            }

            _followed = editor;
            if (editor.Selection is { } selection)
            {
                selection.Changed += OnFollowedSelectionChanged;
            }
        }

        // As ImmComposition's caret tracking: the input method's spot follows the caret.
        private void OnFollowedSelectionChanged(object sender, EventArgs e)
        {
            if (_followed is { } editor && Keyboard.FocusedElement is DependencyObject focused && TextEditor._GetTextEditor(focused) == editor)
            {
                ScheduleTextInputArea(editor);
            }
        }

        /// <summary>Called by <c>TextEditor.CompleteComposition</c>: the composition ends as it is shown.</summary>
        internal static void Complete(TextEditor editor)
        {
            if (s_current is { } current && current._editor == editor)
            {
                current.CompleteComposition();
            }
        }

        /// <summary>Called by the editor's <c>TextInput</c> handler: puts the composition's result into the text.</summary>
        internal void UpdateCompositionText(FrameworkTextComposition composition)
        {
            UpdateCompositionText(composition, includeResultText: true, out _, out _);
        }

        /// <inheritdoc/>
        public bool OnComposition(PlatformPresentationSource source, in CompositionEvent e)
        {
            TextEditor editor = Keyboard.FocusedElement is DependencyObject focused ? TextEditor._GetTextEditor(focused) : null;
            if (editor is null || !editor._IsEnabled || editor.IsReadOnly || editor.TextView is null || editor.UiScope is null)
            {
                if (IsComposing)
                {
                    CompleteComposition();
                }

                return false;
            }

            if (_editor != editor)
            {
                CompleteComposition();
                Attach(editor);
            }

            _source = source;
            switch (e.Kind)
            {
                case CompositionEventKind.Start:
                    UpdateTextInputArea();
                    return true;

                case CompositionEventKind.Update:
                    if (e.Text.Length == 0)
                    {
                        if (IsComposing)
                        {
                            RaiseTextInputEvent(string.Empty);
                        }

                        return true;
                    }

                    UpdateComposition(e);
                    return true;

                case CompositionEventKind.Commit:
                    if (!IsComposing)
                    {
                        // Text committed without a composition is typed (overtype, undo merging, ...).
                        return false;
                    }

                    RaiseTextInputEvent(e.Text);
                    UpdateTextInputArea();
                    return true;

                case CompositionEventKind.Cancel:
                    if (IsComposing)
                    {
                        RaiseTextInputEvent(string.Empty);
                    }

                    return true;
            }

            return true;
        }

        /// <summary>Ends the composition with its text as it is shown, and tells the platform's input method.</summary>
        internal void CompleteComposition()
        {
            Unhook();
            if (!IsComposing)
            {
                return;
            }

            RemoveAdorner();
            _startComposition = null;
            _endComposition = null;
            _compositionUndoUnit = null;
            Unhook();
            _source?.Window?.EndComposition();

            // An editable ComboBox waits for the end of the composition, and no TextInput tells it about this one.
            if (_editor.UiScope is TextBox { TemplatedParent: ComboBox } textBox)
            {
                textBox.Dispatcher.BeginInvoke(DispatcherPriority.Normal, textBox.RaiseCourtesyTextChangedEvent);
            }
        }

        private void Attach(TextEditor editor)
        {
            _editor = editor;
            _compositionUndoUnit = null;
        }

        // While composing: the composition ends when the editor loses the focus, the caret moves away or the text is
        // changed by someone else; changes by the listeners of the public events abandon the update.
        private void Hook()
        {
            if (_hooked)
            {
                return;
            }

            _hooked = true;
            _editor.UiScope.LostKeyboardFocus += OnLostKeyboardFocus;
            _editor.Selection.Changed += OnSelectionChanged;
            _editor.TextContainer.Change += OnTextContainerChange;
        }

        private void Unhook()
        {
            if (!_hooked || _editor is null)
            {
                return;
            }

            _hooked = false;
            if (_editor.UiScope is { } scope)
            {
                scope.LostKeyboardFocus -= OnLostKeyboardFocus;
            }

            if (_editor.Selection is { } selection)
            {
                selection.Changed -= OnSelectionChanged;
            }

            if (_editor.TextContainer is { } container)
            {
                container.Change -= OnTextContainerChange;
            }
        }

        private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!_handlingComposition)
            {
                CompleteComposition();
            }
        }

        private void OnSelectionChanged(object sender, EventArgs e) => OnChangedByOthers();

        private void OnTextContainerChange(object sender, TextContainerChangeEventArgs args) => OnChangedByOthers();

        private void OnChangedByOthers()
        {
            if (_updatingText)
            {
                return;
            }

            if (_handlingComposition)
            {
                // A listener of TextInputStart/Update changed the text or the selection.
                _compositionModifiedByEventListener = true;
                return;
            }

            // The caret was moved (a click, an arrow key) or the text changed from code: the composition ends as it is.
            CompleteComposition();
        }

        // Shows the composition: TextInputStart on the first text, TextInputUpdate after (ImmComposition.UpdateCompositionString).
        private void UpdateComposition(in CompositionEvent e)
        {
            if (_handlingComposition)
            {
                return;
            }

            _handlingComposition = true;
            _updatingComposition = true;
            try
            {
                RemoveAdorner();
                string text = e.Text;
                _caretOffset = e.Caret < 0 || e.Caret > text.Length ? -1 : e.Caret;
                FrameworkTextComposition composition = TextStore.CreateComposition(_editor, this);
                _compositionModifiedByEventListener = false;
                bool handled;
                if (_startComposition is null)
                {
                    composition.Stage = TextCompositionStage.None;
                    composition.SetCompositionPositions(_editor.Selection.Start, _editor.Selection.End, text);
                    Hook();

                    // PUBLIC event.
                    handled = TextCompositionManager.StartComposition(composition);
                    if (handled || composition.PendingComplete || _compositionModifiedByEventListener)
                    {
                        // A listener took the composition: the input method is told to end it.
                        Unhook();
                        _source?.Window?.EndComposition();
                        return;
                    }

                    UpdateCompositionText(composition, includeResultText: true, out _startComposition, out _endComposition);
                    if (_startComposition is null)
                    {
                        Unhook();
                    }
                }
                else
                {
                    composition.Stage = TextCompositionStage.Started;
                    composition.SetCompositionPositions(_startComposition, _endComposition, text);

                    // PUBLIC event.
                    handled = TextCompositionManager.UpdateComposition(composition);
                    if (handled || composition.PendingComplete || _compositionModifiedByEventListener)
                    {
                        CompleteComposition();
                        return;
                    }

                    UpdateCompositionText(composition, includeResultText: true, out _startComposition, out _endComposition);
                }

                if (_compositionModifiedByEventListener)
                {
                    CompleteComposition();
                    return;
                }

                if (_startComposition is not null)
                {
                    SetCompositionAdorner(e.GetClauses(), text.Length);
                    UpdateTextInputArea();
                }
            }
            finally
            {
                _handlingComposition = false;
                _updatingComposition = false;
            }
        }

        // Ends the composition with its result (empty when canceled): TextInput, whose editor handler calls
        // UpdateCompositionText (ImmComposition.RaiseTextInputEvent).
        private void RaiseTextInputEvent(string result)
        {
            if (_handlingComposition)
            {
                return;
            }

            _handlingComposition = true;
            _updatingComposition = true;
            try
            {
                RemoveAdorner();
                FrameworkTextComposition composition = TextStore.CreateComposition(_editor, this);
                composition.Stage = TextCompositionStage.Started;
                composition.SetResultPositions(_startComposition, _endComposition, result);
                _startComposition = null;
                _endComposition = null;
                _caretOffset = -1;
                Unhook();

                // PUBLIC event.
                TextCompositionManager.CompleteComposition(composition);
                _compositionUndoUnit = null;
            }
            finally
            {
                _handlingComposition = false;
                _updatingComposition = false;
            }
        }

        // Puts the composition (or its result) into the text, in the composition's undo unit, and places the caret
        // (ImmComposition.UpdateCompositionText).
        private void UpdateCompositionText(FrameworkTextComposition composition, bool includeResultText, out ITextPointer start, out ITextPointer end)
        {
            start = null;
            end = null;
            if (_compositionModifiedByEventListener || _editor is null)
            {
                return;
            }

            bool isTextFiltered = false;
            UndoCloseAction undoCloseAction = UndoCloseAction.Rollback;
            OpenCompositionUndoUnit();
            bool wasUpdating = _updatingText;
            _updatingText = true;
            try
            {
                _editor.Selection.BeginChange();
                try
                {
                    ITextRange range;
                    string text;
                    if (composition._ResultStart is not null)
                    {
                        // The change below is the final text.
                        _updatingComposition = false;
                        range = new TextRange(composition._ResultStart, composition._ResultEnd, true /* ignoreTextUnitBoundaries */);
                        text = _editor._FilterText(composition.Text, range);
                        isTextFiltered = text != composition.Text;
                        if (isTextFiltered)
                        {
                            _caretOffset = Math.Min(_caretOffset, text.Length);
                        }
                    }
                    else
                    {
                        range = new TextRange(composition._CompositionStart, composition._CompositionEnd, true /* ignoreTextUnitBoundaries */);
                        text = composition.CompositionText;
                    }

                    _editor.SetText(range, text, InputLanguageManager.Current.CurrentInputLanguage);
                    start = range.Start;
                    end = range.End;
                    ITextPointer caretPosition = _caretOffset >= 0 ? start.CreatePointer(Math.Min(_caretOffset, start.GetOffsetToPosition(end)), LogicalDirection.Forward) : end;
                    _editor.Selection.Select(caretPosition, caretPosition);
                }
                finally
                {
                    _compositionModifiedByEventListener = false;
                    _editor.Selection.EndChange();
                    if (isTextFiltered)
                    {
                        _compositionModifiedByEventListener = true;
                    }
                }

                undoCloseAction = UndoCloseAction.Commit;
            }
            finally
            {
                _updatingText = wasUpdating;
                CloseCompositionUndoUnit(undoCloseAction, end);
            }
        }

        // Underlines the clauses: a thin line under typed and converted text, a thick one under the clause being converted.
        private void SetCompositionAdorner(IReadOnlyList<CompositionClause> clauses, int length)
        {
            if (clauses.Count == 0 || _editor.TextView is null)
            {
                return;
            }

            ITextPointer start = _startComposition;
            bool solidForeground = _editor.UiScope.GetValue(TextElement.ForegroundProperty) is SolidColorBrush;
            foreach (CompositionClause clause in clauses)
            {
                int from = Math.Clamp(clause.Start, 0, length);
                int to = Math.Clamp(clause.Start + clause.Length, from, length);
                if (to <= from)
                {
                    continue;
                }

                var attribute = new UnsafeNativeMethods.TF_DISPLAYATTRIBUTE();
                attribute.crLine.type = solidForeground ? UnsafeNativeMethods.TF_DA_COLORTYPE.TF_CT_NONE : UnsafeNativeMethods.TF_DA_COLORTYPE.TF_CT_COLORREF;
                attribute.crLine.indexOrColorRef = 0;
                attribute.lsStyle = UnsafeNativeMethods.TF_DA_LINESTYLE.TF_LS_SOLID;
                attribute.fBoldLine = clause.Kind == CompositionClauseKind.Target;
                attribute.bAttr = clause.Kind switch
                {
                    CompositionClauseKind.Target => UnsafeNativeMethods.TF_DA_ATTR_INFO.TF_ATTR_TARGET_CONVERTED,
                    CompositionClauseKind.Converted => UnsafeNativeMethods.TF_DA_ATTR_INFO.TF_ATTR_CONVERTED,
                    _ => UnsafeNativeMethods.TF_DA_ATTR_INFO.TF_ATTR_INPUT,
                };

                if (_compositionAdorner is null)
                {
                    _compositionAdorner = new CompositionAdorner(_editor.TextView);
                    _compositionAdorner.Initialize(_editor.TextView);
                }

                _compositionAdorner.AddAttributeRange(
                    start.CreatePointer(from, LogicalDirection.Backward),
                    start.CreatePointer(to, LogicalDirection.Forward),
                    new TextServicesDisplayAttribute(attribute));
            }

            if (_compositionAdorner is not null)
            {
                _editor.TextView.RenderScope.UpdateLayout();
                _compositionAdorner.InvalidateAdorner();
            }
        }

        private void RemoveAdorner()
        {
            _compositionAdorner?.Uninitialize();
            _compositionAdorner = null;
        }

        // Tells the platform's input method where the caret (or the composition) is, for its candidate window.
        private void ScheduleTextInputArea(TextEditor editor)
        {
            _editor ??= editor;
            if (_areaUpdatePending || editor != _editor && IsComposing)
            {
                return;
            }

            _areaUpdatePending = true;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                _areaUpdatePending = false;
                if (Keyboard.FocusedElement is DependencyObject focused && TextEditor._GetTextEditor(focused) == editor)
                {
                    if (!IsComposing)
                    {
                        _editor = editor;
                    }

                    _source = PresentationSource.CriticalFromVisual(editor.UiScope) as PlatformPresentationSource ?? _source;
                    UpdateTextInputArea();
                }
            }));
        }

        private void UpdateTextInputArea()
        {
            TextEditor editor = _editor;
            if (editor?.TextView is not { } view || view.RenderScope is not { } scope
                || PresentationSource.CriticalFromVisual(scope) is not PlatformPresentationSource source || source.Window is not { } window
                || source.RootVisual is not Visual root || !scope.IsDescendantOf(root))
            {
                return;
            }

            if (!view.IsValid)
            {
                scope.UpdateLayout();
                if (!view.IsValid)
                {
                    return;
                }
            }

            ITextPointer caret = editor.Selection.MovingPosition;
            Rect caretRect = view.GetRectangleFromTextPosition(caret);
            Rect area = caretRect;
            if (IsComposing)
            {
                Rect start = view.GetRectangleFromTextPosition(_startComposition);
                Rect end = view.GetRectangleFromTextPosition(_endComposition);
                if (s_trace)
                {
                    global::WpfNt.Platform.Diagnostics.TraceOutput.WriteLine($"WPF NT IME area: start={start} end={end} caret={caretRect}");
                }

                if (!start.IsEmpty && !end.IsEmpty && Math.Abs(start.Top - end.Top) < 1)
                {
                    area = Rect.Union(start, end);
                }
            }

            if (area.IsEmpty || caretRect.IsEmpty)
            {
                return;
            }

            GeneralTransform toRoot = scope.TransformToAncestor(root);
            Rect rootArea = toRoot.TransformBounds(area);
            Point rootCaret = toRoot.Transform(caretRect.TopLeft);
            double scale = window.Scale;
            var pixels = new PixelRect(
                (int)Math.Floor(rootArea.X * scale),
                (int)Math.Floor(rootArea.Y * scale),
                Math.Max(1, (int)Math.Ceiling(rootArea.Width * scale)),
                Math.Max(1, (int)Math.Ceiling(rootArea.Height * scale)));
            window.SetTextInputArea(pixels, Math.Max(0, (int)Math.Round((rootCaret.X - rootArea.X) * scale)));
        }

        // Opens the composition's undo unit, or reopens it when it is still the last unit (ImmComposition).
        private void OpenCompositionUndoUnit()
        {
            UndoManager undoManager = UndoManager.GetUndoManager(_editor.TextContainer.Parent);
            if (undoManager is not null && undoManager.IsEnabled && undoManager.OpenedUnit is null)
            {
                if (_compositionUndoUnit is not null && _compositionUndoUnit == undoManager.LastUnit && !_compositionUndoUnit.Locked)
                {
                    undoManager.Reopen(_compositionUndoUnit);
                }
                else
                {
                    _compositionUndoUnit = new TextParentUndoUnit(_editor.Selection);
                    undoManager.Open(_compositionUndoUnit);
                }
            }
            else
            {
                _compositionUndoUnit = null;
            }
        }

        private void CloseCompositionUndoUnit(UndoCloseAction undoCloseAction, ITextPointer compositionEnd)
        {
            UndoManager undoManager = UndoManager.GetUndoManager(_editor.TextContainer.Parent);
            if (undoManager is not null && undoManager.IsEnabled && undoManager.OpenedUnit is not null)
            {
                if (_compositionUndoUnit is not null)
                {
                    if (undoCloseAction == UndoCloseAction.Commit)
                    {
                        _compositionUndoUnit.RecordRedoSelectionState(compositionEnd, compositionEnd);
                    }

                    undoManager.Close(_compositionUndoUnit, undoCloseAction);
                }
            }
            else
            {
                _compositionUndoUnit = null;
            }
        }
    }
}
