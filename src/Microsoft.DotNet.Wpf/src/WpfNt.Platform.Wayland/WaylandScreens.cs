// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.Wayland.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Wayland;

/// <summary>
/// A monitor (<c>wl_output</c>): its mode in pixels, its integer scale, and with xdg-output its place and size in the
/// compositor's logical space (fractional scales are the ratio of the mode to the logical size).
/// </summary>
internal sealed unsafe class WaylandOutput : IDisposable
{
    private readonly WaylandConnection _connection;
    private WlObject? _xdgOutput;

    internal WaylandOutput(WaylandConnection connection, uint globalName)
    {
        _connection = connection;
        GlobalName = globalName;
    }

    internal uint GlobalName { get; }

    internal WlObject? Proxy { get; set; }

    internal string? Name { get; private set; }

    /// <summary>Gets the current mode's size in pixels.</summary>
    internal PixelSize ModeSize { get; private set; }

    /// <summary>Gets the output's integer scale (<c>wl_output.scale</c>).</summary>
    internal int IntegerScale { get; private set; } = 1;

    /// <summary>Gets the position in the compositor's logical space (xdg-output; else the geometry event's).</summary>
    internal PixelPoint LogicalPosition { get; private set; }

    /// <summary>Gets the size in logical units (xdg-output), or empty.</summary>
    internal PixelSize LogicalSize { get; private set; }

    /// <summary>Gets the user-interface scale of the output: mode / logical size with xdg-output, else the integer scale.</summary>
    internal double Scale => ScaleOf(ModeSize, LogicalSize, IntegerScale);

    /// <summary>The scale of an output (pure logic): its pixels per logical unit, in steps of 1/120 as fractional-scale has them.</summary>
    internal static double ScaleOf(PixelSize mode, PixelSize logical, int integerScale)
    {
        if (logical.Width > 0 && mode.Width > 0)
        {
            // A rotated output's mode is not rotated: compare the larger sides.
            double ratio = (double)Math.Max(mode.Width, mode.Height) / Math.Max(logical.Width, logical.Height);
            return Math.Max(1.0 / 120, Math.Round(ratio * 120) / 120);
        }

        return Math.Max(1, integerScale);
    }

    /// <summary>Gets the output's bounds in logical units.</summary>
    internal PixelRect LogicalBounds
    {
        get
        {
            double scale = Math.Max(1, IntegerScale);
            PixelSize size = LogicalSize.Width > 0 ? LogicalSize : new PixelSize((int)Math.Round(ModeSize.Width / scale), (int)Math.Round(ModeSize.Height / scale));
            return new PixelRect(LogicalPosition.X, LogicalPosition.Y, size.Width, size.Height);
        }
    }

    internal void AttachXdgOutput(WlObject manager)
    {
        if (_xdgOutput is null && Proxy is not null)
        {
            _xdgOutput = manager.Create(Op.XdgOutputManagerGetXdgOutput, "zxdg_output_v1", [WlArgument.NewId, WlArgument.Object(Proxy)], OnXdgOutputEvent);
        }
    }

    internal void OnEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // geometry(x, y, physical_width, physical_height, subpixel, make, model, transform)
                if (_xdgOutput is null)
                {
                    LogicalPosition = new PixelPoint(args[0].I, args[1].I);
                }

                break;
            case 1: // mode(flags, width, height, refresh)
                if ((args[0].U & 1) != 0)
                {
                    ModeSize = new PixelSize(args[1].I, args[2].I);
                }

                break;
            case 2: // done
                _connection.Platform.InvalidateScreens();
                break;
            case 3: // scale
                IntegerScale = Math.Max(1, args[0].I);
                break;
            case 4: // name
                Name = args[0].String;
                break;
        }
    }

    private void OnXdgOutputEvent(uint opcode, WlArgument* args)
    {
        switch (opcode)
        {
            case 0: // logical_position
                LogicalPosition = new PixelPoint(args[0].I, args[1].I);
                break;
            case 1: // logical_size
                LogicalSize = new PixelSize(args[0].I, args[1].I);
                break;
            case 2: // done (deprecated since version 3: wl_output.done follows)
                _connection.Platform.InvalidateScreens();
                break;
        }
    }

    public void Dispose()
    {
        _xdgOutput?.Destroy(Op.XdgOutputDestroy);
        _xdgOutput = null;
        if (Proxy is { } proxy)
        {
            if (proxy.Version >= 3)
            {
                proxy.Destroy(Op.OutputRelease);
            }
            else
            {
                proxy.Destroy(null);
            }
        }

        Proxy = null;
    }
}

/// <summary>
/// The screens of a Wayland session: one per output, in WPF NT's device pixels (the output's logical bounds times its
/// scale). Wayland tells clients neither the work area (panels and docks) nor which output is primary: the work area
/// is the whole output and the first output announced is the primary one. Without outputs (yet) one 1920x1080 screen.
/// </summary>
internal sealed class WaylandScreens : IScreens
{
    private readonly Func<IReadOnlyList<Screen>> _read;
    private IReadOnlyList<Screen>? _screens;

    internal WaylandScreens(Func<IReadOnlyList<Screen>> read) => _read = read;

    public IReadOnlyList<Screen> All
    {
        get
        {
            IReadOnlyList<Screen>? screens = _screens;
            if (screens is null)
            {
                screens = _read();
                _screens = screens;
            }

            return screens;
        }
    }

    public event EventHandler? Changed;

    /// <summary>Forgets the screens (an output changed) and raises <see cref="Changed"/>.</summary>
    internal void Invalidate()
    {
        _screens = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The screens of outputs given by their logical bounds and scales (pure logic): the first is the primary.</summary>
    internal static IReadOnlyList<Screen> Build(IReadOnlyList<(PixelRect LogicalBounds, double Scale)> outputs)
    {
        var screens = new List<Screen>();
        for (int i = 0; i < outputs.Count; i++)
        {
            (PixelRect logical, double scale) = outputs[i];
            var bounds = new PixelRect(
                (int)Math.Round(logical.X * scale),
                (int)Math.Round(logical.Y * scale),
                (int)Math.Round(logical.Width * scale),
                (int)Math.Round(logical.Height * scale));
            screens.Add(new Screen(bounds, bounds, scale, IsPrimary: i == 0));
        }

        if (screens.Count == 0)
        {
            screens.Add(new Screen(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1080), 1.0, IsPrimary: true));
        }

        return screens;
    }
}
