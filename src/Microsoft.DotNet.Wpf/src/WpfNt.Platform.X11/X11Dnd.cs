// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.X11.Native;

namespace WpfNt.Platform.X11;

/// <summary>XDND (version 5) helpers shared by the drop target and the drag source (pure logic where possible).</summary>
internal static class X11Dnd
{
    internal const int Version = 5;

    /// <summary>The XDND action atom name of an effect.</summary>
    internal static string ActionName(PlatformDragEffects effect) => effect switch
    {
        PlatformDragEffects.Move => "XdndActionMove",
        PlatformDragEffects.Link => "XdndActionLink",
        _ => "XdndActionCopy",
    };

    /// <summary>The effect of an XDND action name (Ask and private actions are copies).</summary>
    internal static PlatformDragEffects EffectOf(string? action) => action switch
    {
        "XdndActionMove" => PlatformDragEffects.Move,
        "XdndActionLink" => PlatformDragEffects.Link,
        null => PlatformDragEffects.None,
        _ => PlatformDragEffects.Copy,
    };

    /// <summary>
    /// The action a drag source proposes (pure logic), as OLE's defaults: Ctrl copies, Shift moves, both link;
    /// otherwise a move when allowed, else a copy, else a link.
    /// </summary>
    internal static PlatformDragEffects Proposed(PlatformDragEffects allowed, KeyModifiers modifiers)
    {
        bool control = (modifiers & KeyModifiers.Control) != 0, shift = (modifiers & KeyModifiers.Shift) != 0;
        PlatformDragEffects wanted = control && shift ? PlatformDragEffects.Link : control ? PlatformDragEffects.Copy : shift ? PlatformDragEffects.Move : PlatformDragEffects.None;
        if (wanted != PlatformDragEffects.None && (allowed & wanted) != 0)
        {
            return wanted;
        }

        return (allowed & PlatformDragEffects.Move) != 0 ? PlatformDragEffects.Move
            : (allowed & PlatformDragEffects.Copy) != 0 ? PlatformDragEffects.Copy
            : (allowed & PlatformDragEffects.Link) != 0 ? PlatformDragEffects.Link
            : PlatformDragEffects.None;
    }

    /// <summary>The position of an <c>XdndPosition</c> message's coordinates (root x in the high word, y in the low).</summary>
    internal static (int X, int Y) UnpackPosition(long packed) => ((short)((packed >> 16) & 0xFFFF), (short)(packed & 0xFFFF));

    /// <summary>Packs root coordinates for <c>XdndPosition</c>.</summary>
    internal static long PackPosition(int x, int y) => ((long)(x & 0xFFFF) << 16) | (long)(y & 0xFFFF);

    /// <summary>The text and file types WPF NT reads from a drag (the first text type the source offers).</summary>
    internal static List<string> WantedTypes(IReadOnlyCollection<string> offered)
    {
        var wanted = new List<string>();
        foreach (string type in offered)
        {
            if (type is X11Selections.UriListType or X11Selections.TokenType or X11Selections.HtmlType or X11Selections.PngType or X11Selections.FormatsType)
            {
                wanted.Add(type);
            }
        }

        foreach (string text in new[] { "UTF8_STRING", X11Selections.Utf8Type, "text/plain", "STRING" })
        {
            if (System.Linq.Enumerable.Contains(offered, text))
            {
                wanted.Add(text);
                break;
            }
        }

        return wanted;
    }
}

/// <summary>
/// The XDND drop target of a top-level window (<c>XdndAware</c>): files (<c>text/uri-list</c>) and text dropped from
/// other applications, or dragged out of another WPF NT window, become WPF's drag events through
/// <see cref="IPlatformWindowClient.OnDragDrop"/>. The data is read once, at the first position (XDND allows it), so
/// WPF sees the files during the whole drag.
/// </summary>
internal sealed unsafe class X11DropTarget
{
    private readonly X11Window _window;
    private IntPtr _source;
    private int _version;
    private List<string> _types = new();
    private bool _dataRead;
    private IReadOnlyList<string> _files = Array.Empty<string>();
    private string? _text;
    private PlatformClipboardContent? _content;
    private bool _entered;
    private double _x;
    private double _y;
    private PlatformDragEffects _effect;
    private PlatformDragEffects _allowed;

