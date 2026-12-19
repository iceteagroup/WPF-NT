// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>What a double click on a window's title bar does (System Settings, Desktop &amp; Dock).</summary>
internal enum MacCaptionDoubleClick
{
    /// <summary>Zoom (the default; the setting's "Zoom", stored as "Maximize"; "Fill" zooms too).</summary>
    Zoom,

    /// <summary>Minimize into the Dock.</summary>
    Minimize,

    /// <summary>Do nothing.</summary>
    None,
}

/// <summary>What a left press on a window with custom chrome does.</summary>
internal enum MacChromePress
{
    /// <summary>WPF gets the press (client area, elements with <c>IsHitTestVisibleInChrome</c>).</summary>
    Wpf,

    /// <summary>
    /// The window follows the pointer until the button is released (<see cref="MacWindowChrome.DragOrigin"/>).
    /// </summary>
    Drag,

    /// <summary>The window zooms or, zoomed, goes back to its size (a double click on the caption).</summary>
    Zoom,

    /// <summary>The window minimizes (a double click on the caption, with that system setting).</summary>
    Minimize,

    /// <summary>Nothing happens and WPF does not get the press (a double click with "Do Nothing").</summary>
    Ignore,
}

/// <summary>How an <c>NSWindow</c> looks for its WPF window (style mask and title bar).</summary>
/// <param name="Mask">The <c>NSWindowStyleMask</c>.</param>
/// <param name="TransparentTitlebar">Whether the title bar is transparent with its title hidden (WPF draws it).</param>
/// <param name="HideButtons">Whether the close, minimize and zoom buttons are hidden.</param>
internal readonly record struct MacWindowStyle(nuint Mask, bool TransparentTitlebar, bool HideButtons)
{
    /// <summary>Gets whether the window has a title bar (zoom is AppKit's; a borderless window maximizes to full screen).</summary>
    public bool Titled => (Mask & AppKit.NSWindowStyleMaskTitled) != 0;
}

/// <summary>Where the close, minimize and zoom buttons go in a caption taller than AppKit's title bar.</summary>
/// <param name="ContainerHeight">The height of the title bar's container view (points).</param>
/// <param name="ButtonY">The buttons' vertical origin in it.</param>
/// <param name="XShift">How far the buttons move right, so their margin grows with the caption.</param>
internal readonly record struct MacWindowButtonLayout(double ContainerHeight, double ButtonY, double XShift);

/// <summary>
/// <c>WindowChrome</c> on the native macOS backend (pure logic). A window with custom chrome becomes a full-size-content
/// window: its content view, where WPF draws, covers the title bar, which is transparent and without its title; the
/// close, minimize and zoom buttons stay unless the WPF window has no system frame (<c>WindowStyle.None</c>) or the chrome
/// does not use the system's caption buttons (<c>UseAeroCaptionButtons="False"</c>). A press on what WPF reports as the
/// caption moves the window with the pointer (the backend's own tracking loop, as <c>Window.DragMove</c>); a double
/// click there zooms, minimizes or does nothing as the system setting says.
/// AppKit resizes from the window's edges itself; inside the window, WPF's resize border gets no special treatment (AppKit
/// has no call that starts a resize), except along the top, which is part of the title bar and drags the window. A
/// transparent window (<c>AllowsTransparency</c>) stays borderless: its caption is dragged the same way.
/// </summary>
internal static class MacWindowChrome
{
    /// <summary>AppKit's <c>NSWindowStyleMaskFullSizeContentView</c>.</summary>
    internal const nuint NSWindowStyleMaskFullSizeContentView = 1 << 15;

    /// <summary>
    /// The style of a window: popups are non-activating borderless panels; a window without a system frame
    /// (<c>WindowStyle.None</c>) is borderless (minimizable); others are titled, closable, minimizable, resizable as WPF
    /// asks. Custom chrome makes a window titled with a full-size content view and a transparent title bar, but for a
    /// transparent window, which stays borderless.
    /// </summary>
    internal static MacWindowStyle Style(bool popup, bool decorated, bool transparent, bool resizable, bool utility, bool chrome, bool systemButtons)
    {
        if (popup)
        {
            return new MacWindowStyle(AppKit.NSWindowStyleMaskBorderless | AppKit.NSWindowStyleMaskNonactivatingPanel, false, false);
        }

        bool titled = chrome ? !transparent : decorated;
        if (!titled)
        {
            return new MacWindowStyle(AppKit.NSWindowStyleMaskBorderless | AppKit.NSWindowStyleMaskMiniaturizable, false, false);
        }

        nuint mask = AppKit.NSWindowStyleMaskTitled | AppKit.NSWindowStyleMaskClosable | AppKit.NSWindowStyleMaskMiniaturizable;
        if (resizable)
        {
            mask |= AppKit.NSWindowStyleMaskResizable;
        }

        if (utility)
        {
            mask |= AppKit.NSWindowStyleMaskUtilityWindow;
        }

        if (!chrome)
        {
            return new MacWindowStyle(mask, false, false);
        }

        return new MacWindowStyle(mask | NSWindowStyleMaskFullSizeContentView, true, !decorated || !systemButtons);
    }

