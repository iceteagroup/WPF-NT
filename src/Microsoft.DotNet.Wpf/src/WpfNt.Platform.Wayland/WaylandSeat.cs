// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Input;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The seat (<c>wl_seat</c>): its pointer (enter, leave, motion, buttons, axes with <c>axis_value120</c> and smooth
/// scrolling, grouped in frames), keyboard (the xkbcommon keymap from the compositor, modifiers, key repeat from
/// <c>repeat_info</c> on the loop's clock) and touch screen, delivered to the windows of its connection. A window that
/// captured the pointer (<see cref="IPlatformWindow.SetCapture"/>) gets the pointer events of every surface of the
/// connection in its own coordinates, as the X11 backend's pointer grab gives them; keys go to the toplevel window
/// the keyboard focus is in (popups never take it from WPF's point of view, as on X11 and Win32).
/// </summary>
internal sealed unsafe class WaylandSeat : IDisposable
{
    // Linux input event codes of the mouse buttons.
    private const uint BtnLeft = 0x110;
    private const uint BtnRight = 0x111;
    private const uint BtnMiddle = 0x112;
    private const uint BtnSide = 0x113;
    private const uint BtnExtra = 0x114;
    private const uint BtnForward = 0x115;
    private const uint BtnBack = 0x116;

    private readonly WaylandConnection _connection;
    private readonly HashSet<uint> _pressedKeys = new();
    private readonly HashSet<PointerButton> _pressedButtons = new();
    private readonly Dictionary<int, (WaylandWindow Window, double X, double Y)> _touches = new();
    private readonly ClickCounter _clicks = new();
    private WlObject? _pointer;
    private WlObject? _keyboard;
    private WlObject? _touch;
    private WaylandKeymap? _keymap;
    private uint _capabilities;

    // Pointer state.
    private IntPtr _pointerSurface;
    private double _pointerX;
    private double _pointerY;
    private uint _pointerEnterSerial;
    private double _axisX;
    private double _axisY;
    private double _axis120X;
    private double _axis120Y;
    private bool _axisDiscrete;
    private bool _axisEvent;

    // Keyboard state.
    private IntPtr _keyboardSurface;
    private int _repeatRate = 25;
    private int _repeatDelay = 600;
    private uint _repeatKey;
    private long _repeatDue = -1;
    private int _primaryTouch = -1;

    internal WaylandSeat(WaylandConnection connection)
    {
        _connection = connection;
        Cursors = new WaylandCursors(connection);
    }

    internal WlObject? Proxy { get; set; }

    internal WlObject? Pointer => _pointer;

    internal WaylandCursors Cursors { get; }

    /// <summary>Gets the text input (text-input-v3) of the seat, or null when the compositor has none.</summary>
    internal WaylandTextInput? TextInput { get; private set; }

    /// <summary>Gets the seat's pen tablets (tablet-v2), or null when the compositor has none.</summary>
    internal WaylandTablets? Tablets { get; private set; }

    /// <summary>Follows the seat's tablets and their tools (pen input).</summary>
    internal void AttachTablets(WlObject manager)
    {
        if (Tablets is null && Proxy is { } seat)
        {
            Tablets = new WaylandTablets(_connection, this, manager, seat);
        }
    }

    /// <summary>An input event's serial from another device (a tablet tool): popup grabs, moves and activation use it.</summary>
    internal void NoteSerial(uint serial, bool press)
    {
        LastSerial = serial;
        if (press)
        {
            LastPressSerial = serial;
        }
    }

    /// <summary>Gets the serial of the latest button or key press (popup grabs, moves, resizes, selections).</summary>
    internal uint LastPressSerial { get; private set; }

    /// <summary>Gets the serial of the latest input event of any kind.</summary>
    internal uint LastSerial { get; private set; }

    /// <summary>Gets the window that captured the pointer, or null.</summary>
    internal WaylandWindow? Captured { get; set; }

    /// <summary>Gets the window under the pointer (its content or decorations), or null.</summary>
    internal WaylandWindow? PointerWindow => _connection.FindWindow(_pointerSurface);

    /// <summary>Gets the window that has the keyboard focus (a toplevel), or null.</summary>
    internal WaylandWindow? KeyboardWindow => _connection.FindWindow(_keyboardSurface)?.Root;

    /// <summary>Gets the keyboard modifiers now.</summary>
    internal KeyModifiers Modifiers => _keymap?.Modifiers ?? KeyModifiers.None;

    /// <summary>Gets the number of button releases the pointer reported (a drag's loop watches it).</summary>
    internal int ButtonReleases { get; private set; }