    private X11DropTarget(X11Window window) => _window = window;

    /// <summary>Handles an XDND client message for a window; returns whether it was one.</summary>
    internal static bool HandleClientMessage(X11Window window, XClientMessageEvent* e)
    {
        X11Atoms atoms = window.Connection.Atoms;
        IntPtr type = e->MessageType;
        if (type != atoms["XdndEnter"] && type != atoms["XdndPosition"] && type != atoms["XdndLeave"] && type != atoms["XdndDrop"])
        {
            return false;
        }

        window.DropTarget ??= new X11DropTarget(window);
        window.DropTarget.Handle(e);
        return true;
    }

    private void Handle(XClientMessageEvent* e)
    {
        X11Connection connection = _window.Connection;
        X11Atoms atoms = connection.Atoms;
        IntPtr type = e->MessageType;
        if (type == atoms["XdndEnter"])
        {
            _source = (IntPtr)e->Data[0];
            _version = (int)((ulong)e->Data[1] >> 24);
            _types = new List<string>();
            if ((e->Data[1] & 1) != 0 && connection.GetWindowProperty(_source, atoms["XdndTypeList"], Xlib.XA_ATOM) is { } list)
            {
                foreach (long atom in list)
                {
                    AddType(atoms, atom);
                }
            }
            else
            {
                AddType(atoms, e->Data[2]);
                AddType(atoms, e->Data[3]);
                AddType(atoms, e->Data[4]);
            }

            _dataRead = false;
            _files = Array.Empty<string>();
            _text = null;
            _entered = false;
            X11Platform.Log($"drop enter from 0x{_source:x}: {string.Join(", ", _types)}");
            return;
        }

        if ((IntPtr)e->Data[0] != _source || _source == IntPtr.Zero)
        {
            return;
        }

        if (type == atoms["XdndPosition"])
        {
            (int rootX, int rootY) = X11Dnd.UnpackPosition(e->Data[2]);
            var time = (IntPtr)e->Data[3];
            PlatformDragEffects proposed = _version >= 2 ? X11Dnd.EffectOf(atoms.Name((IntPtr)e->Data[4])) : PlatformDragEffects.Copy;
            ReadData(time);
            PixelPoint origin = _window.ScreenPosition;
            _x = rootX - origin.X;
            _y = rootY - origin.Y;

            // XDND tells one proposed action; the source of a drag inside the application tells all it allows.
            _allowed = X11DragSource.ActiveAllowedEffects(_source) ?? (proposed | PlatformDragEffects.Copy);
            FileDropEventKind kind = _entered ? FileDropEventKind.Over : FileDropEventKind.Enter;
            _entered = true;
            _effect = _window.IsEnabled ? _window.Client.OnDragDrop(new FileDropEvent(kind, _x, _y, _files, PointerModifiers(), _text, _allowed, _content)) : PlatformDragEffects.None;
            X11Platform.Log($"drop position {_x},{_y}: {_effect} (text {_text?.Length}, files {_files.Count})");
            connection.SendClientMessage(
                _source,
                _source,
                atoms["XdndStatus"],
                (long)_window.XWindow,
                (_effect != PlatformDragEffects.None ? 1 : 0) | 2,
                0,
                0,
                _effect != PlatformDragEffects.None ? (long)atoms[X11Dnd.ActionName(_effect)] : 0);
            Xlib.XFlush(connection.Display);
        }
        else if (type == atoms["XdndLeave"])
        {
            if (_entered)
            {
                _window.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Leave, 0, 0, Array.Empty<string>(), PointerModifiers()));
            }

