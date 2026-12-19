// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using WpfNt.Windows.Input;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// A touch-first backend's pan target (<see cref="TouchScrollTarget"/>: the scroll chain under the finger, with the
/// overscroll at its ends) for the core recognizer (<see cref="TouchGestures"/>, docs/TOUCH.md).
/// </summary>
internal sealed class TouchPanTarget(TouchScrollTarget target) : ITouchPanTarget
{
    /// <summary>Gets the scroll target.</summary>
    internal TouchScrollTarget Target => target;

    /// <inheritdoc/>
    public double Deceleration => target.Deceleration;

    /// <inheritdoc/>
    public bool SpringsBack => target.SpringsBack;

    /// <inheritdoc/>
    public void Begin(double dx, double dy) => target.Begin(dx, dy);

    /// <inheritdoc/>
    public bool ScrollBy(double dx, double dy) => target.ScrollBy(dx, dy);

    /// <inheritdoc/>
    public void End() => target.End();

    /// <inheritdoc/>
    public string Describe() => target.Describe();

    /// <summary>The pan target at a point of a window's root (logical units), or null.</summary>
    internal static ITouchPanTarget? Find(System.Windows.Media.Visual root, System.Windows.Point point, double scale, System.Action<int>? wheel) =>
        TouchScrollTarget.Find(root, point, scale, wheel) is { } found ? new TouchPanTarget(found) : null;
}
