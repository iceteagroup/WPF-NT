// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace WpfNt.Platform.Windowing;

/// <summary>
/// A top-level window's custom chrome (WPF's <c>WindowChrome</c>): WPF draws the title bar and frame in the client
/// area, which then covers the whole window; the platform asks <see cref="IPlatformWindowClient.HitTest"/> what is
/// under the pointer (caption, resize border, maximize button or client), so moving, resizing, snapping and the system
/// menu stay the system's. Thicknesses are in logical units (1/96 inch).
/// </summary>
public sealed class PlatformWindowChrome
{
    /// <summary>Gets or sets how far the system's glass frame extends into the client area (DWM), left.</summary>
    public double GlassLeft { get; set; }

    /// <summary>Gets or sets how far the system's glass frame extends into the client area, top.</summary>
    public double GlassTop { get; set; }

    /// <summary>Gets or sets how far the system's glass frame extends into the client area, right.</summary>
    public double GlassRight { get; set; }

    /// <summary>Gets or sets how far the system's glass frame extends into the client area, bottom.</summary>
    public double GlassBottom { get; set; }

    /// <summary>Gets or sets whether the glass covers the whole window (a negative <c>GlassFrameThickness</c>).</summary>
    public bool SheetOfGlass { get; set; }

    /// <summary>
    /// Gets or sets the edges where the system keeps its resize border outside the client area (WPF's
    /// <c>NonClientFrameEdges</c>).
    /// </summary>
    public PlatformFrameEdges NonClientFrameEdges { get; set; }

    /// <summary>
    /// Gets or sets the caption's height (WPF's <c>CaptionHeight</c>, logical units): WPF hit-tests it; the macOS backend
    /// centers its close, minimize and zoom buttons in it.
    /// </summary>
    public double CaptionHeight { get; set; }

    /// <summary>
    /// Gets or sets whether the system's caption buttons stay visible over the custom chrome where the platform has
    /// them in the title bar (macOS: close, minimize and zoom). True unless the WPF window has no system frame
    /// (<c>WindowStyle.None</c>) or its chrome does not use them (<c>UseAeroCaptionButtons="False"</c>).
    /// </summary>
    public bool UseSystemCaptionButtons { get; set; } = true;

    /// <summary>Gets whether any glass is asked for.</summary>
    public bool HasGlass => SheetOfGlass || GlassLeft > 0 || GlassTop > 0 || GlassRight > 0 || GlassBottom > 0;
}

/// <summary>Edges of a window (WPF's <c>NonClientFrameEdges</c>).</summary>
[System.Flags]
public enum PlatformFrameEdges
{
    /// <summary>No edge.</summary>
    None = 0,

    /// <summary>The left edge.</summary>
    Left = 1,

    /// <summary>The top edge.</summary>
    Top = 2,

    /// <summary>The right edge.</summary>
    Right = 4,

    /// <summary>The bottom edge.</summary>
    Bottom = 8,
}

/// <summary>What is under a point of a window with custom chrome (Win32's <c>HT*</c> values).</summary>
public enum PlatformHitTest
{
    /// <summary>The client area: WPF gets the pointer input.</summary>
    Client,

    /// <summary>The title bar: dragging moves the window, a double click maximizes it.</summary>
    Caption,

    /// <summary>The left resize border.</summary>
    Left,

    /// <summary>The top resize border.</summary>
    Top,

    /// <summary>The right resize border.</summary>
    Right,

    /// <summary>The bottom resize border.</summary>
    Bottom,

    /// <summary>The top-left resize corner.</summary>
    TopLeft,

    /// <summary>The top-right resize corner.</summary>
    TopRight,

    /// <summary>The bottom-left resize corner.</summary>
    BottomLeft,

    /// <summary>The bottom-right resize corner.</summary>
    BottomRight,

    /// <summary>
    /// A maximize (or restore) button drawn by WPF: the pointer input still reaches WPF, and the system knows the button
    /// is there (Windows 11 shows its snap layouts while the pointer rests on it).
    /// </summary>
    MaximizeButton,

    /// <summary>Nothing: the point is transparent to the pointer.</summary>
    Nowhere,
}