            Reset();
        }
        else if (type == atoms["XdndDrop"])
        {
            ReadData(_version >= 1 ? (IntPtr)e->Data[2] : IntPtr.Zero);
            PlatformDragEffects effect = PlatformDragEffects.None;
            if (_entered && _window.IsEnabled)
            {
                effect = _window.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Drop, _x, _y, _files, PointerModifiers(), _text, _allowed, _content));
            }
            else if (_entered)
            {
                _window.Client.OnDragDrop(new FileDropEvent(FileDropEventKind.Leave, 0, 0, Array.Empty<string>(), PointerModifiers()));
            }

            connection.SendClientMessage(
                _source,
                _source,
                atoms["XdndFinished"],
                (long)_window.XWindow,
                effect != PlatformDragEffects.None ? 1 : 0,
                effect != PlatformDragEffects.None ? (long)atoms[X11Dnd.ActionName(effect)] : 0);
            Xlib.XFlush(connection.Display);
            Reset();
        }
    }

    private void Reset()
    {
        _source = IntPtr.Zero;
        _entered = false;
        _dataRead = false;
        _files = Array.Empty<string>();
        _text = null;
        _content = null;
    }

    private void AddType(X11Atoms atoms, long atom)
    {
        if (atom != 0 && atoms.Name((IntPtr)atom) is { } name)
        {
            _types.Add(name);
        }
    }

    private void ReadData(IntPtr time)
    {
        if (_dataRead)
        {
            return;
        }

        _dataRead = true;
        List<string> wanted = X11Dnd.WantedTypes(_types);
        if (wanted.Count == 0 || _window.Connection.Platform.Selections is not { } selections)
        {
            return;
        }

        PlatformClipboardContent? content = selections.ReadDragData(wanted, time);
        if (content is null)
        {
            return;
        }

        // Everything the drag holds (HTML, PNG, named formats too) reaches WPF's data object.
        _content = content;

        var files = new List<string>();
        files.AddRange(content.Files ?? Array.Empty<string>());
        _files = files;

        // Links dragged from a browser are text in WPF (as OLE's UniformResourceLocator falls back to text).
        _text = content.Text ?? (content.Uris is { Count: > 0 } uris ? string.Join(Environment.NewLine, uris) : null);
    }

    private KeyModifiers PointerModifiers()
    {
        X11Connection connection = _window.Connection;
        Xlib.XQueryPointer(connection.Display, connection.Root, out _, out _, out _, out _, out _, out _, out uint mask);
        return X11Input.Modifiers(mask);
    }
}

/// <summary>
/// Drags content out of a WPF NT window with XDND (<see cref="IPlatformWindow.DoDragDrop"/>): the data is offered as
/// <c>XdndSelection</c> by the selection thread, the pointer and keyboard are grabbed, and a nested loop sends
/// <c>XdndEnter</c>/<c>XdndPosition</c>/<c>XdndLeave</c>/<c>XdndDrop</c> to the XDND-aware window under the pointer
/// (other applications, or WPF NT's own windows, whose events the loop keeps dispatching) until the drop is
/// finished or the drag is canceled (Escape, or the application's <c>QueryContinueDrag</c>).
/// </summary>
internal static unsafe class X11DragSource
{
    private static readonly Dictionary<IntPtr, PlatformDragEffects> s_active = new();

    /// <summary>Gets the effects a drag started by this process from a window allows (null for other processes).</summary>
    internal static PlatformDragEffects? ActiveAllowedEffects(IntPtr sourceWindow)
    {
        lock (s_active)
        {
            return s_active.TryGetValue(sourceWindow, out PlatformDragEffects allowed) ? allowed : null;
        }
    }

    internal static PlatformDragEffects? Run(X11Window window, PlatformClipboardContent content, PlatformDragEffects allowed, IPlatformDragSource source)
    {
        X11Connection connection = window.Connection;
        if (connection.Platform.Selections is not { } selections)
        {
            return null;
        }

        IntPtr display = connection.Display;
        X11Atoms atoms = connection.Atoms;
        IReadOnlyList<string> types = selections.OfferDragData(content);
        if (types.Count == 0)
        {
            return PlatformDragEffects.None;
        }

        var typeAtoms = new long[types.Count];
        for (int i = 0; i < types.Count; i++)
        {
            typeAtoms[i] = (long)atoms[types[i]];
        }

        connection.SetProperty(window.XWindow, "XdndTypeList", Xlib.XA_ATOM, typeAtoms);
        uint mask = (uint)(Xlib.ButtonPressMask | Xlib.ButtonReleaseMask | Xlib.PointerMotionMask);
        int grab = Xlib.XGrabPointer(display, window.XWindow, 0, mask, Xlib.GrabModeAsync, Xlib.GrabModeAsync, IntPtr.Zero, X11Cursors.Get(display, connection.Root, PlatformCursor.No), IntPtr.Zero);
        X11Platform.Log($"drag pointer grab: {grab}");
        Xlib.XGrabKeyboard(display, window.XWindow, 0, Xlib.GrabModeAsync, Xlib.GrabModeAsync, IntPtr.Zero);
        lock (s_active)
        {
            s_active[window.XWindow] = allowed;
        }

        X11Platform.Log($"drag starts: {string.Join(", ", types)}, allowed {allowed}");
        var drag = new Drag(window, connection, atoms, typeAtoms, allowed, source);
        try
        {
            return drag.Loop();
        }
        finally
        {
            lock (s_active)
            {
                s_active.Remove(window.XWindow);
            }

            Xlib.XUngrabPointer(display, IntPtr.Zero);
            Xlib.XUngrabKeyboard(display, IntPtr.Zero);
            window.RestoreCursor();
            Xlib.XDeleteProperty(display, window.XWindow, atoms["XdndTypeList"]);
            Xlib.XFlush(display);
            selections.OfferDragData(null);
        }
    }

