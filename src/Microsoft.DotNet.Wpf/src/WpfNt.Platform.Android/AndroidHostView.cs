// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using Android.Content;
using Android.Runtime;
using Android.Views;
using Android.Views.Accessibility;
using Android.Views.InputMethods;
using WpfNt.Platform.Windowing;
using KeyEvent = Android.Views.KeyEvent;

namespace WpfNt.Platform.Android;

/// <summary>
/// The activity's view: a SurfaceView whose surface shows the WPF NT windows (composited with ANativeWindow on the
/// platform's compositor thread), the source of touch, key and soft-keyboard input (main thread, queued to WPF's UI
/// thread), of the window insets (system bars, display cutout, soft keyboard), and the host of the accessibility tree.
/// </summary>
public sealed class AndroidHostView : SurfaceView, ISurfaceHolderCallback
{
    private const int WindowFormatRgba8888 = 1;

    private readonly object _surfaceLock = new();
    private AndroidPlatform? _platform;
    private IntPtr _nativeWindow;
    private volatile bool _textInput;
    private volatile bool _password;
    private int _barsLuminance = -1;
    private int _navigationBarBottom;
    private AccessibilityBridge? _accessibility;

    /// <summary>Initializes a new instance of the <see cref="AndroidHostView"/> class.</summary>
    public AndroidHostView(Context context)
        : base(context)
    {
        Holder!.AddCallback(this);
        Focusable = true;
        FocusableInTouchMode = true;
        if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.O)
        {
            // Android 8+ draws a translucent highlight over a focused view without a focus state of its own.
            DefaultFocusHighlightEnabled = false;
        }
    }

    /// <summary>Raised on the main thread when the view got its size, and on every size change.</summary>
    public event System.Action? SizeChanged;

    internal void Attach(AndroidPlatform platform)
    {
        _platform = platform;
        _accessibility ??= new AccessibilityBridge(this, platform);
        RequestApplyInsets();
    }

    internal AccessibilityBridge? Accessibility => _accessibility;

    /// <summary>Gets whether the soft keyboard is wanted (a text box has the keyboard focus).</summary>
    public bool TextInputActive => _textInput;

    /// <summary>Shows (an editable text box has the keyboard focus) or hides the soft keyboard (any thread).</summary>
    public void SetTextInput(bool active, bool password = false)
    {
        if (_textInput == active && _password == password)
        {
            return;
        }

        _textInput = active;
        _password = password;
        void Apply()
        {
            var imm = (InputMethodManager?)Context!.GetSystemService(Context.InputMethodService);
            if (imm is null)
            {
                return;
            }

            Trace($"soft keyboard {(_textInput ? "shown" : "hidden")}{(_password ? " (password)" : string.Empty)}: input restarted");
            if (_textInput)
            {
                RequestFocus();
                imm.RestartInput(this);
                imm.ShowSoftInput(this, ShowFlags.Implicit);
            }
            else
            {
                imm.HideSoftInputFromWindow(WindowToken, HideSoftInputFlags.None);
                imm.RestartInput(this);
            }
        }

        if (_platform is { } platform)
        {
            platform.RunOnMainThread(Apply);
        }
    }

    /// <summary>Restarts the input method's connection (the caret moved under it; any thread).</summary>
    internal void RestartInput() => _platform?.RunOnMainThread(() =>
    {
        Trace("input restarted");
        var imm = (InputMethodManager?)Context!.GetSystemService(Context.InputMethodService);
        imm?.RestartInput(this);
    });

    /// <summary>Draws the visible windows, bottom to top, into the surface; owned windows (dialogs) dim what is below (compositor thread).</summary>
    internal unsafe void Compose()
    {
        AndroidPlatform? platform = _platform;
        if (platform is null || !platform.IsVisible)
        {
            return;
        }

        int luminance = -1;
        lock (_surfaceLock)
        {
            if (_nativeWindow == IntPtr.Zero)
            {
                return;
            }

            NativeWindowBuffer buffer;
            if (ANativeWindow_lock(_nativeWindow, &buffer, IntPtr.Zero) != 0)
            {
                return;
            }

            try
            {
                byte* bits = (byte*)buffer.Bits;
                int strideBytes = buffer.Stride * 4;
                for (int y = 0; y < buffer.Height; y++)
                {
                    new Span<uint>(bits + (y * strideBytes), buffer.Width).Fill(0xFF000000u);
                }

                bool extended = false;
                foreach (AndroidWindow window in platform.VisibleWindows)
                {
                    if (window.IsOwned)
                    {
                        Dim(bits, buffer.Width, buffer.Height, strideBytes);
                    }

                    window.Draw(bits, buffer.Width, buffer.Height, strideBytes);
                    if (window.IsFullScreen && !extended)
                    {
                        // The main window's edges continue under the status and navigation bars.
                        extended = true;
                        (int top, int bottom) = window.ExtendEdges(bits, buffer.Width, buffer.Height, strideBytes);
                        luminance = top < 0 ? -1 : (top > 150 ? 1 : 0) | (bottom > 150 ? 2 : 0);
                    }
                }
            }
            finally
            {
                ANativeWindow_unlockAndPost(_nativeWindow);
            }
        }

        if (luminance >= 0 && System.Threading.Interlocked.Exchange(ref _barsLuminance, luminance) != luminance)
        {
            platform.RunOnMainThread(() => UpdateSystemBarIcons(luminance));
        }

        _accessibility?.OnFrame();
    }

    // Dark icons on light bars, light icons on dark ones.
    private void UpdateSystemBarIcons(int luminance)
    {
        if (global::Android.OS.Build.VERSION.SdkInt < global::Android.OS.BuildVersionCodes.M || Context is not global::Android.App.Activity { Window: { } window })
        {
            return;
        }

#pragma warning disable CS0618, CA1422 // System UI visibility flags: the API for Android 6 to 10.
        var flags = (SystemUiFlags)(int)window.DecorView.SystemUiVisibility;
        // Device.StatusBar's color or icons, when the application set them, win over the window's edge.
        bool darkIcons = _platform?.StatusBarIconsDark((luminance & 1) != 0) ?? (luminance & 1) != 0;
        flags = darkIcons ? flags | SystemUiFlags.LightStatusBar : flags & ~SystemUiFlags.LightStatusBar;
        if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.O)
        {
            flags = (luminance & 2) != 0 ? flags | SystemUiFlags.LightNavigationBar : flags & ~SystemUiFlags.LightNavigationBar;
        }

        window.DecorView.SystemUiVisibility = (StatusBarVisibility)(int)flags;
