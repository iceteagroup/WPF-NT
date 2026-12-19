// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// The seat's pen tablets (tablet-unstable-v2, <c>zwp_tablet_seat_v2</c>): each tool the compositor announces (a pen,
/// its eraser end, a brush, ...) reports proximity, the tip going down and up, motion, pressure, tilt and its buttons
/// in frames, delivered to the window under it as <see cref="PenEvent"/>s (<see cref="IPlatformWindowClient.OnPen"/>:
/// WPF's stylus events, promoted to the mouse). Tablets and pads are tracked so they can be released; pad buttons,
/// rings and strips are not WPF input and are ignored.
/// </summary>
internal sealed unsafe class WaylandTablets : IDisposable
{
    private readonly WaylandConnection _connection;
    private readonly WaylandSeat _seat;
    private readonly List<WlObject> _tablets = new();
    private readonly List<WaylandTabletTool> _tools = new();
    private readonly List<(WlObject Pad, List<WlObject> Parts)> _pads = new();
    private WlObject? _tabletSeat;

    internal WaylandTablets(WaylandConnection connection, WaylandSeat seat, WlObject manager, WlObject wlSeat)
    {
        _connection = connection;
        _seat = seat;
        _tabletSeat = manager.Create(Op.TabletManagerGetTabletSeat, "zwp_tablet_seat_v2", [WlArgument.NewId, WlArgument.Object(wlSeat)], OnTabletSeatEvent);
    }

    /// <summary>Gets the tools the compositor announced (for tests and traces).</summary>
    internal IReadOnlyList<WaylandTabletTool> Tools => _tools;

    /// <summary>Gets the number of tablets the compositor announced.</summary>
    internal int TabletCount => _tablets.Count;

    private void OnTabletSeatEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // tablet_added(id)
            {
                WlObject? tablet = null;
                tablet = WlObject.Wrap(args[0].P, "zwp_tablet_v2", (op, _) =>
                {
                    if (op == 4 && tablet is not null)
                    {
                        // removed
                        _tablets.Remove(tablet);
                        tablet.Destroy(Op.TabletDestroy);
                    }
                });
                if (tablet is not null)
                {
                    _tablets.Add(tablet);
                    WaylandPlatform.Log("tablet added");
                }

                break;
            }

            case 1: // tool_added(id)
            {
                var tool = new WaylandTabletTool(_connection, _seat);
                tool.Proxy = WlObject.Wrap(args[0].P, "zwp_tablet_tool_v2", tool.OnEvent);
                tool.Removed = () => _tools.Remove(tool);
                _tools.Add(tool);
                break;
            }

            case 2: // pad_added(id): its groups, rings and strips are kept only to be released.
            {
                var parts = new List<WlObject>();
                WlObject? pad = null;
                pad = WlObject.Wrap(args[0].P, "zwp_tablet_pad_v2", (op, a) =>
                {
                    if (op == 0 && WlObject.Wrap(a[0].P, "zwp_tablet_pad_group_v2", (gop, ga) =>
                        {
                            // ring(id), strip(id)
                            if ((gop == 1 || gop == 2) && WlObject.Wrap(ga[0].P, gop == 1 ? "zwp_tablet_pad_ring_v2" : "zwp_tablet_pad_strip_v2") is { } part)
                            {
                                parts.Add(part);
                            }
                        }) is { } group)
                    {
                        parts.Add(group);
                    }
                    else if (op == 7 && pad is not null)
                    {
                        // removed
                        ReleasePad(pad, parts);
                    }
                });
                if (pad is not null)
                {
                    _pads.Add((pad, parts));
                }

                break;
            }
        }
    }

    private void ReleasePad(WlObject pad, List<WlObject> parts)
    {
        _pads.RemoveAll(p => p.Pad == pad);
        foreach (WlObject part in parts)
        {
            part.Destroy(part.InterfaceName switch
            {
                "zwp_tablet_pad_group_v2" => Op.TabletPadGroupDestroy,
                "zwp_tablet_pad_ring_v2" => Op.TabletPadRingDestroy,
                _ => Op.TabletPadStripDestroy,
            });
        }

        parts.Clear();
        pad.Destroy(Op.TabletPadDestroy);
    }

    /// <summary>A window goes away: the tools over it forget it.</summary>
    internal void Forget(WaylandWindow window)
    {
        foreach (WaylandTabletTool tool in _tools)
        {
            tool.Forget(window);
        }
    }

    public void Dispose()
    {
        foreach (WaylandTabletTool tool in _tools.ToArray())
        {
            tool.Dispose();
        }

        _tools.Clear();
        foreach ((WlObject pad, List<WlObject> parts) in _pads.ToArray())
        {
            ReleasePad(pad, parts);
        }

        foreach (WlObject tablet in _tablets)
        {
            tablet.Destroy(Op.TabletDestroy);
        }

        _tablets.Clear();
        _tabletSeat?.Destroy(Op.TabletSeatDestroy);
        _tabletSeat = null;
    }
}

