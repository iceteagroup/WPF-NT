// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using WpfNt.Platform.Mobile;
using WpfNt.Windows.Input;
using Point = System.Windows.Point;

namespace WpfNt.Platform.Remote;

/// <summary>
/// Touch screens in the page (pointer events of type "touch", every finger), through the core recognizer
/// (<see cref="TouchGestures"/>, docs/TOUCH.md): WPF touch devices per finger with manipulations, the stylus events and
/// system gestures, the first finger as the mouse (marked as touch: <c>MouseEventArgs.StylusDevice</c>), taps, long
/// presses, pans of the scroll chain under the finger (<see cref="TouchScrollTarget"/>, latched as the web platform
/// latches scrolling: <see cref="RemoteSettings.TouchScrollChaining"/>), and two-finger pinches. What stays here is the
/// remote backend's own: its windows and pointer routing, the soft keyboard armed for a finger
/// (<see cref="RemoteTextInput.SetTouchTarget"/>), the count of touch ups the page compares with its own, and the fling,
/// which the page runs on its clock and sends as steps (<see cref="OnFlingStep"/>; docs/REMOTE.md, "Local scrolling").
/// Mouse and pen are not touched by any of this (desktop behaviour).
/// </summary>
internal sealed class RemoteTouchInput : ITouchGestureHost
{
    private readonly RemotePlatform _platform;
    private readonly TouchGestures _gestures;

    internal RemoteTouchInput(RemotePlatform platform)
    {
        _platform = platform;
        _gestures = new TouchGestures(this);

        // A finger dragged past the end of the content pulls it, as in the browsers of phones: the recognizer ends the
        // pull when the finger is lifted (TouchScrollTarget.End) and stops a fling that reaches the end (TouchOverscroll).
        TouchOverscroll.Supported = true;
    }

    /// <summary>
    /// Gets the touch ups (lifts and cancels of every finger) applied so far. The page counts those it sent: the server's
    /// keyboard calls carry this, so that the page knows a close decided before the server saw the tap that opened the
    /// keyboard (wpf-nt.js, setKeyboard). One count for the process (one remote platform).
    /// </summary>
    internal static int TouchUps { get; private set; }

    /// <summary>Gets whether a fling is running: the page's fling steps are applied (tests and diagnostics).</summary>
    internal bool IsFlinging => _gestures.IsFlinging;

    /// <summary>A finger event of the page: kind 1 down, 0 move, 2 up, 3 cancel; device pixels of the page; the event's time (ms).</summary>
    internal void OnTouch(int kind, int id, double x, double y, bool primary, int time)
    {
        switch (kind)
        {
            case 1:
                _gestures.Down(id, x, y, time);
                break;
            case 0:
                _gestures.Move(id, x, y, time);
                break;
            case 2:
                TouchUps++;
                _gestures.Up(id, x, y, time);
                break;
            default:
                TouchUps++;
                _gestures.Cancel(id, x, y, time);
                break;
        }
    }

    /// <summary>
    /// A step of the page's fling, (dx, dy) device pixels of the page in the finger's direction (the page runs
    /// <see cref="WpfNt.Platform.Input.TouchFling"/> from the lift and sends what each animation frame moves).
    /// </summary>
    internal void OnFlingStep(int pointer, double dx, double dy) => _gestures.FlingStep(pointer, dx, dy);

    double ITouchGestureHost.Scale => _platform.Scale;

    object? ITouchGestureHost.WindowAt(double x, double y) => _platform.WindowAt(x, y);

    PresentationSource? ITouchGestureHost.SourceOf(object window) =>
        window is RemoteWindow { IsDisposed: false, IsEnabled: true, Client: PresentationSource source } ? source : null;

    Point ITouchGestureHost.ToClient(object window, double x, double y)
    {
        var remote = (RemoteWindow)window;
        double scale = remote.Scale > 0 ? remote.Scale : 1;
        return new Point((x - remote.ScreenPosition.X) / scale, (y - remote.ScreenPosition.Y) / scale);
    }

    double ITouchGestureHost.WindowScale(object window) => window is RemoteWindow { Scale: > 0 } remote ? remote.Scale : 1;

    // Through the platform's pointer routing (activation, capture, the window under the finger).
    void ITouchGestureHost.SendPointer(int kind, double x, double y, int button, int time, int clicks) =>
        _platform.OnTouchPointer(kind, x, y, button, time, clicks);

    void ITouchGestureHost.Leave() => _platform.TouchLeave();

    ITouchPanTarget? ITouchGestureHost.FindPan(object window, Visual root, Point client, Action<int> wheel) =>
        TouchPanTarget.Find(root, client, ((RemoteWindow)window).Scale, wheel);

    // The soft keyboard: the page opens it when this finger is lifted, inside the user's gesture, if it is on something
    // that takes text (wpf-nt.js, setTouchTarget).
    void ITouchGestureHost.FingerDown(int id, object? window, Visual? root, Point client) =>
        RemoteTextInput.SetTouchTarget(id, root is null ? null : RemoteTextInput.EditableAt(root, client));

    bool ITouchGestureHost.ExternalFling => true;

    bool ITouchGestureHost.ReportUnhandled(Exception e) => Remote.ReportUnhandled(e);

    bool ITouchGestureHost.TraceEnabled => RemotePlatform.TraceEnabled;

    void ITouchGestureHost.Trace(string text) => RemotePlatform.Trace(text);
}
