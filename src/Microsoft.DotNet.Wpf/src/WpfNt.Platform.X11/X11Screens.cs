// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfNt.Platform.X11;

/// <summary>
/// The monitors of the X screen (RandR 1.5 monitors, else the whole screen), with work areas from the window
/// manager's <c>_NET_WORKAREA</c> (one rectangle for the whole desktop, which is cut to each monitor) and the
/// user-interface scale. Re-read when RandR reports a change or the work area property changes.
/// </summary>
internal sealed class X11Screens : IScreens
{
    private readonly Func<IReadOnlyList<Screen>> _read;
    private IReadOnlyList<Screen>? _screens;

    internal X11Screens(Func<IReadOnlyList<Screen>> read) => _read = read;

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

    /// <summary>Forgets the screens (a RandR or work area change) and raises <see cref="Changed"/>.</summary>
    internal void Invalidate()
    {
        _screens = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Builds the screens from monitor rectangles: the primary monitor first (the first one when none is primary),
    /// each work area the intersection of the desktop's work area with the monitor (the monitor itself when they do
    /// not intersect, or there is no work area). Window managers publish one work area for all monitors: panels on
    /// one monitor shrink it for all of them, so a monitor whose cut is much smaller than it keeps its bounds.
    /// </summary>
    internal static IReadOnlyList<Screen> Build(IReadOnlyList<(PixelRect Bounds, bool Primary)> monitors, PixelRect? workArea, double scale) =>
        Build(monitors, workArea, null, scale);

    /// <summary>
    /// As <see cref="Build(IReadOnlyList{ValueTuple{PixelRect, bool}}, PixelRect?, double)"/>, with the window manager's
    /// work areas per monitor when it publishes them (<c>_GTK_WORKAREAS_D</c>n: Mutter, KWin; a panel on one monitor
    /// does not shrink the others): each monitor takes the one that covers most of it, cut to it.
    /// </summary>
    internal static IReadOnlyList<Screen> Build(IReadOnlyList<(PixelRect Bounds, bool Primary)> monitors, PixelRect? workArea, IReadOnlyList<PixelRect>? monitorWorkAreas, double scale)
    {
        if (monitors.Count == 0)
        {
            return [];
        }

        int primary = 0;
        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].Primary)
            {
                primary = i;
                break;
            }
        }

        var screens = new List<Screen>(monitors.Count);
        for (int i = 0; i < monitors.Count; i++)
        {
            PixelRect bounds = monitors[i].Bounds;
            PixelRect work = bounds;
            PixelRect? best = null;
            long bestArea = 0;
            foreach (PixelRect candidate in monitorWorkAreas ?? [])
            {
                if (Intersect(bounds, candidate) is { } part && (long)part.Width * part.Height > bestArea)
                {
                    best = part;
                    bestArea = (long)part.Width * part.Height;
                }
            }

            if (best is { } own)
            {
                work = own;
            }
            else if (workArea is { } area && Intersect(bounds, area) is { } cut && (long)cut.Width * cut.Height * 2 >= (long)bounds.Width * bounds.Height)
            {
                work = cut;
            }

            screens.Add(new Screen(bounds, work, scale, i == primary));
        }

        return screens.OrderByDescending(s => s.IsPrimary).ToArray();
    }

    /// <summary>
    /// Whether Xinerama's heads describe the screen better than RandR's monitors (pure logic): more of them (RandR of a
    /// Xinerama server, such as Xephyr with several screens, reports the first one only).
    /// </summary>
    internal static bool PreferHeads(IReadOnlyList<(PixelRect Bounds, bool Primary)> monitors, IReadOnlyList<PixelRect> heads) =>
        heads.Count > 1 && heads.Count > monitors.Count;

    /// <summary>The intersection of two rectangles, or null when they do not overlap.</summary>
    internal static PixelRect? Intersect(PixelRect a, PixelRect b)
    {
        int left = Math.Max(a.X, b.X), top = Math.Max(a.Y, b.Y);
        int right = Math.Min(a.X + a.Width, b.X + b.Width), bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return right > left && bottom > top ? new PixelRect(left, top, right - left, bottom - top) : null;
    }
}
