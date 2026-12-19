// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CoreGraphics;
using Foundation;
using UIKit;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The root view controller's view: its layer shows the WPF NT windows (composited on the platform's compositor
/// thread into a BGRA image, set as the layer's contents on the main thread), and it is the source of touch, Apple
/// Pencil and hardware keyboard input (main thread, queued to WPF's UI thread), of the safe area and the soft keyboard's
/// frame, and the container of the accessibility elements. A hidden child view (<see cref="IosTextInputView"/>) takes
/// the text input (UIKeyInput/UITextInput) while a WPF text box has the keyboard focus.
/// </summary>
public sealed class IosHostView : UIView
{
    private readonly object _composeLock = new();
    private readonly Dictionary<IntPtr, (int Id, float X, float Y)> _touches = new();
    private readonly ConcurrentBag<IntPtr> _buffers = new();
    private IosPlatform? _platform;
    private IosTextInputView? _textInput;
    private AccessibilityBridge? _accessibility;
    private int _bufferBytes;
    private int _nextTouchId;
    private int _topLuminance = -1;
    private int _framesComposed;
    private int _framesPresented;
    private NSObject? _keyboardShow;
    private NSObject? _keyboardHide;
    private CGRect _keyboardFrame = CGRect.Empty;

    /// <summary>Initializes a new instance of the <see cref="IosHostView"/> class.</summary>
    public IosHostView(CGRect frame)
        : base(frame)
    {
        MultipleTouchEnabled = true;
        BackgroundColor = UIColor.Black;
        IsAccessibilityElement = false;
        Layer.ContentsGravity = CoreAnimation.CALayer.GravityTopLeft;
        Layer.MagnificationFilter = CoreAnimation.CALayer.FilterNearest;
    }

    /// <summary>Raised on the main thread when the view got its size, and on every size change.</summary>
    public event Action? SizeChanged;

    /// <summary>Raised on the main thread when the luminance (0..255) of the top edge of the main window changed: the status bar's style follows it.</summary>
    public event Action<int>? TopLuminanceChanged;

    /// <summary>Gets the luminance (0..255) of the top edge of the main window, or -1 before the first frame.</summary>
    public int TopLuminance => _topLuminance;

    /// <summary>Gets the number of frames composed (compositor thread) and set as the layer's contents (main thread).</summary>
    internal (int Composed, int Presented) FrameCounts => (_framesComposed, _framesPresented);

    internal void Attach(IosPlatform platform)
    {
        _platform = platform;
        _textInput = new IosTextInputView(this, platform) { Frame = new CGRect(0, 0, 1, 1), Alpha = 0.02f };
        AddSubview(_textInput);
        _accessibility = new AccessibilityBridge(this, platform);
        _keyboardShow = UIKeyboard.Notifications.ObserveWillChangeFrame((s, e) => OnKeyboardFrame(e.FrameEnd));
        _keyboardHide = UIKeyboard.Notifications.ObserveWillHide((s, e) => OnKeyboardFrame(CGRect.Empty));
    }

    internal AccessibilityBridge? Accessibility => _accessibility;

    internal IosTextInputView? TextInput => _textInput;

    // The view is the first responder when no text box has the focus: it receives the hardware keyboard's keys.

    /// <inheritdoc/>
    public override bool CanBecomeFirstResponder => true;

    /// <summary>Gets whether the soft keyboard is wanted (a text box has the keyboard focus).</summary>
    public bool TextInputActive => _textInput?.Active == true;

    /// <summary>Shows (an editable text box has the keyboard focus) or hides the soft keyboard (any thread).</summary>
    public void SetTextInput(bool active, bool password = false) => _platform?.RunOnMainThread(() => _textInput?.SetActive(active, password));

    /// <summary>The input method starts over (the caret moved under it; any thread).</summary>
    internal void RestartInput() => _platform?.RunOnMainThread(() => _textInput?.Restart());

    /// <summary>Tells the input method where the text is entered (device pixels of the screen; any thread).</summary>
    internal void SetTextInputArea(PixelRect area) => _platform?.RunOnMainThread(() => _textInput?.SetCaret(area));

