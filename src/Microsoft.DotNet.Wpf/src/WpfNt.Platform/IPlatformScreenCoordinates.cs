// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;

namespace WpfNt.Platform;

/// <summary>
/// A platform whose screen coordinates for System.Drawing (SDM: <c>Graphics.CopyFromScreen</c>) differ from WPF NT's.
/// WPF NT's screen coordinates are the device pixels of <see cref="IScreens"/> (<c>Visual.PointToScreen</c>,
/// <c>PointFromScreen</c>); SDM's are the window system's: the same physical pixels on Windows and X11 (no mapping
/// there), but points on macOS, where WPF NT's device pixels are points times the backing scale of each screen. The
/// platform gives the monitors, and WPF NT installs SDM's <c>ScreenCoordinateConverter</c> with them
/// (<see cref="PlatformScreenCoordinates"/>).
/// </summary>
internal interface IPlatformScreenCoordinates
{
    /// <summary>
    /// Gets the monitors: <see cref="Screen.Bounds"/> in WPF NT's screen coordinates, and as <see cref="Screen.Scale"/>
    /// the number of WPF NT's units per unit of SDM's screen coordinates on that monitor (SDM's coordinates are WPF NT's
    /// divided by it); null when both are the same.
    /// </summary>
    IReadOnlyList<Screen>? ScreenCoordinates { get; }
}
