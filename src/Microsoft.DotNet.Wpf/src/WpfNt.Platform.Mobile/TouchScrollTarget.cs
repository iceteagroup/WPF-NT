// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Windows.Controls;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// The scrollable area under a finger, as the touch-first backends pan it themselves (Android, iOS, the browser): the
/// press there is held back (a tap is a click, a move past the slop pans, a lift while moving flings). Shared by the
/// three backends (and the headless tests). Every scroll viewer pans, whatever its <see cref="ScrollViewer.PanningMode"/>
/// (WPF's default is <c>None</c>, which on a touch-first device would leave lists, text boxes and pages that a finger
/// cannot scroll), unless the application set it to <c>None</c>, <c>HorizontalOnly</c> or <c>VerticalOnly</c>
/// itself (<see cref="ScrollChaining.GetTouchAxes"/>). The pan is chained as the platform's own nested scrolling chains
/// it (<see cref="ScrollChain"/>, with the platform's <see cref="ScrollChaining.TouchPolicy"/>): latched in the browser
/// and on iOS (each axis is latched, when the pan starts, to the innermost element that can scroll in that direction: a
/// horizontal list in a vertical page passes vertical pans on at once, a list at its end passes the pan to the page;
/// it stays with it until the finger is lifted, the fling included), handed over on Android (what the element under
/// the finger cannot use goes to the one around it in the same pan, and a fling that reaches its end goes on there).
/// </summary>
internal abstract class TouchScrollTarget
{
    private static readonly MethodInfo? s_uiElementOnMouseWheel = typeof(UIElement).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Gets how quickly a fling of this area slows down, in logical units per square millisecond.</summary>
    internal virtual double Deceleration => WpfNt.Platform.Input.TouchFling.DefaultDeceleration;

    /// <summary>The pan starts: the finger moved this far (logical units) from where it went down (the direction locks the pan to an axis when it is clearly along it).</summary>
    internal virtual void Begin(double dx, double dy)
    {
    }

    /// <summary>
    /// The finger was lifted (or the pan cancelled): the moves that follow are a fling (latched: it only moves what the
    /// pan moved). Content pulled past its end (<see cref="TouchOverscroll"/>) springs back: <see cref="SpringsBack"/>,
    /// and the backend starts no fling.
    /// </summary>
    internal virtual void End()
    {
    }

    /// <summary>Gets whether the pan ended with the content pulled past its end, which springs back instead of flinging (<see cref="End"/>).</summary>
    internal bool SpringsBack { get; private protected set; }

    /// <summary>
    /// Scrolls by a distance in logical units (positive: the content moves up/left, as a finger moving up/left drags it).
    /// Returns false when nothing scrolled. With overscroll (<see cref="TouchOverscroll"/>), a pan step no element takes
    /// pulls the content past its end (taken: true), and a fling step (after <see cref="End"/>) that no element takes
    /// bounces it and returns false: the backend stops its fling.
    /// </summary>
    internal abstract bool ScrollBy(double dx, double dy);

    /// <summary>
    /// The scrollable area at a point of a window's root visual (logical units): the scroll viewers and
    /// <see cref="IScrollChainElement"/> controls that contain the element there, innermost first, or a control that
    /// scrolls itself on the mouse wheel (the pan becomes wheel notches, sent with <paramref name="wheel"/>). None over
    /// elements dragged with the finger (scroll bars, thumbs, sliders), over a map, and where nothing can scroll. Text
    /// boxes pan (their own scroll viewer, then what is around them): a tap still places the caret, a long press still
    /// selects or opens the context menu.
    /// </summary>
    /// <param name="root">The window's root visual.</param>
    /// <param name="point">The point, in the root's coordinates.</param>
    /// <param name="scale">Device pixels per logical unit (pixel offsets move by whole device pixels).</param>
    /// <param name="wheel">Sends wheel notches at the point (positive: up), or null.</param>
    internal static TouchScrollTarget? Find(Visual root, Point point, double scale, Action<int>? wheel)
    {
        DependencyObject? hit = TouchHitTest.HitTest(root, point);
        bool scrollable = false;
        for (DependencyObject? d = hit; d is not null; d = TouchHitTest.Parent(d))
        {
            switch (d)
            {
                case ScrollBar or Thumb or Slider:
                    return null;
                case ScrollViewer or IScrollChainElement:
                    scrollable = true;
                    break;
                case UIElement element when !scrollable && HandlesWheel(element):
                    // A map pans and zooms with the pointer itself.
                    return element.GetType().Name == "MapView" || wheel is null ? null : new WheelTarget(wheel);
            }
        }

        if (hit is null || !scrollable || ScrollChain.ForTouch(root, point, hit) is not { CanScroll: true } chain)
        {
            return null;
        }

        chain.DeviceScale = scale > 0 ? scale : 1;
        return new ChainTarget(chain, hit);
    }

    /// <summary>Gets a short description for traces.</summary>
    internal abstract string Describe();