    /// <summary>Gets whether a mouse button is down.</summary>
    internal bool IsButtonDown(PointerButton button) => _pressedButtons.Contains(button);

    /// <summary>Gets whether the seat has a keyboard (for tests).</summary>
    internal bool HasKeyboard => (_capabilities & 2) != 0;

    /// <summary>Gets whether the seat has a pointer (for tests).</summary>
    internal bool HasPointer => (_capabilities & 1) != 0;

    /// <summary>Gives the keyboard focus to a surface as <c>wl_keyboard.enter</c> does (tests without a real keyboard).</summary>
    internal void SetKeyboardFocus(IntPtr surface)
    {
        WaylandWindow? before = KeyboardWindow;
        _keyboardSurface = surface;
        WaylandWindow? now = KeyboardWindow;
        if (before != now)
        {
            before?.OnKeyboardFocus(false);
            now?.OnKeyboardFocus(surface != IntPtr.Zero);
        }
    }

    /// <summary>Sets the keyboard's modifier state as <c>wl_keyboard.modifiers</c> does (tests).</summary>
    internal void SetModifiers(uint depressed, uint latched, uint locked, uint group) => _keymap?.UpdateMask(depressed, latched, locked, group);

    /// <summary>Uses a keymap (the compositor's, or one a test made).</summary>
    internal void SetKeymap(WaylandKeymap? keymap)
    {
        _keymap?.Dispose();
        _keymap = keymap;
    }

    internal void OnSeatEvent(uint opcode, WlArgument* args)
    {
        if (opcode != 0)
        {
            return;
        }

        // capabilities: pointer 1, keyboard 2, touch 4.
        _capabilities = args[0].U;
        WaylandPlatform.Log($"seat capabilities {_capabilities}");
        if ((_capabilities & 1) != 0 && _pointer is null)
        {
            _pointer = Proxy!.Create(Op.SeatGetPointer, "wl_pointer", [WlArgument.NewId], OnPointerEvent);
        }
        else if ((_capabilities & 1) == 0 && _pointer is not null)
        {
            Release(ref _pointer, Op.PointerRelease);
        }

        if ((_capabilities & 2) != 0 && _keyboard is null)
        {
            _keyboard = Proxy!.Create(Op.SeatGetKeyboard, "wl_keyboard", [WlArgument.NewId], OnKeyboardEvent);
        }
        else if ((_capabilities & 2) == 0 && _keyboard is not null)
        {
            Release(ref _keyboard, Op.KeyboardRelease);
        }

        if ((_capabilities & 4) != 0 && _touch is null)
        {
            _touch = Proxy!.Create(Op.SeatGetTouch, "wl_touch", [WlArgument.NewId], OnTouchEvent);
        }
        else if ((_capabilities & 4) == 0 && _touch is not null)
        {
            Release(ref _touch, Op.TouchRelease);
        }

        if (TextInput is null && _connection.TextInputManager is { } manager && Environment.GetEnvironmentVariable("WPFNT_WAYLAND_IME") is not "0")
        {
            TextInput = new WaylandTextInput(_connection, manager, Proxy!);
        }
    }