    private sealed class Drag(X11Window window, X11Connection connection, X11Atoms atoms, long[] types, PlatformDragEffects allowed, IPlatformDragSource source)
    {
        private readonly IntPtr _display = connection.Display;
        private IntPtr _target;
        private int _targetVersion;
        private bool _waitingStatus;
        private bool _positionPending;
        private bool _accepted;
        private PlatformDragEffects _targetEffect;
        private int _rootX;
        private int _rootY;
        private IntPtr _time;
        private uint _state = Xlib.Button1Mask;
        private bool _finished;
        private PlatformDragEffects _finishedEffect;
        private PlatformDragEffects _lastFeedback = (PlatformDragEffects)(-1);

        internal PlatformDragEffects Loop()
        {
            Xlib.XQueryPointer(_display, connection.Root, out _, out _, out _rootX, out _rootY, out _, out _, out uint initial);
            _state = initial;
            _time = connection.LastEventTime;
            Move(_rootX, _rootY);
            while (true)
            {
                bool escape = false;
                bool input = false;
                XEvent e;
                while (Xlib.XPending(_display) > 0)
                {
                    Xlib.XNextEvent(_display, &e);
                    switch (e.Type)
                    {
                        case Xlib.MotionNotify:
                            _state = e.Motion.State;
                            _time = e.Motion.Time;
                            Move(e.Motion.XRoot, e.Motion.YRoot);
                            input = true;
                            break;

                        case Xlib.ButtonPress:
                        case Xlib.ButtonRelease:
                            _time = e.Button.Time;
                            _state = ButtonState(e.Button.State, e.Button.Button, e.Type == Xlib.ButtonPress);
                            input = true;
                            break;

                        case Xlib.KeyPress:
                        case Xlib.KeyRelease:
                            _time = e.Key.Time;
                            _state = e.Key.State;
                            escape |= e.Type == Xlib.KeyPress && (long)Xlib.XkbKeycodeToKeysym(_display, (byte)e.Key.Keycode, 0, 0) == 0xff1b;
                            input = true;
                            break;

                        case Xlib.ClientMessage when e.ClientMessage.Window == window.XWindow && OnSourceMessage(&e.ClientMessage):
                            break;

                        // The pointer grab of the press that started the drag may be an XInput 2 one: its events come
                        // as XI2 events.
                        case Xlib.GenericEvent when e.Cookie.Extension == connection.XiOpcode:
                            input |= OnXiEvent(&e);
                            break;

                        default:
                            // WPF NT's own windows (drops on them, repaints) keep working during the drag.
                            connection.Dispatch(&e);
                            break;
                    }
                }

                if (input)
                {
                    PlatformDragContinuation next = source.QueryContinueDrag(
                        escape,
                        X11Input.Modifiers(_state),
                        (_state & Xlib.Button1Mask) != 0,
                        (_state & Xlib.Button2Mask) != 0,
                        (_state & Xlib.Button3Mask) != 0);
                    if (next == PlatformDragContinuation.Cancel)
                    {
                        Leave();
                        return PlatformDragEffects.None;
                    }

                    if (next == PlatformDragContinuation.Drop)
                    {
                        return Drop();
                    }

                    SendPosition();
                }

                foreach (X11Window w in new List<X11Window>(connection.Windows))
                {
                    w.PresentPendingFrame();
                }

                connection.Wait(50);
            }
        }