    /// <summary>
    /// The system setting for a double click on a title bar: <c>AppleActionOnDoubleClick</c> ("Maximize" is Zoom,
    /// "Minimize", "None"; macOS 15's "Fill" zooms), else the older <c>AppleMiniaturizeOnDoubleClick</c>, else Zoom.
    /// </summary>
    internal static MacCaptionDoubleClick DoubleClickAction(string? actionOnDoubleClick, bool? miniaturizeOnDoubleClick)
    {
        return actionOnDoubleClick?.Trim() switch
        {
            { } a when a.Equals("Minimize", StringComparison.OrdinalIgnoreCase) => MacCaptionDoubleClick.Minimize,
            { } a when a.Equals("None", StringComparison.OrdinalIgnoreCase) => MacCaptionDoubleClick.None,
            { Length: > 0 } => MacCaptionDoubleClick.Zoom,
            _ => miniaturizeOnDoubleClick == true ? MacCaptionDoubleClick.Minimize : MacCaptionDoubleClick.Zoom,
        };
    }

    /// <summary>
    /// What a left press does where WPF's hit test says <paramref name="hit"/>: the caption (and the top resize border,
    /// which on macOS is part of the title bar) drags the window, a double click there does the system's action
    /// (zoom only for a resizable window, minimize only for a minimizable one); everything else is WPF's, the side and
    /// bottom resize borders included (AppKit resizes from the window's edge before WPF sees the press).
    /// </summary>
    internal static MacChromePress Press(PlatformHitTest hit, int clicks, MacCaptionDoubleClick doubleClick, bool resizable, bool minimizable)
    {
        if (hit is not (PlatformHitTest.Caption or PlatformHitTest.Top or PlatformHitTest.TopLeft or PlatformHitTest.TopRight))
        {
            return MacChromePress.Wpf;
        }

        if (clicks < 2)
        {
            return MacChromePress.Drag;
        }

        return doubleClick switch
        {
            MacCaptionDoubleClick.Zoom when resizable => MacChromePress.Zoom,
            MacCaptionDoubleClick.Minimize when minimizable => MacChromePress.Minimize,
            _ => MacChromePress.Ignore,
        };
    }

    /// <summary>
    /// Where the close, minimize and zoom buttons go for a caption of <paramref name="captionHeight"/> points: centered
    /// in it, their left margin grown by as much as they moved down (at most 14 points, a unified toolbar's); null when
    /// the caption is not taller than AppKit's title bar (the buttons stay where AppKit puts them).
    /// </summary>
    internal static MacWindowButtonLayout? ButtonLayout(double titlebarHeight, double captionHeight, double buttonHeight)
    {
        if (titlebarHeight <= 0 || buttonHeight <= 0 || double.IsNaN(captionHeight) || captionHeight <= titlebarHeight + 0.5)
        {
            return null;
        }

        double height = Math.Min(captionHeight, 200);
        return new MacWindowButtonLayout(height, Math.Round((height - buttonHeight) / 2), Math.Min(14, Math.Round((height - titlebarHeight) / 2)));
    }

    /// <summary>
    /// Where a window moved by its caption (or <c>Window.DragMove</c>) goes, in Cocoa screen coordinates (bottom-left
    /// origin, points): its frame origin when the press began moved by as much as the pointer moved since
    /// (<paramref name="startPointer"/> to <paramref name="pointer"/>, both on the screen). The window's top stays below
    /// the menu bar (<paramref name="visibleTop"/>, the top of the work area of the screen under the pointer; NaN when the
    /// pointer is on no screen), as AppKit keeps a title bar reachable; a window that began higher stays as high as it
    /// was.
    /// </summary>
    internal static NSPoint DragOrigin(NSPoint startOrigin, NSPoint startPointer, NSPoint pointer, double height, double visibleTop)
    {
        double x = startOrigin.X + (pointer.X - startPointer.X);
        double y = startOrigin.Y + (pointer.Y - startPointer.Y);

        // A window already above that line (placed there by the application) does not jump down.
        double top = double.IsNaN(visibleTop) ? double.NaN : Math.Max(visibleTop, startOrigin.Y + height);
        if (y + height > top)
        {
            y = top - height;
        }

        return new NSPoint(x, y);
    }
}