    // A control of an application that scrolls itself in OnMouseWheel (not a scroll viewer, not a chained element).
    private static bool HandlesWheel(UIElement element)
    {
        if (element is IScrollChainElement)
        {
            return false;
        }

        MethodInfo? method = element.GetType().GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(MouseWheelEventArgs)], null);
        return method is not null && s_uiElementOnMouseWheel is not null && method.GetBaseDefinition() == s_uiElementOnMouseWheel.GetBaseDefinition()
            && method.DeclaringType != typeof(UIElement) && method.DeclaringType != typeof(ScrollViewer)
            && method.DeclaringType?.Assembly != typeof(UIElement).Assembly && method.DeclaringType?.Assembly != typeof(FrameworkElement).Assembly;
    }

    /// <summary>The scroll chain under the finger, with the overscroll at its ends (<see cref="TouchOverscroll"/>).</summary>
    private sealed class ChainTarget : TouchScrollTarget
    {
        private readonly ScrollChain _chain;
        private readonly DependencyObject _hit;
        private bool _ended;
        private bool _railX;
        private bool _railY;
        private double _lastFlingStep = double.NaN;

        internal ChainTarget(ScrollChain chain, DependencyObject hit)
        {
            _chain = chain;
            _hit = hit;
        }

        // As WPF's inertia for a panned scroll viewer: the PanningDeceleration of the one the pan is latched to.
        internal override double Deceleration => _chain.Deceleration;

        internal override void Begin(double dx, double dy)
        {
            _chain.SetRails(dx, dy);

            // The same rails as the chain's (ScrollChain.SetRails): no pull along the axis the pan is not on.
            _railY = Math.Abs(dy) >= 2 * Math.Abs(dx) && dy != 0;
            _railX = !_railY && Math.Abs(dx) >= 2 * Math.Abs(dy) && dx != 0;
        }

        internal override void End()
        {
            _chain.EndGesture();
            _ended = true;
            SpringsBack = TouchOverscroll.Release();
        }

        internal override bool ScrollBy(double dx, double dy)
        {
            if (!TouchOverscroll.Enabled)
            {
                Vector rest = _chain.ScrollBy(new Vector(dx, dy));
                return Math.Abs(rest.X - dx) > 1e-9 || Math.Abs(rest.Y - dy) > 1e-9;
            }

            // A fling step's speed (for a bounce): its distance over the time since the previous step.
            double now = TouchOverscroll.Clock();
            double elapsed = _ended && double.IsFinite(_lastFlingStep) && now - _lastFlingStep is > 0 and < 100 ? now - _lastFlingStep : 16;
            if (_ended)
            {
                _lastFlingStep = now;
            }

            bool taken = false;
            if (dx != 0 && !_railY)
            {
                taken |= Axis(Orientation.Horizontal, dx, elapsed);
            }

            if (dy != 0 && !_railX)
            {
                taken |= Axis(Orientation.Vertical, dy, elapsed);
            }

            return taken;
        }

        // One axis: a pull past the end is taken back first; what is left scrolls the chain; what no element takes pulls
        // the content past its end (a fling: bounces it).
        private bool Axis(Orientation axis, double delta, double elapsed)
        {
            // The content's movement: a finger moving up (delta > 0) moves it up (negative).
            double shift = -delta;
            if (!_ended)
            {
                shift = TouchOverscroll.TakeMovement(axis, shift);
                if (shift == 0)
                {
                    return true;
                }

                delta = -shift;
            }

            double rest = _chain.ScrollBy(axis, delta);
            bool used = Math.Abs(rest - delta) > 1e-9;
            if (rest == 0 || (used && _ended))
            {
                return used;
            }

            if (_ended)
            {
                // A fling that reached the end: the content bounces at its speed, the backend stops the fling.
                TouchOverscroll.Bounce(_hit, axis, shift / elapsed, _chain.DeviceScale);
                return false;
            }

            // The finger goes on past the end: the content follows with resistance.
            return TouchOverscroll.Pull(_hit, axis, -rest, _chain.DeviceScale) || used;
        }

        internal override string Describe()
        {
            string Name(Orientation axis) => _chain.GetLatched(axis) is { } e ? e.GetType().Name : "-";
            return $"chain({_chain.Count}) x={Name(Orientation.Horizontal)} y={Name(Orientation.Vertical)}";
        }
    }

    /// <summary>A control that scrolls itself on the wheel: the pan becomes wheel notches (one per 40 logical units).</summary>
    private sealed class WheelTarget : TouchScrollTarget
    {
        private const double NotchDp = 40;
        private readonly Action<int> _wheel;
        private double _rest;

        internal WheelTarget(Action<int> wheel) => _wheel = wheel;

        internal override bool ScrollBy(double dx, double dy)
        {
            _rest += dy;
            int notches = (int)(_rest / NotchDp);
            if (notches == 0)
            {
                return true;
            }

            _rest -= notches * NotchDp;

            // Wheel up (positive) scrolls the content down: a finger moving up (dy > 0) turns the wheel down.
            _wheel(-notches);
            return true;
        }

        internal override string Describe() => "wheel";
    }
}