    private static void Release(ref WlObject? device, uint release)
    {
        if (device is { Version: >= 3 })
        {
            device.Destroy(release);
        }
        else
        {
            device?.Destroy(null);
        }

        device = null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Pointer
    // ---------------------------------------------------------------------------------------------------------------

    private void OnPointerEvent(uint opcode, WlArgument* args)
    {
        if (WaylandPlatform.Trace && opcode != 2)
        {
            WaylandPlatform.Log($"pointer event {opcode} {args[0].U} {args[1].P}");
        }

        switch (opcode)
        {
            case 0: // enter(serial, surface, x, y)
                _pointerEnterSerial = args[0].U;
                LastSerial = args[0].U;
                _pointerSurface = args[1].P;
                _pointerX = Wl.FromFixed(args[2].I);
                _pointerY = Wl.FromFixed(args[3].I);
                RefreshCursor();
                Motion(Environment.TickCount);
                break;

            case 1: // leave(serial, surface)
            {
                WaylandWindow? window = PointerWindow;
                IntPtr surface = _pointerSurface;
                _pointerSurface = IntPtr.Zero;
                Cursors.StopAnimation();
                window?.OnPointerLeaveSurface(surface, captured: Captured is not null);
                break;
            }

            case 2: // motion(time, x, y)
                _pointerX = Wl.FromFixed(args[1].I);
                _pointerY = Wl.FromFixed(args[2].I);
                Motion((int)args[0].U);
                break;

            case 3: // button(serial, time, button, state)
                LastSerial = args[0].U;
                if (args[3].U == 1)
                {
                    LastPressSerial = args[0].U;
                }

                Button(args[0].U, args[1].U, args[2].U, args[3].U == 1);
                break;

            case 4: // axis(time, axis, value)
                _axisEvent = true;
                if (args[1].U == 0)
                {
                    _axisY += Wl.FromFixed(args[2].I);
                }
                else
                {
                    _axisX += Wl.FromFixed(args[2].I);
                }

                if (_pointer!.Version < 5)
                {
                    Frame();
                }

                break;

            case 5: // frame
                Frame();
                break;

            case 8: // axis_discrete(axis, discrete), before version 8
            case 9: // axis_value120(axis, value120)
                _axisDiscrete = true;
                double value = opcode == 8 ? args[1].I * 120.0 : args[1].I;
                if (args[0].U == 0)
                {
                    _axis120Y += value;
                }
                else
                {
                    _axis120X += value;
                }

                break;
        }
    }

    /// <summary>
    /// The wheel movement of a pointer frame in notches, positive up and right as Win32's wheel (pure logic): high
    /// resolution wheels' <c>axis_value120</c> (or <c>axis_discrete</c>), else the scroll distance of touchpads and
    /// other continuous sources (in surface units, 10 per notch as libinput reports a wheel's click).
    /// </summary>
    internal static (double X, double Y) WheelNotches(bool discrete, double value120X, double value120Y, double axisX, double axisY) =>
        discrete ? (value120X / 120.0, -value120Y / 120.0) : (axisX / 10.0, -axisY / 10.0);

    private void Frame()
    {
        if (!_axisEvent && !_axisDiscrete)
        {
            return;
        }

        (double dx, double dy) = WheelNotches(_axisDiscrete, _axis120X, _axis120Y, _axisX, _axisY);
        _axisX = _axisY = _axis120X = _axis120Y = 0;
        _axisDiscrete = _axisEvent = false;
        if (dx != 0 || dy != 0)
        {
            Deliver(PointerEventKind.Wheel, PointerButton.None, 0, dx, dy, Environment.TickCount);
        }
    }

    private void Motion(int time)
    {
        if (PointerWindow is { } window && window.IsDecorationSurface(_pointerSurface) && Captured is null)
        {
            window.OnDecorationPointer(PointerEventKind.Move, _pointerX, _pointerY, PointerButton.None, 0, 0);
            return;
        }

        Deliver(PointerEventKind.Move, PointerButton.None, 0, 0, 0, time);
    }

    /// <summary>The WPF button of a Linux input event code (pure logic).</summary>
    internal static PointerButton ButtonOf(uint code) => code switch
    {
        BtnLeft => PointerButton.Left,
        BtnRight => PointerButton.Right,
        BtnMiddle => PointerButton.Middle,
        BtnSide or BtnBack => PointerButton.XButton1,
        BtnExtra or BtnForward => PointerButton.XButton2,
        _ => PointerButton.None,
    };

    private void Button(uint serial, uint time, uint code, bool down)
    {
        PointerButton button = ButtonOf(code);
        if (button == PointerButton.None)
        {
            return;
        }

        if (down)
        {
            _pressedButtons.Add(button);
        }
        else
        {
            _pressedButtons.Remove(button);
            ButtonReleases++;
        }

        WaylandWindow? window = PointerWindow;
        if (window is not null && window.IsDecorationSurface(_pointerSurface) && Captured is null)
        {
            window.OnDecorationPointer(down ? PointerEventKind.ButtonDown : PointerEventKind.ButtonUp, _pointerX, _pointerY, button, serial, time);
            return;
        }

        int clicks = 1;
        if (down)
        {
            ISystemSettings settings = _connection.Platform.SystemSettings;
            (double x, double y) = PointerDevicePosition(window);
            clicks = _clicks.Press(button, x, y, time, settings.DoubleClickTime, settings.DoubleClickDistance);
            if (button == PointerButton.Left && Captured is null && window is not null && window.ChromePress(clicks, x, y, serial))
            {
                return;
            }
        }

        Deliver(down ? PointerEventKind.ButtonDown : PointerEventKind.ButtonUp, button, clicks, 0, 0, (int)time);
    }

    private (double X, double Y) PointerDevicePosition(WaylandWindow? window) =>
        window is null ? (_pointerX, _pointerY) : window.ToDevice(_pointerSurface, _pointerX, _pointerY);

    // Delivers a pointer event to the window that captured the pointer, else the one under it.
    private void Deliver(PointerEventKind kind, PointerButton button, int clicks, double dx, double dy, int time)
    {
        WaylandWindow? under = PointerWindow;
        WaylandWindow? target = Captured is { IsClosed: false } captured ? captured : under;
        if (target is null)
        {
            return;
        }

        (double x, double y) = PointerDevicePosition(under);
        if (under is not null && target != under)
        {
            // Through the screen positions both windows report (a popup's is its parent's plus its offset).
            PixelPoint from = under.ScreenPosition, to = target.ScreenPosition;
            x += from.X - to.X;
            y += from.Y - to.Y;
        }

        target.DeliverPointer(kind, x, y, button, clicks, dx, dy, Modifiers);
    }

    /// <summary>Shows the cursor of the window under the pointer (or of its decorations).</summary>
    internal void RefreshCursor()
    {
        if (_pointer is null || PointerWindow is not { } window)
        {
            return;
        }

        if (window.CursorImageFor(_pointerSurface) is { } image)
        {
            Cursors.SetImage(_pointer, _pointerEnterSerial, image, window.Scale);
        }
        else
        {
            Cursors.Set(_pointer, _pointerEnterSerial, window.CursorFor(_pointerSurface), window.Scale);
        }
    }

    /// <summary>The window's cursor changed: shown now when the pointer is over it.</summary>
    internal void OnCursorChanged(WaylandWindow window)
    {
        if (PointerWindow == window)
        {
            RefreshCursor();
        }
    }

    /// <summary>A window goes away: the seat forgets it.</summary>
    internal void Forget(WaylandWindow window)
    {
        if (Captured == window)
        {
            Captured = null;
        }

        Tablets?.Forget(window);
        if (_connection.FindWindow(_pointerSurface) == window)
        {
            _pointerSurface = IntPtr.Zero;
        }

        if (_connection.FindWindow(_keyboardSurface) == window)
        {
            _keyboardSurface = IntPtr.Zero;
            StopRepeat();
        }

        foreach (int id in new List<int>(_touches.Keys))
        {
            if (_touches[id].Window == window)
            {
                _touches.Remove(id);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Keyboard
    // ---------------------------------------------------------------------------------------------------------------

    private void OnKeyboardEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // keymap(format, fd, size)
                LoadKeymap(args[0].U, args[1].I, args[2].U);
                break;

            case 1: // enter(serial, surface, keys)
            {
                LastSerial = args[0].U;
                WaylandWindow? before = KeyboardWindow;
                _keyboardSurface = args[1].P;
                _pressedKeys.Clear();
                WaylandWindow? now = KeyboardWindow;
                if (before != now)
                {
                    before?.OnKeyboardFocus(false);
                }

                now?.OnKeyboardFocus(true);
                break;
            }

            case 2: // leave(serial, surface)
            {
                WaylandWindow? window = KeyboardWindow;
                _keyboardSurface = IntPtr.Zero;
                _pressedKeys.Clear();
                StopRepeat();
                window?.OnKeyboardFocus(false);
                break;
            }

            case 3: // key(serial, time, key, state)
                LastSerial = args[0].U;
                if (args[3].U == 1)
                {
                    LastPressSerial = args[0].U;
                }

                Key(args[2].U, args[3].U == 1, (int)args[1].U);
                break;

            case 4: // modifiers(serial, depressed, latched, locked, group)
                _keymap?.UpdateMask(args[1].U, args[2].U, args[3].U, args[4].U);
                break;

            case 5: // repeat_info(rate, delay)
                _repeatRate = args[0].I;
                _repeatDelay = args[1].I;
                break;
        }
    }

    private void LoadKeymap(uint format, int fd, uint size)
    {
        try
        {
            if (format != 1 || size == 0)
            {
                return;
            }

            void* map = LibC.mmap(null, size, LibC.PROT_READ, LibC.MAP_PRIVATE, fd, 0);
            if (map == (void*)-1)
            {
                return;
            }

            try
            {
                ReadOnlySpan<byte> text = new(map, (int)size);
                int end = text.IndexOf((byte)0);
                SetKeymap(WaylandKeymap.FromString(end >= 0 ? text[..end] : text));
            }
            finally
            {
                LibC.munmap(map, size);
            }
        }
        finally
        {
            LibC.close(fd);
        }
    }

    /// <summary>A key went down or up (evdev code): to the focused toplevel window, with its text, and repeats.</summary>
    internal void Key(uint key, bool down, int time)
    {
        if (_keymap is null)
        {
            return;
        }

        bool repeat = down && !_pressedKeys.Add(key);
        if (!down)
        {
            _pressedKeys.Remove(key);
            if (key == _repeatKey)
            {
                StopRepeat();
            }
        }
        else if (!repeat && _repeatRate > 0 && _keymap.Repeats(key))
        {
            _repeatKey = key;
            _repeatDue = Environment.TickCount64 + Math.Max(1, _repeatDelay);
        }

        DeliverKey(key, down, repeat);
    }

    private void DeliverKey(uint key, bool down, bool repeat)
    {
        if (KeyboardWindow is not { } window || _keymap is null)
        {
            return;
        }

        KeyModifiers before = _keymap.Modifiers;
        (int vk, int scan, string? text) = _keymap.Translate(key, down);
        if (vk != 0)
        {
            window.DeliverKey(new KeyEvent(down, vk, scan, repeat, Keysyms.ModifiersAfter(before, vk, down), Environment.TickCount));
        }

        if (down && text is not null && !window.IsClosed)
        {
            window.DeliverText(text);
        }
    }

    /// <summary>Gets whether a key repeat is due.</summary>
    internal bool HasDueRepeat => _repeatDue >= 0 && Environment.TickCount64 >= _repeatDue;

    /// <summary>Gets the milliseconds until the next key repeat, or -1.</summary>
    internal int RepeatTimeout => _repeatDue < 0 ? -1 : (int)Math.Clamp(_repeatDue - Environment.TickCount64, 0, int.MaxValue);

    /// <summary>Sends the due key repeat (the loop's thread).</summary>
    internal void RunRepeat()
    {
        if (!HasDueRepeat)
        {
            return;
        }

        _repeatDue = Environment.TickCount64 + Math.Max(1, 1000 / Math.Max(1, _repeatRate));
        DeliverKey(_repeatKey, down: true, repeat: true);
    }

    private void StopRepeat()
    {
        _repeatDue = -1;
        _repeatKey = 0;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Touch
    // ---------------------------------------------------------------------------------------------------------------

    private void OnTouchEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // down(serial, time, surface, id, x, y)
            {
                LastSerial = args[0].U;
                LastPressSerial = args[0].U;
                if (_connection.FindWindow(args[2].P) is not { } window)
                {
                    return;
                }

                int id = args[3].I;
                (double x, double y) = window.ToDevice(args[2].P, Wl.FromFixed(args[4].I), Wl.FromFixed(args[5].I));
                _touches[id] = (window, x, y);
                if (_primaryTouch < 0)
                {
                    _primaryTouch = id;
                }

                window.DeliverTouch(new TouchEvent(TouchEventKind.Down, id, x, y, id == _primaryTouch, Environment.TickCount));
                break;
            }

            case 1: // up(serial, time, id)
            {
                int id = args[2].I;
                if (_touches.Remove(id, out var touch))
                {
                    touch.Window.DeliverTouch(new TouchEvent(TouchEventKind.Up, id, touch.X, touch.Y, id == _primaryTouch, Environment.TickCount));
                }

                if (id == _primaryTouch)
                {
                    _primaryTouch = -1;
                }

                break;
            }

            case 2: // motion(time, id, x, y)
            {
                int id = args[1].I;
                if (_touches.TryGetValue(id, out var touch))
                {
                    // Positions are relative to the surface the touch went down on.
                    (double x, double y) = touch.Window.ToDevice(IntPtr.Zero, Wl.FromFixed(args[2].I), Wl.FromFixed(args[3].I));
                    _touches[id] = (touch.Window, x, y);
                    touch.Window.DeliverTouch(new TouchEvent(TouchEventKind.Move, id, x, y, id == _primaryTouch, Environment.TickCount));
                }

                break;
            }

            case 4: // cancel
                foreach (KeyValuePair<int, (WaylandWindow Window, double X, double Y)> pair in _touches)
                {
                    pair.Value.Window.DeliverTouch(new TouchEvent(TouchEventKind.Cancel, pair.Key, pair.Value.X, pair.Value.Y, pair.Key == _primaryTouch, Environment.TickCount));
                }

                _touches.Clear();
                _primaryTouch = -1;
                break;
        }
    }

    public void Dispose()
    {
        TextInput?.Dispose();
        TextInput = null;
        Tablets?.Dispose();
        Tablets = null;
        Cursors.Dispose();
        Release(ref _pointer, Op.PointerRelease);
        Release(ref _keyboard, Op.KeyboardRelease);
        Release(ref _touch, Op.TouchRelease);
        _keymap?.Dispose();
        _keymap = null;
        if (Proxy is { Version: >= 5 } seat)
        {
            seat.Destroy(3);
        }
        else
        {
            Proxy?.Destroy(null);
        }
    }
}
