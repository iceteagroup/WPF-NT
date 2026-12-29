// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MS.Win32;
using FileDropEvent = global::WpfNt.Platform.Windowing.FileDropEvent;
using FileDropEventKind = global::WpfNt.Platform.Windowing.FileDropEventKind;
using InputState = global::WpfNt.Platform.Input.InputState;
using IPlatformDragSource = global::WpfNt.Platform.Windowing.IPlatformDragSource;
using IPlatformWindowClient = global::WpfNt.Platform.Windowing.IPlatformWindowClient;
using KeyEvent = global::WpfNt.Platform.Windowing.KeyEvent;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;
using PlatformCursor = global::WpfNt.Platform.Windowing.PlatformCursor;
using PlatformDragContinuation = global::WpfNt.Platform.Windowing.PlatformDragContinuation;
using PlatformDragEffects = global::WpfNt.Platform.Windowing.PlatformDragEffects;
using PointerButton = global::WpfNt.Platform.Windowing.PointerButton;
using PointerEvent = global::WpfNt.Platform.Windowing.PointerEvent;
using PointerEventKind = global::WpfNt.Platform.Windowing.PointerEventKind;
using SimulatedInput = global::WpfNt.Platform.Input.SimulatedInput;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// <c>DragDrop.DoDragDrop</c> outside Win32 (OLE's <c>DoDragDrop</c> with WPF's <c>OleDragSource</c>): the data
    /// object is offered in the formats platforms share (text, HTML, files, links, PNG, named formats) and the platform
    /// window of the drag source runs the system's drag loop (<c>IPlatformWindow.DoDragDrop</c>: OLE on Windows, XDND
    /// on X11), raising WPF's <c>QueryContinueDrag</c> and <c>GiveFeedback</c> events. While it runs, WPF NT's own
    /// windows receive the drag with the original data object (every format) and the allowed effects
    /// (<see cref="Current"/>). Platforms without a system drag (SDL, headless, Android, iOS) get a drag between the
    /// application's own windows (<see cref="RunInProcess"/>).
    /// </summary>
    internal sealed class PlatformDragSource : IPlatformDragSource
    {
        // OLE results of IDropSource.
        private const int DRAGDROP_S_DROP = 0x00040100;
        private const int DRAGDROP_S_CANCEL = 0x00040101;
        private const int DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;

        // MK_* key states of QueryContinueDrag.
        private const int MK_LBUTTON = 0x0001;
        private const int MK_RBUTTON = 0x0002;
        private const int MK_SHIFT = 0x0004;
        private const int MK_CONTROL = 0x0008;
        private const int MK_MBUTTON = 0x0010;
        private const int MK_ALT = 0x0020;

        [ThreadStatic]
        private static PlatformDragSource s_current;

        private readonly UnsafeNativeMethods.IOleDropSource _source;

        private PlatformDragSource(DependencyObject dragSource, DataObject data, DragDropEffects allowedEffects)
        {
            _source = new OleDragSource(dragSource);
            Data = data;
            AllowedEffects = allowedEffects;
        }

        /// <summary>Gets the drag the current thread runs, or null.</summary>
        internal static PlatformDragSource Current => s_current;

        /// <summary>Gets the data object being dragged.</summary>
        internal DataObject Data { get; }

        /// <summary>Gets the effects the drag source allows.</summary>
        internal DragDropEffects AllowedEffects { get; }

        /// <summary>Drags data out of the platform window of <paramref name="dragSource"/>; returns the drop's effect.</summary>
        internal static DragDropEffects DoDragDrop(DependencyObject dragSource, DataObject data, DragDropEffects allowedEffects)
        {
            global::WpfNt.Platform.PlatformServices.ThrowIfBlockingUnsupported("DragDrop.DoDragDrop", "await DragDrop.DoDragDropAsync(...)");
            Visual visual = dragSource as Visual ?? (dragSource is ContentElement element ? InputElement.GetContainingVisual(element) as Visual : null);
            if (visual is null || PresentationSource.CriticalFromVisual(visual) is not PlatformPresentationSource { Window: { } window } origin || s_current is not null)
            {
                return DragDropEffects.None;
            }

            var drag = new PlatformDragSource(dragSource, data, allowedEffects);
            var inputManager = (InputManager)visual.Dispatcher.InputManager;
            s_current = drag;
            inputManager?.InDragDrop = true;
            try
            {
                global::WpfNt.Platform.PlatformClipboardContent content = PlatformClipboard.ToContent(data) ?? new global::WpfNt.Platform.PlatformClipboardContent();

                // Simulated input never reaches the system's drag loop, which reads the real pointer.
                PlatformDragEffects? effect = SimulatedInput.IsActive ? null : window.DoDragDrop(content, (PlatformDragEffects)((int)allowedEffects & 7), drag);
                if (effect is { } result)
                {
                    return (DragDropEffects)(int)result;
                }

                // The platform cannot drag (SDL, headless, mobile): a drag between the application's own windows.
                return drag.RunInProcess(origin);
            }
            finally
            {
                s_current = null;
                inputManager?.InDragDrop = false;
            }
        }

        /// <summary>
        /// <c>DragDrop.DoDragDropAsync</c>: as <see cref="DoDragDrop"/> without a nested dispatcher frame. Where the
        /// platform has a drag loop of its own (which blocks) and the thread may block, that loop runs and the task
        /// returned is complete; otherwise the drag between the application's own windows starts, the method returns,
        /// and the task completes with the drop's effect when the drag ends.
        /// </summary>
        internal static System.Threading.Tasks.Task<DragDropEffects> DoDragDropAsync(DependencyObject dragSource, DataObject data, DragDropEffects allowedEffects, Action completed)
        {
            Visual visual = dragSource as Visual ?? (dragSource is ContentElement element ? InputElement.GetContainingVisual(element) as Visual : null);
            if (visual is null || PresentationSource.CriticalFromVisual(visual) is not PlatformPresentationSource { Window: { } window } origin || s_current is not null)
            {
                completed?.Invoke();
                return System.Threading.Tasks.Task.FromResult(DragDropEffects.None);
            }

            var drag = new PlatformDragSource(dragSource, data, allowedEffects);
            var inputManager = (InputManager)visual.Dispatcher.InputManager;
            s_current = drag;
            inputManager?.InDragDrop = true;
            bool pending = false;
            try
            {
                if (global::WpfNt.Platform.PlatformServices.BlockingCallsSupported && !SimulatedInput.IsActive)
                {
                    global::WpfNt.Platform.PlatformClipboardContent content = PlatformClipboard.ToContent(data) ?? new global::WpfNt.Platform.PlatformClipboardContent();
                    PlatformDragEffects? effect = window.DoDragDrop(content, (PlatformDragEffects)((int)allowedEffects & 7), drag);
                    if (effect is { } result)
                    {
                        return System.Threading.Tasks.Task.FromResult((DragDropEffects)(int)result);
                    }
                }

                var completion = new System.Threading.Tasks.TaskCompletionSource<DragDropEffects>();
                drag._ended = () =>
                {
                    drag.EndInProcess();
                    s_current = null;
                    inputManager?.InDragDrop = false;
                    try
                    {
                        completed?.Invoke();
                    }
                    finally
                    {
                        completion.TrySetResult(drag._result);
                    }
                };
                pending = true;
                drag.BeginInProcess(origin);
                return completion.Task;
            }
            finally
            {
                if (!pending)
                {
                    s_current = null;
                    inputManager?.InDragDrop = false;
                    completed?.Invoke();
                }
            }
        }

        PlatformDragContinuation IPlatformDragSource.QueryContinueDrag(bool escapePressed, KeyModifiers modifiers, bool leftButton, bool middleButton, bool rightButton)
        {
            int keys = (leftButton ? MK_LBUTTON : 0) | (middleButton ? MK_MBUTTON : 0) | (rightButton ? MK_RBUTTON : 0)
                | ((modifiers & KeyModifiers.Shift) != 0 ? MK_SHIFT : 0)
                | ((modifiers & KeyModifiers.Control) != 0 ? MK_CONTROL : 0)
                | ((modifiers & KeyModifiers.Alt) != 0 ? MK_ALT : 0);
            int result = _source.OleQueryContinueDrag(escapePressed ? 1 : 0, keys);
            return result switch
            {
                DRAGDROP_S_DROP => PlatformDragContinuation.Drop,
                DRAGDROP_S_CANCEL => PlatformDragContinuation.Cancel,
                _ => PlatformDragContinuation.Continue,
            };
        }

        bool IPlatformDragSource.GiveFeedback(PlatformDragEffects effect) => _source.OleGiveFeedback((int)effect) != DRAGDROP_S_USEDEFAULTCURSORS;

        // --- The drag between the application's own windows ------------------------------------------------------------
        // OLE's modal drag loop, for platforms that have no system drag: while it runs, the pointer and key events of the
        // thread's windows go to the drag (as OLE captures the mouse and reads the keyboard), the window under the
        // pointer (PlatformPresentationSource.FromScreenPoint) gets DragEnter/DragOver/DragLeave/Drop through its drop
        // target, and the source gets QueryContinueDrag and GiveFeedback after each event.

        private DispatcherFrame _frame;

        /// <summary>Whether the drag between the application's windows runs (from its start to its drop or cancel).</summary>
        private bool _active;

        /// <summary>Ends a drag started by <see cref="DoDragDropAsync"/> (no frame runs for it), or null.</summary>
        private Action _ended;
        private PlatformPresentationSource _origin;
        private PlatformPresentationSource _over;
        private DragDropEffects _effect;
        private DragDropEffects _result;
        private Point _screen;
        private bool _left;
        private bool _middle;
        private bool _right;
        private KeyModifiers _modifiers;

        /// <summary>Gets whether a drag between the application's own windows runs on this thread.</summary>
        internal static bool InProcessDragActive => s_current is { _active: true };

        private DragDropEffects RunInProcess(PlatformPresentationSource origin)
        {
            _frame = new DispatcherFrame();
            try
            {
                BeginInProcess(origin);
                if (SimulatedInput.IsActive)
                {
                    // A drag of a test or an automation client: the rest of it, not input that nobody sends. A source
                    // that goes on after the release is canceled below, as nothing else would end it.
                    SimulatedInput.SendRest();
                }
                else if (_active && _frame.Continue)
                {
                    Dispatcher.PushFrame(_frame);
                }
            }
            finally
            {
                EndInProcess();
                _frame = null;
            }

            return _result;
        }

        // Starts the drag: as OLE, the drop target under the pointer is entered at once (and a drag without a pressed
        // button drops right away).
        private void BeginInProcess(PlatformPresentationSource origin)
        {
            _origin = origin;
            _left = InputState.IsDown(0x01);
            _right = InputState.IsDown(0x02);
            _middle = InputState.IsDown(0x04);
            _modifiers = CurrentModifiers();
            _screen = CursorScreenPosition(origin);
            _active = true;
            origin.Window?.SetCapture(true);
            Step(_screen, escapePressed: false);
        }

        private void EndInProcess()
        {
            PlatformPresentationSource origin = _origin;
            if (_active)
            {
                // The dispatcher shut down, or an exception left the frame: as a cancel.
                _active = false;
                LeaveTarget();
            }

            // The capture is WPF's again (released unless an element of the window holds it).
            if (origin is { IsDisposed: false, Window: { } window })
            {
                bool captured = Mouse.Captured is DependencyObject element && InputElement.GetContainingVisual(element) is Visual visual
                    && PresentationSource.CriticalFromVisual(visual) == origin;
                window.SetCapture(captured);
            }
        }

        /// <summary>
        /// Takes a pointer event of one of the thread's windows while a drag between them runs; returns false when no
        /// such drag runs (the event goes to WPF's input).
        /// </summary>
        internal static bool InterceptPointer(PlatformPresentationSource window, in PointerEvent e)
        {
            if (s_current is not { _active: true } drag)
            {
                return false;
            }

            drag._modifiers = e.Modifiers;
            Point screen = drag._screen;
            if (window.Window is not null)
            {
                Point origin = window.ScreenOrigin;
                screen = new Point(origin.X + e.X, origin.Y + e.Y);
            }

            switch (e.Kind)
            {
                case PointerEventKind.Move:
                    drag.Step(screen, escapePressed: false);
                    break;
                case PointerEventKind.ButtonDown:
                case PointerEventKind.ButtonUp:
                {
                    // The buttons as OLE reads them (GetKeyState): WPF does not see this press or release.
                    bool down = e.Kind == PointerEventKind.ButtonDown;
                    switch (e.Button)
                    {
                        case PointerButton.Left:
                            drag._left = down;
                            InputState.SetKey(0x01, down);
                            break;
                        case PointerButton.Right:
                            drag._right = down;
                            InputState.SetKey(0x02, down);
                            break;
                        case PointerButton.Middle:
                            drag._middle = down;
                            InputState.SetKey(0x04, down);
                            break;
                    }

                    drag.Step(screen, escapePressed: false);
                    break;
                }
            }

            return true;
        }

        /// <summary>
        /// Takes a key event of one of the thread's windows while a drag between them runs (Escape cancels it, the
        /// modifiers change its effect); returns false when no such drag runs.
        /// </summary>
        internal static bool InterceptKey(in KeyEvent e)
        {
            if (s_current is not { _active: true } drag)
            {
                return false;
            }

            InputState.SetKey(e.VirtualKey, e.IsDown);
            drag._modifiers = e.Modifiers;
            KeyModifiers changed = e.VirtualKey switch
            {
                0x10 or 0xA0 or 0xA1 => KeyModifiers.Shift,
                0x11 or 0xA2 or 0xA3 => KeyModifiers.Control,
                0x12 or 0xA4 or 0xA5 => KeyModifiers.Alt,
                _ => KeyModifiers.None,
            };
            if (changed != KeyModifiers.None)
            {
                // The event's modifiers may be those before the key.
                drag._modifiers = e.IsDown ? drag._modifiers | changed : drag._modifiers & ~changed;
            }

            bool escape = e.IsDown && e.VirtualKey == 0x1B;
            if (escape || (!e.IsRepeat && changed != KeyModifiers.None))
            {
                drag.Step(drag._screen, escape);
            }

            return true;
        }

        // QueryContinueDrag, then the drop, the cancel or the drag over the window under the pointer.
        private void Step(Point screen, bool escapePressed)
        {
            if (!_active)
            {
                return;
            }

            if (_origin.IsDisposed)
            {
                LeaveTarget();
                Finish(DragDropEffects.None);
                return;
            }

            PlatformDragContinuation next = ((IPlatformDragSource)this).QueryContinueDrag(escapePressed, _modifiers, _left, _middle, _right);
            switch (next)
            {
                case PlatformDragContinuation.Cancel:
                    LeaveTarget();
                    Finish(DragDropEffects.None);
                    return;

                case PlatformDragContinuation.Drop:
                {
                    if (screen != _screen || _over is null)
                    {
                        Over(screen, feedback: false);
                    }

                    // As OLE: a target that refused the last DragOver gets DragLeave instead of Drop.
                    DragDropEffects result = DragDropEffects.None;
                    if (_over is { } target && _effect != DragDropEffects.None && !target.IsDisposed)
                    {
                        _over = null;
                        result = Send(target, FileDropEventKind.Drop, screen) & AllowedEffects;
                    }
                    else
                    {
                        LeaveTarget();
                    }

                    Finish(result);
                    return;
                }

                default:
                    Over(screen, feedback: true);
                    return;
            }
        }

        private void Over(Point screen, bool feedback)
        {
            _screen = screen;
            PlatformPresentationSource target = PlatformPresentationSource.FromScreenPoint(screen);
            if (target is { IsDisposed: true })
            {
                target = null;
            }

            FileDropEventKind kind = FileDropEventKind.Over;
            if (!ReferenceEquals(target, _over))
            {
                LeaveTarget();
                _over = target;
                kind = FileDropEventKind.Enter;
            }

            _effect = target is not null ? Send(target, kind, screen) & AllowedEffects : DragDropEffects.None;
            if (feedback && !((IPlatformDragSource)this).GiveFeedback((PlatformDragEffects)(int)_effect))
            {
                // The default cursors (OLE's): no-drop where the drop is refused.
                _origin.Window?.SetCursor(_effect == DragDropEffects.None ? PlatformCursor.No : PlatformCursor.Arrow);
            }
        }

        private void LeaveTarget()
        {
            if (_over is { } last)
            {
                _over = null;
                _effect = DragDropEffects.None;
                if (!last.IsDisposed)
                {
                    Send(last, FileDropEventKind.Leave, _screen);
                }
            }
        }

        private DragDropEffects Send(PlatformPresentationSource target, FileDropEventKind kind, Point screen)
        {
            Point origin = target.ScreenOrigin;
            var e = new FileDropEvent(kind, screen.X - origin.X, screen.Y - origin.Y, Array.Empty<string>(), _modifiers, AllowedEffects: (PlatformDragEffects)((int)AllowedEffects & 7));
            return (DragDropEffects)(int)((IPlatformWindowClient)target).OnDragDrop(e);
        }

        private void Finish(DragDropEffects result)
        {
            _result = result;
            _active = false;
            if (_frame is { } frame)
            {
                frame.Continue = false;
            }

            // DoDragDropAsync: nothing waits in a frame; the drag ends here.
            if (_ended is { } ended)
            {
                _ended = null;
                ended();
            }
        }

        private static KeyModifiers CurrentModifiers()
        {
            KeyModifiers modifiers = KeyModifiers.None;
            if (InputState.IsDown(0x10))
            {
                modifiers |= KeyModifiers.Shift;
            }

            if (InputState.IsDown(0x11))
            {
                modifiers |= KeyModifiers.Control;
            }

            if (InputState.IsDown(0x12))
            {
                modifiers |= KeyModifiers.Alt;
            }

            return modifiers;
        }

        // Where the pointer is (device pixels on the screen): the last pointer event's window and client position.
        private static Point CursorScreenPosition(PlatformPresentationSource fallback)
        {
            (int x, int y) = InputState.CursorPosition;
            PlatformPresentationSource under = PlatformPresentationSource.FromHandle(InputState.WindowUnderPointer) ?? fallback;
            Point origin = under.ScreenOrigin;
            return new Point(origin.X + x, origin.Y + y);
        }
    }
}