/// <summary>
/// A tablet tool (<c>zwp_tablet_tool_v2</c>): its events of a frame are gathered and delivered at <c>frame</c> as pen
/// events, positions in device pixels of the window's client area. The eraser tool is WPF's inverted stylus; the
/// first and second stylus buttons are the barrel button.
/// </summary>
internal sealed unsafe class WaylandTabletTool : IDisposable
{
    internal const uint TypePen = 0x140;
    internal const uint TypeEraser = 0x141;
    private const uint BtnStylus = 0x14b;
    private const uint BtnStylus2 = 0x14c;
    private const uint BtnStylus3 = 0x149;

    private readonly WaylandConnection _connection;
    private readonly WaylandSeat? _seat;
    private readonly HashSet<uint> _buttons = new();
    private WlObject? _shapeDevice;
    private WaylandWindow? _window;
    private IntPtr _surface;
    private double _x;
    private double _y;
    private double _pressure;
    private double _tiltX;
    private double _tiltY;
    private bool _down;

    // What the current frame changed.
    private bool _enter;
    private bool _leave;
    private bool _pressed;
    private bool _released;
    private bool _changed;

    internal WaylandTabletTool(WaylandConnection connection, WaylandSeat? seat)
    {
        _connection = connection;
        _seat = seat;
    }

    internal WlObject? Proxy { get; set; }

    /// <summary>Gets or sets what to do when the compositor removes the tool.</summary>
    internal Action? Removed { get; set; }

    /// <summary>Gets the tool's type (<c>zwp_tablet_tool_v2.type</c>: pen 0x140, eraser 0x141, ...).</summary>
    internal uint Type { get; set; } = TypePen;

    /// <summary>Gets whether the tool reports pressure (else pen events carry 0.5).</summary>
    internal bool HasPressure { get; set; }

    /// <summary>Gets whether the tip is down.</summary>
    internal bool IsDown => _down;

    internal void OnEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // type(tool_type)
                Type = args[0].U;
                break;
            case 3: // capability(capability): tilt 1, pressure 2, distance 3, ...
                if (args[0].U == 2)
                {
                    HasPressure = true;
                }

