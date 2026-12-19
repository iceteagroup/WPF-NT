// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfNt.Platform.Android;

/// <summary>
/// A finger as a WPF touch device (one per pointer, while it is down): it raises WPF's touch events (TouchDown,
/// TouchMove, TouchUp, with their preview events and capture), and WPF promotes them to manipulations on elements with
/// <c>IsManipulationEnabled</c> (ManipulationStarting/Started/Delta/Completed, pinch scale and rotation from two
/// fingers, inertia). Positions are kept in the logical coordinates of the window's root.
/// </summary>
internal sealed class AndroidTouchDevice : TouchDevice
{
    private Point _position;
    private TouchAction _action;

    internal AndroidTouchDevice(int id, AndroidWindow window)
        : base(id)
    {
        Window = window;
    }

    /// <summary>Gets the window the finger went down on (its events stay with it).</summary>
    internal AndroidWindow Window { get; }

    /// <summary>The finger went down at a point of the window's client area (logical units); returns whether a TouchDown handler handled it.</summary>
    internal bool Down(Point position)
    {
        if (Window.Client is not PresentationSource source || source.IsDisposed)
        {
            return false;
        }

        _position = position;
        _action = TouchAction.Down;
        SetActiveSource(source);
        Activate();
        return ReportDown();
    }

    internal bool Move(Point position)
    {
        if (!IsActive || position == _position)
        {
            return false;
        }

        _position = position;
        _action = TouchAction.Move;
        return ReportMove();
    }

    internal bool Up(Point position)
    {
        if (!IsActive)
        {
            return false;
        }

        _position = position;
        _action = TouchAction.Up;
        bool handled = ReportUp();
        if (IsActive)
        {
            Deactivate();
        }

        return handled;
    }

    /// <summary>Gets whether the touch is captured to an element that manipulates it (the touch is not a mouse then).</summary>
    internal bool IsManipulating => Captured is UIElement { IsManipulationEnabled: true };

    public override TouchPoint GetTouchPoint(IInputElement relativeTo)
    {
        Point point = _position;
        if (relativeTo is not null && ActiveSource?.RootVisual is Visual root)
        {
            Visual? target = relativeTo as Visual;
            if (target is null && relativeTo is DependencyObject d)
            {
                // A content element: the visual that contains it.
                for (DependencyObject? parent = d; parent is not null && target is null; parent = LogicalTreeHelper.GetParent(parent))
                {
                    target = parent as Visual;
                }
            }

            if (target is not null && target != root && root.IsAncestorOf(target) && root.TransformToDescendant(target) is { } transform)
            {
                point = transform.Transform(point);
            }
        }

        return new TouchPoint(this, point, new Rect(point, new Size(1, 1)), _action);
    }

    public override TouchPointCollection GetIntermediateTouchPoints(IInputElement relativeTo) => new();
}
