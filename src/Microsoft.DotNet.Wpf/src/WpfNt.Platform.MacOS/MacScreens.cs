// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The screens (<c>NSScreen</c>): bounds and work areas (<c>visibleFrame</c>: without the menu bar and the Dock) in
/// device pixels from the top left of the primary screen (the one with the menu bar, <c>screens[0]</c>), and each
/// screen's backing scale. Re-read when AppKit reports a change of the screen parameters.
/// </summary>
internal sealed class MacScreens : IScreens
{
    private readonly System.Threading.Lock _lock = new();
    private IReadOnlyList<Screen>? _screens;
    private double _primaryHeight;

    /// <inheritdoc/>
    public IReadOnlyList<Screen> All
    {
        get
        {
            lock (_lock)
            {
                if (_screens is null)
                {
                    Read();
                }

                return _screens!;
            }
        }
    }

    /// <summary>Gets the height of the primary screen in points (Cocoa's y axis starts at its bottom).</summary>
    internal double PrimaryHeight
    {
        get
        {
            lock (_lock)
            {
                if (_screens is null)
                {
                    Read();
                }

                return _primaryHeight;
            }
        }
    }

    /// <inheritdoc/>
    public event EventHandler? Changed;

    /// <summary>The screens changed: they are read again.</summary>
    internal void Invalidate()
    {
        lock (_lock)
        {
            _screens = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Read()
    {
        var frames = new List<(NSRect Frame, NSRect Visible, double Scale)>();
        if (ObjC.EnsureLoaded() is null)
        {
            nint pool = ObjC.PoolPush();
            try
            {
                foreach (nint screen in ObjC.ArrayItems(ObjC.Send(ObjC.Class("NSScreen"), "screens")))
                {
                    frames.Add((ObjC.SendRect(screen, "frame"), ObjC.SendRect(screen, "visibleFrame"), ObjC.SendDouble(screen, "backingScaleFactor")));
                }
            }
            finally
            {
                ObjC.PoolPop(pool);
            }
        }

        _screens = Build(frames, out _primaryHeight);
    }

    /// <summary>
    /// The screens of Cocoa frames (the primary first): pixels are points times the screen's scale, from the primary
    /// screen's top left.
    /// </summary>
    internal static IReadOnlyList<Screen> Build(IReadOnlyList<(NSRect Frame, NSRect Visible, double Scale)> frames, out double primaryHeight)
    {
        if (frames.Count == 0)
        {
            primaryHeight = 768;
            return [new Screen(new PixelRect(0, 0, 1024, 768), new PixelRect(0, 25, 1024, 743), 1.0, true)];
        }

        primaryHeight = frames[0].Frame.Height;
        var screens = new List<Screen>(frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            double scale = frames[i].Scale > 0 ? frames[i].Scale : 1.0;
            screens.Add(new Screen(
                MacInput.ToPixels(frames[i].Frame, primaryHeight, scale),
                MacInput.ToPixels(frames[i].Visible, primaryHeight, scale),
                scale,
                i == 0));
        }

        return screens;
    }
}