                break;
            case 5: // removed
                Removed?.Invoke();
                Dispose();
                break;
            case 6: // proximity_in(serial, tablet, surface)
                ProximityIn(args[0].U, args[2].P);
                break;
            case 7: // proximity_out
                ProximityOut();
                break;
            case 8: // down(serial)
                Down(args[0].U);
                break;
            case 9: // up
                Up();
                break;
            case 10: // motion(x, y)
                Motion(Wl.FromFixed(args[0].I), Wl.FromFixed(args[1].I));
                break;
            case 11: // pressure(0..65535)
                Pressure(args[0].U);
                break;
            case 13: // tilt(x, y) in degrees
                Tilt(Wl.FromFixed(args[0].I), Wl.FromFixed(args[1].I));
                break;
            case 17: // button(serial, button, state)
                _seat?.NoteSerial(args[0].U, press: args[2].U == 1);
                Button(args[1].U, args[2].U == 1);
                break;
            case 18: // frame(time)
                Frame();
                break;
        }
    }

    /// <summary>The tool came over a surface (<c>proximity_in</c>).</summary>
    internal void ProximityIn(uint serial, IntPtr surface)
    {
        _seat?.NoteSerial(serial, press: false);
        _surface = surface;
        _window = _connection.FindWindow(surface);
        _enter = true;
        _leave = false;
        if (_window is not null && Proxy is not null && _connection.CursorShapeManager is { } manager)
        {
            // The window's cursor for the tool, as the pointer's.
            _shapeDevice ??= manager.Create(Op.CursorShapeManagerGetTabletTool, "wp_cursor_shape_device_v1", [WlArgument.NewId, WlArgument.Object(Proxy)]);
            _shapeDevice?.Send(Op.CursorShapeDeviceSetShape, [WlArgument.Uint(serial), WlArgument.Uint(WaylandCursors.Shape(_window.CursorFor(surface)))]);
        }
    }

    /// <summary>The tool left the surface's range (<c>proximity_out</c>).</summary>
    internal void ProximityOut() => _leave = true;

    /// <summary>The tip touched the tablet (<c>down</c>).</summary>
    internal void Down(uint serial)
    {
        _seat?.NoteSerial(serial, press: true);
        _down = true;
        _pressed = true;
    }

    /// <summary>The tip left the tablet (<c>up</c>).</summary>
    internal void Up()
    {
        _down = false;
        _released = true;
    }

    /// <summary>The tool moved (surface coordinates, logical units).</summary>
    internal void Motion(double x, double y)
    {
        (_x, _y) = (x, y);
        _changed = true;
    }

    /// <summary>The tip pressure (0 to 65535).</summary>
    internal void Pressure(uint value)
    {
        _pressure = Math.Clamp(value / 65535.0, 0, 1);
        HasPressure = true;
        _changed = true;
    }

    /// <summary>The tilt in degrees.</summary>
    internal void Tilt(double x, double y)
    {
        (_tiltX, _tiltY) = (Math.Clamp(x, -90, 90), Math.Clamp(y, -90, 90));
        _changed = true;
    }

    /// <summary>A button of the tool (Linux input codes: <c>BTN_STYLUS</c>, <c>BTN_STYLUS2</c>, <c>BTN_STYLUS3</c>).</summary>
    internal void Button(uint code, bool pressed)
    {
        if (pressed)
        {
            _buttons.Add(code);
        }
        else
        {
            _buttons.Remove(code);
        }

        _changed = true;
    }

    private bool Barrel => _buttons.Contains(BtnStylus) || _buttons.Contains(BtnStylus2) || _buttons.Contains(BtnStylus3);

    /// <summary>The end of a frame: its events become pen events (enter, down, move, up, leave in that order).</summary>
    internal void Frame()
    {
        WaylandWindow? window = _window;
        if (window is not null && !window.IsClosed)
        {
            if (_enter)
            {
                Deliver(window, PenEventKind.Enter);
            }

            if (_pressed)
            {
                Deliver(window, PenEventKind.Down);
            }
            else if (_changed && !_released && !_enter)
            {
                Deliver(window, PenEventKind.Move);
            }

            if (_released || (_leave && _down))
            {
                _down = false;
                Deliver(window, PenEventKind.Up);
            }

            if (_leave)
            {
                Deliver(window, PenEventKind.Leave);
            }
        }

        if (_leave)
        {
            _window = null;
            _surface = IntPtr.Zero;
            _down = false;
        }

        _enter = _leave = _pressed = _released = _changed = false;
    }

    private void Deliver(WaylandWindow window, PenEventKind kind)
    {
        (double x, double y) = window.ToDevice(_surface, _x, _y);
        double pressure = HasPressure ? _pressure : 0.5;
        window.DeliverPen(new PenEvent(kind, x, y, pressure, Type == TypeEraser, Barrel, _tiltX, _tiltY, Environment.TickCount));
    }

    /// <summary>A window goes away: the tool forgets it.</summary>
    internal void Forget(WaylandWindow window)
    {
        if (_window == window)
        {
            _window = null;
            _surface = IntPtr.Zero;
            _down = false;
        }
    }

    public void Dispose()
    {
        _shapeDevice?.Destroy(Op.CursorShapeDeviceDestroy);
        _shapeDevice = null;
        Proxy?.Destroy(Op.TabletToolDestroy);
        Proxy = null;
    }
}