#pragma warning restore CS0618, CA1422
    }

    // A modal backdrop: 45 % black over what is drawn so far.
    private static unsafe void Dim(byte* bits, int width, int height, int strideBytes)
    {
        for (int y = 0; y < height; y++)
        {
            uint* row = (uint*)(bits + (y * strideBytes));
            for (int x = 0; x < width; x++)
            {
                uint v = row[x];
                uint r = ((v & 0xFF) * 141) >> 8;
                uint g = (((v >> 8) & 0xFF) * 141) >> 8;
                uint b = (((v >> 16) & 0xFF) * 141) >> 8;
                row[x] = 0xFF000000u | (b << 16) | (g << 8) | r;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        _platform?.OnViewSizeChanged(w, h);
        SizeChanged?.Invoke();
    }

    /// <inheritdoc/>
    public override WindowInsets? OnApplyWindowInsets(WindowInsets? insets)
    {
        if (insets is not null && _platform is { } platform)
        {
            PixelInsets safe;
            PixelInsets keyboard;
            if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.R)
            {
                global::Android.Graphics.Insets bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                global::Android.Graphics.Insets ime = insets.GetInsets(WindowInsets.Type.Ime());
                safe = new PixelInsets(bars.Left, bars.Top, bars.Right, bars.Bottom);
                keyboard = new PixelInsets(0, 0, 0, Math.Max(0, ime.Bottom - bars.Bottom));
            }
            else
            {
#pragma warning disable CS0618, CA1422 // The inset API of Android 5 to 10.
                // The system window insets include the soft keyboard (adjustResize). A bottom inset larger than a
                // navigation bar is the keyboard over it; the navigation bar is the stable inset, else the bottom inset
                // last seen without the keyboard.
                int systemBottom = insets.SystemWindowInsetBottom;
                bool keyboardShown = Height > 0 && systemBottom > Math.Max(insets.StableInsetBottom, Height * 0.15);
                if (!keyboardShown)
                {
                    _navigationBarBottom = systemBottom;
                }

                int bottom = keyboardShown ? Math.Max(insets.StableInsetBottom, _navigationBarBottom) : systemBottom;
                safe = new PixelInsets(insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop, insets.SystemWindowInsetRight, bottom);
                keyboard = new PixelInsets(0, 0, 0, Math.Max(0, systemBottom - bottom));
#pragma warning restore CS0618, CA1422
                if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.P && insets.DisplayCutout is { } cutout)
                {
                    safe = new PixelInsets(
                        Math.Max(safe.Left, cutout.SafeInsetLeft),
                        Math.Max(safe.Top, cutout.SafeInsetTop),
                        Math.Max(safe.Right, cutout.SafeInsetRight),
                        Math.Max(safe.Bottom, cutout.SafeInsetBottom));
                }
            }

            platform.OnInsetsChanged(safe, keyboard);
        }

        return base.OnApplyWindowInsets(insets);
    }

    void ISurfaceHolderCallback.SurfaceCreated(ISurfaceHolder holder) => AttachSurface(holder);

    void ISurfaceHolderCallback.SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        AttachSurface(holder);
        lock (_surfaceLock)
        {
            if (_nativeWindow != IntPtr.Zero)
            {
                ANativeWindow_setBuffersGeometry(_nativeWindow, width, height, WindowFormatRgba8888);
            }
        }

        _platform?.RequestCompose();
    }

    void ISurfaceHolderCallback.SurfaceDestroyed(ISurfaceHolder holder)
    {
        // Waits for a frame being copied on the compositor thread: the surface must not be used once this returns.
        lock (_surfaceLock)
        {
            if (_nativeWindow != IntPtr.Zero)
            {
                ANativeWindow_release(_nativeWindow);
                _nativeWindow = IntPtr.Zero;
            }
        }
    }

    private void AttachSurface(ISurfaceHolder holder)
    {
        lock (_surfaceLock)
        {
            if (_nativeWindow != IntPtr.Zero || holder.Surface is not { } surface)
            {
                return;
            }

            _nativeWindow = ANativeWindow_fromSurface(JNIEnv.Handle, surface.Handle);
            if (_nativeWindow != IntPtr.Zero)
            {
                ANativeWindow_setBuffersGeometry(_nativeWindow, 0, 0, WindowFormatRgba8888);
            }
        }
    }

    // Input is queued (AndroidPlatform.PostInput) to WPF's UI thread: Android's input dispatcher sees every event
    // handled at once, so slow WPF work (a layout pass in an emulator) neither makes the app "not responding" nor gets
    // events dropped as stale.

    /// <inheritdoc/>
    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _platform is not { } platform)
        {
            return false;
        }

        // A pen (stylus or eraser): WPF's stylus input.
        if (PenInput.IsPen(e))
        {
            platform.Pen.OnMotion(e);
            return true;
        }

        MotionEventActions action = e.ActionMasked;
        int count = e.PointerCount;
        var pointers = new TouchPointer[count];
        for (int i = 0; i < count; i++)
        {
            pointers[i] = new TouchPointer(e.GetPointerId(i), e.GetX(i), e.GetY(i));
        }

        int actionId = e.GetPointerId(e.ActionIndex);
        long time = e.EventTime;
        platform.PostInput(() => platform.Touch.OnTouch(action, actionId, pointers, time));
        return true;
    }

    /// <inheritdoc/>
    protected override bool DispatchHoverEvent(MotionEvent? e)
    {
        // A hovering pen (in range above the screen).
        if (e is not null && _platform is { } platform && PenInput.IsPen(e))
        {
            platform.Pen.OnMotion(e);
            return true;
        }

        // Explore by touch (TalkBack): the node under the finger gets the accessibility focus.
        if (e is not null && _accessibility is { } accessibility && accessibility.OnHover(e))
        {
            return true;
        }

        return base.DispatchHoverEvent(e);
    }

    /// <inheritdoc/>
    public override AccessibilityNodeProvider? AccessibilityNodeProvider => _accessibility?.Provider ?? base.AccessibilityNodeProvider;

    /// <inheritdoc/>
    public override bool OnKeyDown([GeneratedEnum] Keycode keyCode, KeyEvent? e) => OnKey(keyCode, e, down: true) || base.OnKeyDown(keyCode, e);

    /// <inheritdoc/>
    public override bool OnKeyUp([GeneratedEnum] Keycode keyCode, KeyEvent? e) => OnKey(keyCode, e, down: false) || base.OnKeyUp(keyCode, e);

    /// <inheritdoc/>
    public override bool OnKeyMultiple([GeneratedEnum] Keycode keyCode, int repeatCount, KeyEvent? e)
    {
        // Text the input method sends as a whole (KeyEvent.ACTION_MULTIPLE with characters).
        if (e?.Characters is { Length: > 0 } text && _platform is not null)
        {
            OnCommitText(text);
            return true;
        }

        return base.OnKeyMultiple(keyCode, repeatCount, e);
    }

    private bool OnKey(Keycode keyCode, KeyEvent? e, bool down)
    {
        if (e is null || _platform is not { } platform || keyCode == Keycode.Back)
        {
            return false;
        }

        int vk = AndroidKeys.ToVirtualKey(keyCode);
        KeyModifiers modifiers = AndroidKeys.Modifiers(e.MetaState);
        int unicode = down && (modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0 ? e.GetUnicodeChar(e.MetaState) : 0;
        bool text = unicode >= 0x20 && unicode != 0x7F;
        if (vk == 0 && !text)
        {
            return false;
        }

        if (global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug))
        {
            global::Android.Util.Log.Debug("WpfNt", $"key {(down ? "down" : "up")} {keyCode} vk 0x{vk:X2} text {(text ? char.ConvertFromUtf32(unicode) : "-")} source {e.Source} flags {e.Flags}");
        }

        int scanCode = e.ScanCode;
        bool repeat = e.RepeatCount > 0;
        int time = Environment.TickCount;
        platform.PostInput(() =>
        {
            platform.Ime.EndComposition();
            if (platform.ActiveWindow is not { } window)
            {
                return;
            }

            if (vk != 0)
            {
                window.Client.OnKey(new Windowing.KeyEvent(down, vk, scanCode, repeat, modifiers, time));
            }

            if (text)
            {
                window.Client.OnTextInput(char.ConvertFromUtf32(unicode));
            }
        });
        return true;
    }

    /// <inheritdoc/>
    public override bool OnCheckIsTextEditor() => _textInput;

    /// <summary>Gets whether the soft keyboard is for a password box.</summary>
    internal bool TextInputPassword => _password;

    private static readonly bool s_trace = global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug);

    private static void Trace(string message)
    {
        if (s_trace)
        {
            global::Android.Util.Log.Debug("WpfNt", message);
        }
    }

    // The editor as the input method sees it (main thread): the copy of the focused text box's text and selection that
    // the input connection reads and edits ahead of WPF (spans mark the composing text), the last state WPF sent, the
    // number of edits sent to WPF, and the input method's batch edits and extracted-text monitor.
    private readonly global::Android.Text.SpannableStringBuilder _editable = new();
    private EditorState _editorState;
    private int _sentSeq;
    private int _connectionId;
    private TextInputConnection? _connection;
    private int _batchDepth;
    private bool _selectionPending;
    private int _extractToken = -1;

    /// <inheritdoc/>
    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        // The text box's text is shown to the input method (a full editor) unless it is a password or another editor.
        bool exposed = _editorState.Exposed && !_password;
        if (exposed)
        {
            ResetEditable(_editorState);
        }
        else
        {
            _editable.Clear();
        }

        int selStart = exposed ? global::Android.Text.Selection.GetSelectionStart(_editable) : -1;
        int selEnd = exposed ? global::Android.Text.Selection.GetSelectionEnd(_editable) : -1;
        if (outAttrs is not null)
        {
            // Text with suggestions: input methods compose words, shown in place (AndroidIme). Passwords: no suggestions.
            outAttrs.InputType = _password
                ? global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationPassword
                : global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextFlagAutoCorrect;
            outAttrs.ImeOptions = ImeFlags.NoExtractUi | ImeFlags.NoFullscreen | (ImeFlags)ImeAction.Done;
            outAttrs.InitialSelStart = selStart;
            outAttrs.InitialSelEnd = selEnd;
            if (exposed && global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.R)
            {
                outAttrs.SetInitialSurroundingText(_editable.ToString());
            }
        }

        _batchDepth = 0;
        _selectionPending = false;
        _extractToken = -1;
        _platform?.PostInput(() => _platform.Ime.EndComposition());
        _connection = new TextInputConnection(this, exposed, ++_connectionId);
        Trace($"input connection {_connectionId}: created, {(exposed ? $"text of {_editable.Length()} chars, selection {selStart}-{selEnd}" : "no text")}");
        return _connection;
    }

    /// <summary>
    /// WPF's editor changed (main thread): its text and selection, after the edits numbered up to
    /// <see cref="EditorState.Seq"/>. When WPF has applied every edit the input method made and still differs from the
    /// connection's copy (keys, taps, code changed the text or moved the caret), the copy follows WPF and the input
    /// method is told where the selection is.
    /// </summary>
    internal void OnEditorState(EditorState state)
    {
        _editorState = state;
        if (_connection is not { Exposed: true } || !state.Exposed || state.Seq != _sentSeq)
        {
            return;
        }

        string text = _editable.ToString();
        int selStart = global::Android.Text.Selection.GetSelectionStart(_editable);
        int selEnd = global::Android.Text.Selection.GetSelectionEnd(_editable);
        int compStart = BaseInputConnection.GetComposingSpanStart(_editable);
        bool composing = compStart >= 0 && BaseInputConnection.GetComposingSpanEnd(_editable) > compStart;

        // The copy keeps its composing region while WPF composes (or remembers the region); a region WPF did not take
        // (a stale one) is dropped, so the input method learns that nothing is composed.
        if (text == state.Text && (composing ? state.Composing : selStart == state.SelectionStart && selEnd == state.SelectionEnd))
        {
            return;
        }

        Trace($"input connection {_connectionId}: WPF changed the editor ({(text == state.Text ? "selection" : "text")}), selection {state.SelectionStart}-{state.SelectionEnd}");
        ResetEditable(state);
        ReportSelection();
    }

    private void ResetEditable(EditorState state)
    {
        if (_editable.ToString() != state.Text)
        {
            _editable.Replace(0, _editable.Length(), state.Text);
        }

        BaseInputConnection.RemoveComposingSpans(_editable);
        int length = _editable.Length();
        global::Android.Text.Selection.SetSelection(_editable, Math.Clamp(state.SelectionStart, 0, length), Math.Clamp(state.SelectionEnd, 0, length));
    }

    // Tells the input method the copy's selection and composing region (after its edits, once its batch ends).
    private void ReportSelection()
    {
        if (_batchDepth > 0)
        {
            _selectionPending = true;
            return;
        }

        _selectionPending = false;
        var imm = (InputMethodManager?)Context!.GetSystemService(Context.InputMethodService);
        if (imm is null)
        {
            return;
        }

        int selStart = global::Android.Text.Selection.GetSelectionStart(_editable);
        int selEnd = global::Android.Text.Selection.GetSelectionEnd(_editable);
        int compStart = BaseInputConnection.GetComposingSpanStart(_editable);
        int compEnd = BaseInputConnection.GetComposingSpanEnd(_editable);
        imm.UpdateSelection(this, selStart, selEnd, compStart, compEnd);
        if (_extractToken >= 0)
        {
            imm.UpdateExtractedText(this, _extractToken, Extract());
        }
    }

    private ExtractedText Extract() => new()
    {
        Text = new Java.Lang.String(_editable.ToString()),
        StartOffset = 0,
        PartialStartOffset = -1,
        PartialEndOffset = -1,
        SelectionStart = global::Android.Text.Selection.GetSelectionStart(_editable),
        SelectionEnd = global::Android.Text.Selection.GetSelectionEnd(_editable),
    };

    // Sends an edit of the input method to WPF's UI thread, numbered so that WPF's answer tells when it was applied.
    private void Send(Action<AndroidIme> edit)
    {
        if (_platform is not { } platform)
        {
            return;
        }

        int seq = ++_sentSeq;
        platform.PostInput(() =>
        {
            edit(platform.Ime);
            platform.Ime.Applied(seq);
        });
    }

    internal void OnCommitText(string text) => Send(ime => ime.Commit(text));

    private void OnComposingText(string text, int caret) => Send(ime => ime.Compose(text, caret));

    private void OnFinishComposing() => Send(ime => ime.EndComposition());

    internal void OnDeleteText(int before, int after) => Send(ime => ime.DeleteSurrounding(before, after));

    private void OnComposingRegion(int start, int end, string word) => Send(ime => ime.ComposeRegion(start, end, word));

    private void OnSelect(int start, int end) => Send(ime => ime.Select(start, end));

    internal void OnEditorAction()
    {
        if (_platform is not { } platform)
        {
            return;
        }

        platform.PostInput(() =>
        {
            platform.Ime.EndComposition();
            if (platform.ActiveWindow is { } window)
            {
                AndroidPlatform.SendKey(window, 0x0D);
            }
        });
    }

    /// <summary>
    /// The input method's connection (main thread). For a text box whose text is shown (a full editor), it edits the
    /// view's copy of the text (the base class's editing, so the input method reads back what it wrote) and sends each
    /// edit to WPF: composing text is shown in place and replaced as the input method updates it, committed text is WPF
    /// text input, deletions and selections act on the text box. Otherwise (no text shown) the input method sees an
    /// empty editor, and committed text and deletions are typed text and Backspace/Delete.
    /// </summary>
    private sealed class TextInputConnection : BaseInputConnection
    {
        private readonly AndroidHostView _view;
        private readonly int _id;

        internal TextInputConnection(AndroidHostView view, bool exposed, int id)
            : base(view, exposed)
        {
            _view = view;
            Exposed = exposed;
            _id = id;
        }

        /// <summary>Gets whether the input method sees the editor's text.</summary>
        internal bool Exposed { get; }

        private bool Current => ReferenceEquals(_view._connection, this);

        public override global::Android.Text.IEditable? Editable => Exposed ? _view._editable : base.Editable;

        public override bool BeginBatchEdit()
        {
            if (Exposed && Current)
            {
                _view._batchDepth++;
                return true;
            }

            return base.BeginBatchEdit();
        }

        public override bool EndBatchEdit()
        {
            if (!Exposed)
            {
                return base.EndBatchEdit();
            }

            if (Current && _view._batchDepth > 0 && --_view._batchDepth == 0 && _view._selectionPending)
            {
                _view.ReportSelection();
            }

            return Current && _view._batchDepth > 0;
        }

        public override bool CommitText(Java.Lang.ICharSequence? text, int newCursorPosition)
        {
            Trace($"input connection {_id}: commit '{text}'{(Current ? string.Empty : " (stale connection)")}");
            if (Exposed)
            {
                base.CommitText(text, newCursorPosition);
            }

            _view.OnCommitText(text?.ToString() ?? string.Empty);
            Edited();
            return true;
        }

        public override bool SetComposingText(Java.Lang.ICharSequence? text, int newCursorPosition)
        {
            Trace($"input connection {_id}: composing '{text}'{(Current ? string.Empty : " (stale connection)")}");
            string composing = text?.ToString() ?? string.Empty;
            if (Exposed)
            {
                base.SetComposingText(text, newCursorPosition);
            }

            // The caret: after the composition (1, the usual), or at its start (0 or less: before it).
            _view.OnComposingText(composing, newCursorPosition > 0 ? -1 : 0);
            Edited();
            return true;
        }

        public override bool FinishComposingText()
        {
            Trace($"input connection {_id}: finish composing");
            if (Exposed)
            {
                base.FinishComposingText();
            }

            _view.OnFinishComposing();
            Edited();
            return true;
        }

        public override bool SetComposingRegion(int start, int end)
        {
            // The editor's text lives in WPF: without it shown, the input method gets no composing region.
            if (!Exposed)
            {
                return false;
            }

            Trace($"input connection {_id}: composing region {start}-{end}");
            base.SetComposingRegion(start, end);
            int s = GetComposingSpanStart(_view._editable), e = GetComposingSpanEnd(_view._editable);
            if (s >= 0 && e > s)
            {
                // The region's text as the input method sees it: WPF composes it only where its text still matches.
                _view.OnComposingRegion(s, e, _view._editable.ToString().Substring(s, e - s));
            }
            else
            {
                _view.OnFinishComposing();
            }

            Edited();
            return true;
        }

        public override bool SetSelection(int start, int end)
        {
            if (!Exposed)
            {
                return false;
            }

            Trace($"input connection {_id}: selection {start}-{end}");
            base.SetSelection(start, end);
            _view.OnSelect(global::Android.Text.Selection.GetSelectionStart(_view._editable), global::Android.Text.Selection.GetSelectionEnd(_view._editable));
            Edited();
            return true;
        }

        public override bool DeleteSurroundingText(int beforeLength, int afterLength)
        {
            Trace($"input connection {_id}: delete {beforeLength} before, {afterLength} after");
            if (Exposed)
            {
                base.DeleteSurroundingText(beforeLength, afterLength);
            }

            _view.OnDeleteText(beforeLength, afterLength);
            Edited();
            return true;
        }

        public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength)
        {
            // In UTF-16 code units of the text around the selection (a code point outside the BMP is two).
            if (!Exposed)
            {
                return DeleteSurroundingText(beforeLength, afterLength);
            }

            string text = _view._editable.ToString();
            int start = global::Android.Text.Selection.GetSelectionStart(_view._editable);
            int end = global::Android.Text.Selection.GetSelectionEnd(_view._editable);
            int before = 0, after = 0;
            for (int i = start; i > 0 && beforeLength > 0; beforeLength--)
            {
                int n = i >= 2 && char.IsSurrogatePair(text[i - 2], text[i - 1]) ? 2 : 1;
                before += n;
                i -= n;
            }

            for (int i = end; i < text.Length && afterLength > 0; afterLength--)
            {
                int n = i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1]) ? 2 : 1;
                after += n;
                i += n;
            }

            return DeleteSurroundingText(before, after);
        }

        public override ExtractedText? GetExtractedText(ExtractedTextRequest? request, GetTextFlags flags)
        {
            if (!Exposed)
            {
                return base.GetExtractedText(request, flags);
            }

            if (((int)flags & 1) != 0 && request is not null)
            {
                // GET_EXTRACTED_TEXT_MONITOR: the input method wants updates.
                _view._extractToken = request.Token;
            }

            return _view.Extract();
        }

        public override bool PerformEditorAction([GeneratedEnum] ImeAction editorAction)
        {
            _view.OnEditorAction();
            return true;
        }

        public override bool PerformContextMenuAction(int id)
        {
            // Cut, copy, paste and select all from the input method's toolbar: WPF's commands (Ctrl+X, C, V, A).
            int vk = id switch
            {
                global::Android.Resource.Id.Cut => 'X',
                global::Android.Resource.Id.Copy => 'C',
                global::Android.Resource.Id.Paste => 'V',
                global::Android.Resource.Id.SelectAll => 'A',
                _ => 0,
            };
            if (vk == 0 || _view._platform is not { } platform)
            {
                return false;
            }

            platform.PostInput(() =>
            {
                if (platform.ActiveWindow is { } window)
                {
                    AndroidPlatform.SendKey(window, vk, KeyModifiers.Control);
                }
            });
            return true;
        }

        // After an edit of the copy: the input method learns the new selection and composing region (as an editor
        // reports its own changes), once its batch of edits ends.
        private void Edited()
        {
            if (Exposed && Current)
            {
                _view.ReportSelection();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct NativeWindowBuffer
    {
        public int Width;
        public int Height;
        public int Stride;
        public int Format;
        public IntPtr Bits;
        public fixed uint Reserved[6];
    }

    [DllImport("libandroid.so")]
    private static extern IntPtr ANativeWindow_fromSurface(IntPtr env, IntPtr surface);

    [DllImport("libandroid.so")]
    private static extern void ANativeWindow_release(IntPtr window);

    [DllImport("libandroid.so")]
    private static extern int ANativeWindow_setBuffersGeometry(IntPtr window, int width, int height, int format);

    [DllImport("libandroid.so")]
    private static extern unsafe int ANativeWindow_lock(IntPtr window, NativeWindowBuffer* outBuffer, IntPtr inOutDirtyBounds);

    [DllImport("libandroid.so")]
    private static extern int ANativeWindow_unlockAndPost(IntPtr window);
}

/// <summary>A finger of a touch event: its pointer id and position in view (device) pixels.</summary>
internal readonly record struct TouchPointer(int Id, float X, float Y);
