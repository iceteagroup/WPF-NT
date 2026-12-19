// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfNt.Platform;

/// <summary>The screens (monitors) of the system, in device pixels.</summary>
public interface IScreens
{
    /// <summary>Gets all screens; the primary screen first.</summary>
    IReadOnlyList<Screen> All { get; }

    /// <summary>Raised when screens are added, removed or changed (on any thread).</summary>
    event EventHandler? Changed;
}

/// <summary>A screen: bounds and work area in device pixels of the virtual desktop, and its scale factor.</summary>
public readonly record struct Screen(PixelRect Bounds, PixelRect WorkArea, double Scale, bool IsPrimary);

/// <summary>A rectangle in device pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>Gets the x coordinate just right of the rectangle.</summary>
    public int Right => X + Width;

    /// <summary>Gets the y coordinate just below the rectangle.</summary>
    public int Bottom => Y + Height;

    /// <summary>Gets the union of two rectangles.</summary>
    public PixelRect Union(PixelRect other)
    {
        int left = Math.Min(X, other.X), top = Math.Min(Y, other.Y);
        int right = Math.Max(X + Width, other.X + other.Width), bottom = Math.Max(Y + Height, other.Y + other.Height);
        return new PixelRect(left, top, right - left, bottom - top);
    }
}

/// <summary>A fixed set of screens.</summary>
public sealed class FixedScreens : IScreens
{
    /// <summary>Initializes a new instance of the <see cref="FixedScreens"/> class.</summary>
    public FixedScreens(params Screen[] screens)
    {
        if (screens.Length == 0)
        {
            throw new ArgumentException("At least one screen is required.", nameof(screens));
        }

        All = screens.OrderByDescending(s => s.IsPrimary).ToArray();
    }

    /// <inheritdoc/>
    public IReadOnlyList<Screen> All { get; }

    /// <inheritdoc/>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }
}