        private bool OnXiEvent(XEvent* e)
        {
            XGenericEventCookie* cookie = &e->Cookie;
            if (Xlib.XGetEventData(_display, cookie) == 0)
            {
                return false;
            }

            try
            {
                if (cookie->EvType is not (XInput2.XI_Motion or XInput2.XI_ButtonPress or XInput2.XI_ButtonRelease))
                {
                    return false;
                }

                var device = (XIDeviceEvent*)cookie->Data;
                if (device == null)
                {
                    return false;
                }

                uint state = (uint)device->ModsEffective & 0xFF;
                for (int b = 1; device->ButtonsMask != null && b <= 5 && b < device->ButtonsMaskLength * 8; b++)
                {
                    if ((device->ButtonsMask[b >> 3] & (1 << (b & 7))) != 0)
                    {
                        state |= 1u << (b + 7);
                    }
                }

                _time = device->Time;
                if (cookie->EvType == XInput2.XI_Motion)
                {
                    _state = state;
                    Move((int)Math.Round(device->RootX), (int)Math.Round(device->RootY));
                }
                else
                {
                    _state = ButtonState(state, (uint)device->Detail, cookie->EvType == XInput2.XI_ButtonPress);
                }

                return true;
            }
            finally
            {
                Xlib.XFreeEventData(_display, cookie);
            }
        }

        private static uint ButtonState(uint state, uint button, bool down)
        {
            uint bit = button is >= 1 and <= 5 ? 1u << (int)(button + 7) : 0;
            return down ? state | bit : state & ~bit;
        }

        private void Move(int rootX, int rootY)
        {
            _rootX = rootX;
            _rootY = rootY;
            (IntPtr target, int version) = FindTarget(rootX, rootY);
            if (target != _target)
            {
                Leave();
                _target = target;
                _targetVersion = Math.Min(X11Dnd.Version, version);
                X11Platform.Log($"drag target 0x{target:x} (version {version})");
                if (_target != IntPtr.Zero)
                {
                    long flags = ((long)_targetVersion << 24) | (types.Length > 3 ? 1L : 0L);
                    connection.SendClientMessage(_target, _target, atoms["XdndEnter"], (long)window.XWindow, flags, types.Length > 0 ? types[0] : 0, types.Length > 1 ? types[1] : 0, types.Length > 2 ? types[2] : 0);
                }

                Feedback();
            }

            _positionPending = _target != IntPtr.Zero;
        }

        private void SendPosition()
        {
            if (!_positionPending || _waitingStatus || _target == IntPtr.Zero)
            {
                return;
            }

            _positionPending = false;
            _waitingStatus = true;
            PlatformDragEffects proposed = X11Dnd.Proposed(allowed, X11Input.Modifiers(_state));
            connection.SendClientMessage(_target, _target, atoms["XdndPosition"], (long)window.XWindow, 0, X11Dnd.PackPosition(_rootX, _rootY), (long)_time, (long)atoms[X11Dnd.ActionName(proposed)]);
            Xlib.XFlush(_display);
        }

        private bool OnSourceMessage(XClientMessageEvent* e)
        {
            if (e->MessageType == atoms["XdndStatus"])
            {
                if ((IntPtr)e->Data[0] == _target)
                {
                    _waitingStatus = false;
                    _accepted = (e->Data[1] & 1) != 0;
                    X11Platform.Log($"drag status: accepted {_accepted}, action {atoms.Name((IntPtr)e->Data[4])}");
                    _targetEffect = _accepted ? X11Dnd.EffectOf(atoms.Name((IntPtr)e->Data[4])) & (allowed | PlatformDragEffects.Copy) : PlatformDragEffects.None;
                    Feedback();
                    SendPosition();
                }

                return true;
            }

            if (e->MessageType == atoms["XdndFinished"])
            {
                X11Platform.Log($"drag finished: {e->Data[1]}, action {atoms.Name((IntPtr)e->Data[2])}");
                _finished = true;
                bool accepted = _targetVersion < 5 || (e->Data[1] & 1) != 0;
                _finishedEffect = !accepted ? PlatformDragEffects.None
                    : _targetVersion >= 5 && e->Data[2] != 0 ? X11Dnd.EffectOf(atoms.Name((IntPtr)e->Data[2]))
                    : _targetEffect;
                return true;
            }

            return false;
        }

