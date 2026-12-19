// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using WpfNt.Platform.Mobile;
using WpfNt.Windows.Input;
using Point = System.Windows.Point;

namespace WpfNt.Platform.Browser;

/// <summary>
/// Touch screens in the page (pointer events of type "touch", every finger), through the core recognizer
/// (<see cref="TouchGestures"/>, docs/TOUCH.md): WPF touch devices per finger with manipulations, the stylus events and
/// system gestures, the first finger as the mouse (marked as touch: <c>MouseEventArgs.StylusDevice</c>), taps, long
/// presses, pans of the scroll chain under the finger (<see cref="TouchScrollTarget"/>, latched as the web platform
/// latches scrolling: <see cref="BrowserSettings.TouchScrollChaining"/>), flings and two-finger pinches. What stays here
/// is the browser backend's own: its windows and pointer routing, and the soft keyboard armed for a finger
/// (<see cref="BrowserTextInput.SetTouchTarget"/>). The fling runs on WPF's frame clock, which the page's
/// requestAnimationFrame drives. Mouse and pen are not touched by any of this (desktop behaviour).
/// </summary>
internal sealed class BrowserTouchInput : ITouchGestureHost
{
    private readonly BrowserPlatform _platform;
    private readonly TouchGestures _gestures;

    internal BrowserTouchInput(BrowserPlatform platform)
    {
        _platform = platform;
        _gestures = new TouchGestures(this);

        // A finger dragged past the end of the content pulls it, as in the browsers of phones: the recognizer ends the
        // pull when the finger is lifted (TouchScrollTarget.End) and stops a fling that reaches the end (TouchOverscroll).
        TouchOverscroll.Supported = true;
    }

    /// <summary>Gets whether a fling is running (tests and diagnostics).</summary>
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
                _gestures.Up(id, x, y, time);
                break;
            default:
                _gestures.Cancel(id, x, y, time);
                break;
        }
    }

    double ITouchGestureHost.Scale => _platform.Scale;

    object? ITouchGestureHost.WindowAt(double x, double y) => _platform.WindowAt(x, y);

    PresentationSource? ITouchGestureHost.SourceOf(object window) =>
        window is BrowserWindow { IsDisposed: false, IsEnabled: true, Client: PresentationSource source } ? source : null;

    Point ITouchGestureHost.ToClient(object window, double x, double y)
    {
        var browser = (BrowserWindow)window;
        double scale = browser.Scale > 0 ? browser.Scale : 1;
        return new Point((x - browser.ScreenPosition.X) / scale, (y - browser.ScreenPosition.Y) / scale);
    }

    double ITouchGestureHost.WindowScale(object window) => window is BrowserWindow { Scale: > 0 } browser ? browser.Scale : 1;

    // Through the platform's pointer routing (activation, capture, the window under the finger).
    void ITouchGestureHost.SendPointer(int kind, double x, double y, int button, int time, int clicks) =>
        _platform.OnTouchPointer(kind, x, y, button, time, clicks);

    void ITouchGestureHost.Leave() => _platform.TouchLeave();

    ITouchPanTarget? ITouchGestureHost.FindPan(object window, Visual root, Point client, Action<int> wheel) =>
        TouchPanTarget.Find(root, client, ((BrowserWindow)window).Scale, wheel);

    // The soft keyboard: the page opens it when this finger is lifted, inside the user's gesture, if it is on something
    // that takes text (wpf-nt.js, setTouchTarget).
    void ITouchGestureHost.FingerDown(int id, object? window, Visual? root, Point client) =>
        BrowserTextInput.SetTouchTarget(id, root is null ? null : BrowserTextInput.EditableAt(root, client));

    bool ITouchGestureHost.ReportUnhandled(Exception e) => BrowserApplication.ReportUnhandled(e);

    bool ITouchGestureHost.TraceEnabled => BrowserPlatform.TraceEnabled;

    void ITouchGestureHost.Trace(string text) => BrowserPlatform.Trace(text);
}