    /// <inheritdoc/>
    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        ReportSize();
        if (Window is not null && !IsFirstResponder && _textInput?.IsFirstResponder != true)
        {
            BecomeFirstResponder();
        }
    }

    private CGSize _reportedSize;

    private void ReportSize()
    {
        CGSize size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0 || size == _reportedSize)
        {
            return;
        }

        _reportedSize = size;
        double scale = Scale;
        _platform?.OnViewSizeChanged((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale), scale);
        ReportInsets();
        SizeChanged?.Invoke();
    }

    private double Scale => Window?.Screen.Scale is { } s && s > 0 ? (double)s : Math.Max(1.0, (double)UIScreen.MainScreen.Scale);

    /// <inheritdoc/>
    public override void SafeAreaInsetsDidChange()
    {
        base.SafeAreaInsetsDidChange();
        ReportInsets();
    }

    /// <inheritdoc/>
    public override void TraitCollectionDidChange(UITraitCollection? previousTraitCollection)
    {
        base.TraitCollectionDidChange(previousTraitCollection);
        _platform?.OnAppearanceChanged(TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark);
    }

    // The soft keyboard's frame (screen coordinates; empty when hidden): the part over the view, below the safe area.
    private void OnKeyboardFrame(CGRect frame)
    {
        _keyboardFrame = frame;
        ReportInsets();
    }

    private void ReportInsets()
    {
        if (_platform is not { } platform)
        {
            return;
        }

        double scale = Scale;
        UIEdgeInsets safe = SafeAreaInsets;
        var safeArea = new PixelInsets(Px(safe.Left), Px(safe.Top), Px(safe.Right), Px(safe.Bottom));
        int keyboard = 0;
        if (!_keyboardFrame.IsEmpty && Window is { } window)
        {
            CGRect local = ConvertRectFromCoordinateSpace(_keyboardFrame, window.Screen.CoordinateSpace);
            double overlap = Bounds.Bottom - Math.Max((double)local.Top, (double)Bounds.Top);
            if (local.Bottom >= Bounds.Bottom - 1 && overlap > 0)
            {
                keyboard = Math.Max(0, Px(overlap) - safeArea.Bottom);
            }
        }

        platform.OnInsetsChanged(safeArea, new PixelInsets(0, 0, 0, keyboard));

        int Px(double points) => (int)Math.Round(points * scale);
    }

    /// <summary>
    /// Draws the visible windows, bottom to top, into an image; owned windows (dialogs) dim what is below; the main
    /// window's edges continue under the status bar and the home indicator (compositor thread). The image becomes the
    /// layer's contents on the main thread.
    /// </summary>
    internal unsafe void Compose()
    {
        IosPlatform? platform = _platform;
        if (platform is null || !platform.IsVisible)
        {
            return;
        }

        IReadOnlyList<IosWindow> windows = platform.VisibleWindows;
        if (windows.Count == 0)
        {
            return;
        }

        PixelSize size = platform.ScreenSize;
        int width = size.Width;
        int height = size.Height;
        int stride = width * 4;
        int bytes = stride * height;
        IntPtr buffer = RentBuffer(bytes);
        int luminance = -1;
        lock (_composeLock)
        {
            byte* bits = (byte*)buffer;
            new Span<uint>(bits, width * height).Fill(0xFF000000u);
            bool extended = false;
            foreach (IosWindow window in windows)
            {
                if (window.IsOwned)
                {
                    Dim(bits, width, height, stride);
                }

                window.Draw(bits, width, height, stride);
                if (window.IsFullScreen && !extended)
                {
                    extended = true;
                    (int top, _) = window.ExtendEdges(bits, width, height, stride);
                    luminance = top;
                }
            }
        }

        // The buffer goes back to the pool when Core Animation releases the image.
        var provider = new CGDataProvider(buffer, bytes, released => ReturnBuffer(released, bytes));
        CGImage? image;
        using (CGColorSpace space = CGColorSpace.CreateDeviceRGB())
        {
            image = new CGImage(width, height, 8, 32, stride, space, CGBitmapFlags.PremultipliedFirst | CGBitmapFlags.ByteOrder32Little, provider, null, false, CGColorRenderingIntent.Default);
        }

        provider.Dispose();
        System.Threading.Interlocked.Increment(ref _framesComposed);
        double scale = platform.Density;
        CoreFoundation.DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            Layer.ContentsScale = new System.Runtime.InteropServices.NFloat(scale);
            Layer.Contents = image;
            image.Dispose();
            _framesPresented++;
            if (luminance >= 0 && Math.Abs(luminance - _topLuminance) > 20 && (luminance > 150) != (_topLuminance > 150))
            {
                _topLuminance = luminance;
                TopLuminanceChanged?.Invoke(luminance);
            }
            else if (_topLuminance < 0 && luminance >= 0)
            {
                _topLuminance = luminance;
                TopLuminanceChanged?.Invoke(luminance);
            }
        });

        _accessibility?.OnFrame();
    }

    private unsafe IntPtr RentBuffer(int bytes)
    {
        if (bytes != _bufferBytes)
        {
            // The screen changed size: buffers of the old size are freed as they come back.
            _bufferBytes = bytes;
            while (_buffers.TryTake(out IntPtr old))
            {
                NativeMemory.Free((void*)old);
            }
        }

        return _buffers.TryTake(out IntPtr buffer) ? buffer : (IntPtr)NativeMemory.Alloc((nuint)bytes);
    }

    private unsafe void ReturnBuffer(IntPtr buffer, int bytes)
    {
        if (bytes == _bufferBytes && _buffers.Count < 3)
        {
            _buffers.Add(buffer);
        }
        else
        {
            NativeMemory.Free((void*)buffer);
        }
    }

    // A modal backdrop: 45 % black over what is drawn so far (the same for every channel order).
    private static unsafe void Dim(byte* bits, int width, int height, int strideBytes)
    {
        for (int y = 0; y < height; y++)
        {
            uint* row = (uint*)(bits + (y * strideBytes));
            for (int x = 0; x < width; x++)
            {
                uint v = row[x];
                uint c0 = ((v & 0xFF) * 141) >> 8;
                uint c1 = (((v >> 8) & 0xFF) * 141) >> 8;
                uint c2 = (((v >> 16) & 0xFF) * 141) >> 8;
                row[x] = 0xFF000000u | (c2 << 16) | (c1 << 8) | c0;
            }
        }
    }

    // Touch: every UITouch is a finger with an id of its own; the Apple Pencil is pen input. Input is queued to WPF's
    // UI thread (IosPlatform.PostInput), so slow WPF work never blocks UIKit.

    /// <inheritdoc/>
    public override void TouchesBegan(NSSet touches, UIEvent? evt)
    {
        // Another application can copy while this one stays in the foreground (split view, the test runner,
        // Universal Clipboard), and iOS does not notify it: a paste always follows a touch or a key, so the change
        // count is checked there.
        _platform?.ClipboardCheck();
        OnTouches(touches, TouchPhase.Began);
    }

    /// <inheritdoc/>
    public override void TouchesMoved(NSSet touches, UIEvent? evt) => OnTouches(touches, TouchPhase.Moved, evt);

    /// <inheritdoc/>
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => OnTouches(touches, TouchPhase.Ended);

    /// <inheritdoc/>
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => OnTouches(touches, TouchPhase.Cancelled);

    private enum TouchPhase
    {
        Began,
        Moved,
        Ended,
        Cancelled,
    }

    private void OnTouches(NSSet touches, TouchPhase phase, UIEvent? evt = null)
    {
        if (_platform is not { } platform)
        {
            return;
        }

        double scale = Scale;
        UITouch[] all = touches.ToArray<UITouch>();
        long time = EventTime(all);
        foreach (UITouch touch in all)
        {
            if (touch.Type == UITouchType.Stylus)
            {
                platform.Pen.OnTouch(this, touch, phase switch
                {
                    TouchPhase.Began => PenEventKind.Down,
                    TouchPhase.Moved => PenEventKind.Move,
                    _ => PenEventKind.Up,
                }, evt, scale);
                continue;
            }

            CGPoint p = touch.LocationInView(this);
            Finger(platform, touch.Handle, phase, (float)(p.X * scale), (float)(p.Y * scale), time);
        }

        if (phase == TouchPhase.Moved && _touches.Count > 0)
        {
            PostMove(platform, time);
        }
    }

    /// <summary>
    /// When touches happened, on <see cref="Environment.TickCount64"/>'s clock: UIKit's time of the latest of them
    /// (<c>UITouch.timestamp</c>, seconds of system uptime), not when this view got them. The main thread can be busy for
    /// a moment (UIKit brings up the soft keyboard a tap on a text box asked for), and the next touches then arrive
    /// late: a double tap measured on arrival was two single taps (iOS run 44953850071: the second release arrived
    /// 500 ms after the first, past the 400 ms double tap time).
    /// </summary>
    private static long EventTime(UITouch[] touches)
    {
        long now = Environment.TickCount64;
        double latest = 0;
        foreach (UITouch touch in touches)
        {
            latest = Math.Max(latest, touch.Timestamp);
        }

        if (latest <= 0)
        {
            return now;
        }

        // How long ago, from the same clock as the touches' timestamps (never in the future, at most a few seconds).
        double ageMs = (NSProcessInfo.ProcessInfo.SystemUptime - latest) * 1000;
        return ageMs > 0 && ageMs < 5000 ? now - (long)ageMs : now;
    }

    // One finger's event (positions in view pixels). The key tells the fingers apart (the UITouch's handle).
    private void Finger(IosPlatform platform, IntPtr key, TouchPhase phase, float x, float y, long time)
    {
        switch (phase)
        {
            case TouchPhase.Began:
            {
                int id = _nextTouchId++;
                bool first = _touches.Count == 0;
                _touches[key] = (id, x, y);
                Post(platform, first ? TouchMotion.Down : TouchMotion.PointerDown, id, time);
                break;
            }

            case TouchPhase.Moved:
                if (_touches.TryGetValue(key, out var moved))
                {
                    _touches[key] = (moved.Id, x, y);
                }

                break;
            case TouchPhase.Ended:
                if (_touches.TryGetValue(key, out var ended))
                {
                    _touches[key] = (ended.Id, x, y);
                    Post(platform, _touches.Count == 1 ? TouchMotion.Up : TouchMotion.PointerUp, ended.Id, time);
                    _touches.Remove(key);
                }

                break;
            case TouchPhase.Cancelled:
                if (_touches.TryGetValue(key, out var cancelled))
                {
                    if (_touches.Count == 1)
                    {
                        Post(platform, TouchMotion.Cancel, cancelled.Id, time);
                    }
                    else
                    {
                        Post(platform, TouchMotion.PointerUp, cancelled.Id, time);
                    }

                    _touches.Remove(key);
                }

                break;
        }
    }

    /// <summary>
    /// Test hook: a finger's event as if UIKit had delivered it to this view (began, moved, ended or cancelled), through
    /// the same path as real touches (WPF touch devices, manipulations, the touch-as-mouse rules). UI tests use it for
    /// gestures XCUITest cannot make, such as a wide two-finger pinch, as the Android test injects raw multi-touch
    /// events. <paramref name="finger"/> tells the fingers apart (0, 1, ...); the position is in device pixels of the
    /// screen (the units of WPF NT's screen coordinates, <c>PointToScreen</c>). Main thread.
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public void InjectTouch(int finger, UITouchPhase phase, double x, double y)
    {
        if (_platform is not { } platform)
        {
            return;
        }

        TouchPhase kind = phase switch
        {
            UITouchPhase.Began => TouchPhase.Began,
            UITouchPhase.Moved or UITouchPhase.Stationary => TouchPhase.Moved,
            UITouchPhase.Ended => TouchPhase.Ended,
            _ => TouchPhase.Cancelled,
        };

        // Keys no UITouch has (object handles are positive addresses).
        Finger(platform, new IntPtr(-1 - finger), kind, (float)x, (float)y, Environment.TickCount64);
        if (kind == TouchPhase.Moved && _touches.Count > 0)
        {
            PostMove(platform, Environment.TickCount64);
        }
    }

    private TouchPointer[] Pointers()
    {
        var pointers = new TouchPointer[_touches.Count];
        int i = 0;
        foreach ((int id, float x, float y) in _touches.Values)
        {
            pointers[i++] = new TouchPointer(id, x, y);
        }

        return pointers;
    }

    private void Post(IosPlatform platform, TouchMotion action, int actionId, long time)
    {
        // Moves queued before this event stay before it; later moves start a new batch.
        _move = null;
        TouchPointer[] pointers = Pointers();
        platform.PostInput(() => platform.Touch.OnTouch(action, actionId, pointers, time));
    }

    // Moves the UI thread has not handled yet are merged: it gets the fingers' latest positions once (positions are
    // absolute), so a busy UI thread (Mono's interpreter in the simulator) does not fall behind the fingers and WPF's
    // manipulations still see frames (CompositionTarget.Rendering) between the moves of a pinch.
    private MoveBatch? _move;

    private void PostMove(IosPlatform platform, long time)
    {
        TouchPointer[] pointers = Pointers();
        if (_move is { } pending)
        {
            lock (pending)
            {
                if (!pending.Taken)
                {
                    pending.Pointers = pointers;
                    pending.Time = time;
                    return;
                }
            }
        }

        var batch = new MoveBatch { Pointers = pointers, Time = time };
        _move = batch;
        platform.PostInput(() =>
        {
            TouchPointer[] latest;
            long at;
            lock (batch)
            {
                batch.Taken = true;
                latest = batch.Pointers;
                at = batch.Time;
            }

            platform.Touch.OnTouch(TouchMotion.Move, -1, latest, at);
        });
    }

    private sealed class MoveBatch
    {
        public TouchPointer[] Pointers = [];
        public long Time;
        public bool Taken;
    }

    // The hardware keyboard: keys (UIPress.Key) go to WPF as key events; text keys also enter their text here when no
    // text box has the focus (with one, the text input view gets the text through UIKeyInput).

    /// <inheritdoc/>
    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        _platform?.ClipboardCheck();
        if (!HandlePresses(presses, down: true, textInput: false))
        {
            base.PressesBegan(presses, evt);
        }
    }

    /// <inheritdoc/>
    public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!HandlePresses(presses, down: false, textInput: false))
        {
            base.PressesEnded(presses, evt);
        }
    }

    /// <inheritdoc/>
    public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!HandlePresses(presses, down: false, textInput: false))
        {
            base.PressesCancelled(presses, evt);
        }
    }

    /// <summary>
    /// Sends the keys of presses to WPF (main thread). With <paramref name="textInput"/> (the text input view is the
    /// first responder), text keys are sent as keys only and left to UIKit, which enters their text through
    /// UIKeyInput (and the keyboard's input methods); returns whether every press was handled.
    /// </summary>
    internal bool HandlePresses(NSSet<UIPress> presses, bool down, bool textInput)
    {
        if (_platform is not { } platform)
        {
            return false;
        }

        bool all = true;
        foreach (UIPress press in presses.ToArray())
        {
            if (press.Key is not { } key)
            {
                all = false;
                continue;
            }

            int vk = IosKeys.ToVirtualKey((long)key.KeyCode);
            KeyModifiers modifiers = IosKeys.Modifiers((long)key.ModifierFlags);
            string characters = key.Characters ?? string.Empty;
            bool shortcut = (modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0 && ((long)key.ModifierFlags & ((1 << 18) | (1 << 20))) != 0;
            bool text = !shortcut && !IosKeys.IsNonTextKey(vk) && characters.Length > 0 && characters[0] >= 0x20 && characters[0] != 0x7F;
            if (vk == 0 && !text)
            {
                all = false;
                continue;
            }

            bool sendText = down && text && !textInput;
            if (textInput && text)
            {
                // UIKit enters the text (insertText:, marked text): WPF gets the key without text.
                all = false;
            }

            int scanCode = (int)(long)key.KeyCode;
            int time = Environment.TickCount;
            IosLog.Debug($"key {(down ? "down" : "up")} usage 0x{scanCode:X2} vk 0x{vk:X2} '{characters}' {modifiers}");
            platform.PostInput(() =>
            {
                if (vk != 0x0D || !down)
                {
                    platform.Ime.EndComposition();
                }

                if (platform.ActiveWindow is not { } window)
                {
                    return;
                }

                if (vk != 0)
                {
                    window.Client.OnKey(new Windowing.KeyEvent(down, vk, scanCode, false, modifiers, time));
                }

                if (sendText)
                {
                    window.Client.OnTextInput(characters);
                }
            });
        }

        return all;
    }

    // Accessibility: the view is a container of the elements of WPF's automation peers.

    /// <summary>Gets the accessibility elements (WPF's automation peers of the visible windows).</summary>
    [Export("accessibilityElements")]
    public NSArray? AccessibilityElementsForWpf => _accessibility?.Elements();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _keyboardShow?.Dispose();
            _keyboardHide?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>A finger of a touch event: its id and position in view (device) pixels.</summary>
internal readonly record struct TouchPointer(int Id, float X, float Y);

/// <summary>What a touch event reports (as Android's motion event actions).</summary>
internal enum TouchMotion
{
    /// <summary>The first finger went down.</summary>
    Down,

    /// <summary>Another finger went down.</summary>
    PointerDown,

    /// <summary>Fingers moved.</summary>
    Move,

    /// <summary>A finger went up while others stay.</summary>
    PointerUp,

    /// <summary>The last finger went up.</summary>
    Up,

    /// <summary>The system took the touches (a gesture of its own).</summary>
    Cancel,
}