        private void Feedback()
        {
            PlatformDragEffects effect = _target != IntPtr.Zero && _accepted ? _targetEffect : PlatformDragEffects.None;
            if (effect == _lastFeedback)
            {
                return;
            }

            _lastFeedback = effect;
            if (!source.GiveFeedback(effect))
            {
                PlatformCursor cursor = effect switch
                {
                    PlatformDragEffects.None => PlatformCursor.No,
                    PlatformDragEffects.Link => PlatformCursor.Hand,
                    _ => PlatformCursor.Arrow,
                };
                // The cursor of the grab (a core one), or of the window (an XInput 2 implicit grab).
                IntPtr handle = X11Cursors.Get(_display, connection.Root, cursor);
                uint mask = (uint)(Xlib.ButtonPressMask | Xlib.ButtonReleaseMask | Xlib.PointerMotionMask);
                Xlib.XChangeActivePointerGrab(_display, mask, handle, IntPtr.Zero);
                Xlib.XDefineCursor(_display, window.XWindow, handle);
            }
        }

        private void Leave()
        {
            if (_target != IntPtr.Zero)
            {
                connection.SendClientMessage(_target, _target, atoms["XdndLeave"], (long)window.XWindow);
                Xlib.XFlush(_display);
            }

            _target = IntPtr.Zero;
            _accepted = false;
            _waitingStatus = false;
            _targetEffect = PlatformDragEffects.None;
        }

        private PlatformDragEffects Drop()
        {
            // The last position's status decides; it is waited for briefly when it has not come yet.
            long deadline = Environment.TickCount64 + 1000;
            while (_waitingStatus && _target != IntPtr.Zero && Environment.TickCount64 < deadline)
            {
                Pump();
            }

            X11Platform.Log($"drag drop on 0x{_target:x}, accepted {_accepted}");
            if (_target == IntPtr.Zero || !_accepted)
            {
                Leave();
                return PlatformDragEffects.None;
            }

            connection.SendClientMessage(_target, _target, atoms["XdndDrop"], (long)window.XWindow, 0, (long)_time);
            Xlib.XFlush(_display);
            deadline = Environment.TickCount64 + 5000;
            while (!_finished && Environment.TickCount64 < deadline)
            {
                Pump();
            }

            return _finished ? _finishedEffect : PlatformDragEffects.None;
        }

        // Handles events while waiting for the target's answer.
        private void Pump()
        {
            XEvent e;
            while (Xlib.XPending(_display) > 0)
            {
                Xlib.XNextEvent(_display, &e);
                if (e.Type == Xlib.ClientMessage && e.ClientMessage.Window == window.XWindow && OnSourceMessage(&e.ClientMessage))
                {
                    continue;
                }

                if (e.Type is not (Xlib.MotionNotify or Xlib.ButtonPress or Xlib.ButtonRelease or Xlib.KeyPress or Xlib.KeyRelease)
                    && !(e.Type == Xlib.GenericEvent && e.Cookie.Extension == connection.XiOpcode))
                {
                    connection.Dispatch(&e);
                }
            }

            connection.Wait(20);
        }

        // The XDND-aware window under a root point: the top-level (or the client inside a window manager's frame)
        // with XdndAware, following XdndProxy.
        private (IntPtr Window, int Version) FindTarget(int rootX, int rootY)
        {
            IntPtr current = connection.Root;
            for (int depth = 0; depth < 8; depth++)
            {
                Xlib.XTranslateCoordinates(_display, connection.Root, current, rootX, rootY, out _, out _, out IntPtr child);
                if (child == IntPtr.Zero)
                {
                    return (IntPtr.Zero, 0);
                }

                if (connection.GetWindowProperty(child, atoms["XdndAware"], Xlib.XA_ATOM) is { Length: > 0 } aware)
                {
                    IntPtr target = child;
                    if (connection.GetWindowProperty(child, atoms["XdndProxy"], Xlib.XA_WINDOW) is { Length: > 0 } proxy && proxy[0] != 0)
                    {
                        target = (IntPtr)proxy[0];
                    }

                    return (target, (int)aware[0]);
                }

                current = child;
            }

            return (IntPtr.Zero, 0);
        }
    }
}
