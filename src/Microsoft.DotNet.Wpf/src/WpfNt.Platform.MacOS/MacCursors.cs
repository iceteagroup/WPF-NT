// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using WpfNt.Platform.MacOS.Native;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// WPF's standard cursors as <c>NSCursor</c>s. AppKit has no public busy cursor (the arrow is used) nor diagonal resize
/// cursors before macOS 15 (<c>frameResizeCursorFromPosition:inDirections:</c>; the system's private ones are used where
/// they exist, else the crosshair); <see cref="PlatformCursor.None"/> hides the cursor while it is over the window.
/// </summary>
internal static class MacCursors
{
    private static bool s_hidden;

    /// <summary>Gets the name of the <c>NSCursor</c> class method of a cursor (the first one the system has).</summary>
    internal static string[] Selectors(PlatformCursor cursor) => cursor switch
    {
        PlatformCursor.IBeam => ["IBeamCursor"],
        PlatformCursor.Hand => ["pointingHandCursor"],
        PlatformCursor.Cross => ["crosshairCursor"],
        PlatformCursor.SizeWE => ["resizeLeftRightCursor"],
        PlatformCursor.SizeNS => ["resizeUpDownCursor"],
        PlatformCursor.SizeNWSE => ["_windowResizeNorthWestSouthEastCursor", "crosshairCursor"],
        PlatformCursor.SizeNESW => ["_windowResizeNorthEastSouthWestCursor", "crosshairCursor"],
        PlatformCursor.SizeAll => ["openHandCursor"],
        PlatformCursor.No => ["operationNotAllowedCursor"],
        _ => ["arrowCursor"],
    };

    /// <summary>Sets the cursor (main thread).</summary>
    internal static void Set(PlatformCursor cursor)
    {
        nint cls = ObjC.Class("NSCursor");
        if (cursor == PlatformCursor.None)
        {
            if (!s_hidden)
            {
                s_hidden = true;
                ObjC.Send(cls, "hide");
            }

            return;
        }

        if (s_hidden)
        {
            s_hidden = false;
            ObjC.Send(cls, "unhide");
        }

        foreach (string selector in Selectors(cursor))
        {
            if (ObjC.SendBool(cls, "respondsToSelector:", ObjC.Sel(selector)))
            {
                nint value = ObjC.Send(cls, selector);
                if (value != 0)
                {
                    ObjC.Send(value, "set");
                    return;
                }
            }
        }
    }
}
