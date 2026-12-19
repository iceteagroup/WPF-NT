// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Windows.Controls;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// Overscroll as a rubber band (iOS, and the browsers of phones; WinForms NT's <c>NTOverscroll</c>): a finger that keeps
/// dragging at the end of the content pulls it past its edge with a resistance that grows with the distance; lifted, the
/// content springs back; a fling that reaches the end bounces at its speed.
/// </summary>
/// <remarks>
/// <para>
/// Driven by the pan of the touch-first backends (<see cref="TouchScrollTarget"/>): a movement that the scroll chain
/// does not take (every element under the finger is at its end that way) pulls the outermost scroll viewer that is at
/// its end on that axis (<see cref="Pull"/>), as the page of a browser bounces rather than the list in it; a movement
/// back first takes back the pull (<see cref="TakeMovement"/>); the finger lifted starts the spring (<see cref="Release"/>);
/// a fling step not taken bounces (<see cref="Bounce"/>) and ends the fling. One overscroll at a time, one axis.
/// </para>
/// <para>
/// How it is shown, WPF's way: the scroll position does not change; the content of the scroll viewer (the child of its
/// <see cref="ScrollContentPresenter"/>, inside the presenter's clip) gets a <see cref="TranslateTransform"/> by whole
/// device pixels. The renderer takes that as a scroll of the viewport (docs/PERFORMANCE.md): it shifts the pixels that
/// stay visible in the back buffer and draws only the strip that comes in, which is whatever is behind the content (the
/// scroll viewer's or the window's background, gradients included), so the gap has the real background color and the
/// surface stays complete for every backend's present (no copy of the back buffer, no band of a backend's tiles left
/// transparent). WPF's own feedback for a manipulation at its boundary (<c>ManipulationBoundaryFeedback</c>, handled by
/// <see cref="Window"/>) moves the native window, which a page cannot do; it stays WPF's behaviour for WPF's
/// manipulation (desktop touch screens).
/// </para>
/// <para>
/// A backend opts in with <see cref="Supported"/> once it ends the pan with <see cref="TouchScrollTarget.End"/> when the
/// finger is lifted (else a pull would stay) and stops its fling when <see cref="TouchScrollTarget.ScrollBy"/> returns
/// false (the bounce takes over): the remote, browser, Android and iOS backends. <c>WPFNT_OVERSCROLL=off</c> turns it off.
/// </para>
/// </remarks>
internal sealed class TouchOverscroll
{
    /// <summary>The resistance of the pull (UIScrollView's): <c>(1 - 1 / (x * c / d + 1)) * d</c> for a finger x beyond the edge of a viewport d.</summary>
    internal const double Resistance = 0.55;

    /// <summary>
    /// The spring back, critically damped: from offset x0 at speed v0 the offset is <c>(x0 + (v0 + w x0) t) e^(-w t)</c>,
    /// t in ms. 0.016 per ms: a pull settles in about 300 ms, a bounce peaks about 60 ms after it starts.
    /// </summary>
    internal const double Omega = 0.016;

    /// <summary>The speed of a fling that bounces, logical units per millisecond, is at most this (a bounce of about 50 units).</summary>
    internal const double MaxBounceSpeed = 2.2;

    private static TouchOverscroll? s_current;

    private readonly ScrollViewer _owner;
    private readonly UIElement _content;
    private readonly TranslateTransform _translate = new();
    private readonly object? _previousTransform;
    private readonly bool _vertical;
    private readonly double _scale;
    private double _raw;
    private double _offset;
    private bool _springing;
    private bool _rendering;
    private double _springStart;
    private double _springFrom;
    private double _springSpeed;

    private TouchOverscroll(ScrollViewer owner, UIElement content, bool vertical, double scale)
    {
        _owner = owner;
        _content = content;
        _vertical = vertical;
        _scale = scale > 0 ? scale : 1;
        _previousTransform = content.ReadLocalValue(UIElement.RenderTransformProperty);
        content.RenderTransform = _translate;
    }

    /// <summary>Gets or sets whether the backend in use drives overscroll (see the remarks); set by the backend.</summary>
    internal static bool Supported { get; set; }

    /// <summary>Gets or sets whether overscroll is turned off (<c>WPFNT_OVERSCROLL=off</c>, <c>0</c> or <c>false</c>).</summary>
    internal static bool Disabled { get; set; } = Environment.GetEnvironmentVariable("WPFNT_OVERSCROLL")?.Trim().ToLowerInvariant() is "off" or "0" or "false";

    /// <summary>Gets whether a pan past the end pulls the content.</summary>
    internal static bool Enabled => Supported && !Disabled;

    /// <summary>The clock, in milliseconds (tests replace it).</summary>
    internal static Func<double> Clock { get; set; } = static () => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>Gets the overscroll shown, if any.</summary>
    internal static TouchOverscroll? Current => s_current;

    /// <summary>Gets the scroll viewer pulled past its end.</summary>
    internal ScrollViewer Owner => _owner;

    /// <summary>Gets the element moved (the content of the owner's presenter).</summary>
    internal UIElement Content => _content;

    /// <summary>Gets whether the pull is vertical.</summary>
    internal bool Vertical => _vertical;

    /// <summary>Gets the offset shown, in logical units: &gt; 0, the content is moved down (vertical) or right.</summary>
    internal double Offset => _offset;

    /// <summary>Gets the distance the finger went past the edge (logical units, signed as <see cref="Offset"/>).</summary>
    internal double Raw => _raw;

    /// <summary>Gets whether the content is springing back (the finger was lifted, or a fling bounced).</summary>
    internal bool IsSpringing => _springing;

    /// <summary>The offset shown for a finger <paramref name="raw"/> beyond the edge of a viewport <paramref name="d"/> long: about 0.55 x at first, never d.</summary>
    internal static double Rubber(double raw, double d)
    {
        d = Math.Max(1, d);
        return Math.Sign(raw) * (1 - (1 / ((Math.Abs(raw) * Resistance / d) + 1))) * d;
    }

    /// <summary>The finger distance that shows <paramref name="offset"/> (the inverse of <see cref="Rubber"/>).</summary>
    internal static double Unrubber(double offset, double d)
    {
        d = Math.Max(1, d);
        double o = Math.Min(Math.Abs(offset), d * 0.99);
        return Math.Sign(offset) * (d / Resistance) * ((1 / (1 - (o / d))) - 1);
    }

    /// <summary>The spring's offset <paramref name="t"/> ms after it started at <paramref name="from"/> with <paramref name="speed"/> (units per ms).</summary>
    internal static double SpringAt(double from, double speed, double t) => (from + ((speed + (Omega * from)) * t)) * Math.Exp(-Omega * t);

    /// <summary>
    /// A movement of the finger along an axis while the content is pulled on it (<paramref name="shift"/>: the content's
    /// movement in logical units, &gt; 0 down or right): the part that takes back the pull or pulls further. Returns
    /// what is left for the content to scroll (the movement back beyond the pull), all of it on another axis.
    /// </summary>
    internal static double TakeMovement(Orientation axis, double shift)
    {
        if (s_current is not { } current || current._vertical != (axis == Orientation.Vertical) || shift == 0)
        {
            return shift;
        }

        current.Grab();
        if (Math.Sign(shift) == Math.Sign(current._raw))
        {
            current.SetRaw(current._raw + shift);
            return 0;
        }

        double back = Math.Min(Math.Abs(shift), Math.Abs(current._raw)) * Math.Sign(shift);
        current.SetRaw(current._raw + back);
        if (Math.Abs(current._raw) < 1e-9)
        {
            current.End();
        }

        return shift - back;
    }

    /// <summary>
    /// A finger movement that no element took (<paramref name="shift"/>: the content's movement, &gt; 0 down or right):
    /// pulls the outermost scroll viewer around <paramref name="hit"/> that is at its end that way. Returns whether the
    /// content is pulled.
    /// </summary>
    internal static bool Pull(DependencyObject hit, Orientation axis, double shift, double scale)
    {
        if (!Enabled || shift == 0 || Take(hit, axis, shift, scale) is not { } overscroll)
        {
            return false;
        }

        overscroll.Grab();
        overscroll.SetRaw(overscroll._raw + shift);
        return true;
    }

    /// <summary>
    /// A fling step that no element took: the content bounces off the end at the fling's speed (<paramref name="speed"/>:
    /// the content's, logical units per millisecond, &gt; 0 down or right). Returns whether it bounces.
    /// </summary>
    internal static bool Bounce(DependencyObject hit, Orientation axis, double speed, double scale)
    {
        if (!Enabled || speed == 0 || Take(hit, axis, speed, scale) is not { } overscroll)
        {
            return false;
        }

        if (!(overscroll._springing && Math.Abs(overscroll._offset) > 0.5))
        {
            overscroll.Spring(Math.Clamp(speed, -MaxBounceSpeed, MaxBounceSpeed));
        }

        return true;
    }

    /// <summary>The finger was lifted (or the pan cancelled): a pull springs back. Returns whether the content was pulled (no fling then).</summary>
    internal static bool Release()
    {
        if (s_current is not { } current || current._springing)
        {
            return false;
        }

        current.Spring(0);
        return true;
    }

    /// <summary>Ends the overscroll at once.</summary>
    internal static void Cancel() => s_current?.End();

    /// <summary>
    /// The scroll viewer that shows the overscroll: going up from <paramref name="hit"/>, the outermost one that a finger
    /// pans along the axis, can scroll along it and is at its end in the direction of the pan (the content moving by
    /// <paramref name="shift"/>), up to one that keeps its pans (<see cref="ScrollChaining.IsVerticalScrollChainingEnabledProperty"/>).
    /// </summary>
    internal static ScrollViewer? FindOwner(DependencyObject hit, Orientation axis, double shift)
    {
        // A finger moving the content down (shift > 0) scrolls towards the start (delta < 0).
        double delta = -shift;
        bool vertical = axis == Orientation.Vertical;
        ScrollViewer? owner = null;
        for (DependencyObject? d = hit; d is not null; d = TouchHitTest.Parent(d))
        {
            if (d is not ScrollViewer viewer || !viewer.IsVisible)
            {
                continue;
            }

            ScrollChaining.GetTouchAxes(viewer, out bool horizontal, out bool verticalAxis);
            if (vertical ? verticalAxis : horizontal)
            {
                if (!ScrollChaining.CanScroll(viewer, axis, delta) && ScrollChaining.CanScroll(viewer, axis, -delta))
                {
                    owner = viewer;
                }

                if (!(vertical ? ScrollChaining.GetIsVerticalScrollChainingEnabled(viewer) : ScrollChaining.GetIsHorizontalScrollChainingEnabled(viewer)))
                {
                    break;
                }
            }
        }

        return owner;
    }

    /// <summary>The element of a scroll viewer that the overscroll moves: the content of its presenter, unless the application transforms it.</summary>
    internal static UIElement? ContentOf(ScrollViewer viewer)
    {
        if (viewer.Template?.FindName("PART_ScrollContentPresenter", viewer) is not ScrollContentPresenter presenter
            || VisualTreeHelper.GetChildrenCount(presenter) == 0 || VisualTreeHelper.GetChild(presenter, 0) is not UIElement content)
        {
            return null;
        }

        // The application's own transform (or a binding of it) is left alone: no overscroll then.
        object local = content.ReadLocalValue(UIElement.RenderTransformProperty);
        return local is System.Windows.Data.BindingExpressionBase || !(content.RenderTransform is null || content.RenderTransform.Value.IsIdentity) ? null : content;
    }

    private static TouchOverscroll? Take(DependencyObject hit, Orientation axis, double shift, double scale)
    {
        bool vertical = axis == Orientation.Vertical;
        if (s_current is { } current && current._vertical == vertical && (current._springing || Math.Sign(current._raw) == Math.Sign(shift)))
        {
            if (current._owner.IsLoaded && IsAround(current._owner, hit))
            {
                return current;
            }
        }

        // The offsets a pan just gave are applied by the next layout: the ends are known after it.
        if (hit is UIElement element)
        {
            element.UpdateLayout();
        }

        if (FindOwner(hit, axis, shift) is not { } owner || ContentOf(owner) is not { } content)
        {
            return null;
        }

        if (s_current is { } other)
        {
            if (other._owner == owner && other._vertical == vertical)
            {
                return other;
            }

            other.End();
        }

        s_current = new TouchOverscroll(owner, content, vertical, scale);
        return s_current;
    }

    private static bool IsAround(DependencyObject ancestor, DependencyObject element)
    {
        for (DependencyObject? d = element; d is not null; d = TouchHitTest.Parent(d))
        {
            if (d == ancestor)
            {
                return true;
            }
        }

        return false;
    }

    // A finger takes the content: a spring in progress stops where it is.
    private void Grab()
    {
        if (!_springing)
        {
            return;
        }

        _springing = false;
        StopRendering();
        _raw = Unrubber(_offset, Viewport());
    }

    private void SetRaw(double raw)
    {
        _raw = raw;
        Show(Rubber(raw, Viewport()));
    }

    private void Spring(double speed)
    {
        _springing = true;
        _springFrom = _offset;
        _springSpeed = speed;
        _springStart = Clock();
        if (!_rendering)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }

        Step();
    }

    private void OnRendering(object? sender, EventArgs e) => Step();

    /// <summary>Moves the spring to the clock's time (once per frame; tests call it with their clock).</summary>
    internal void Step()
    {
        if (!_springing)
        {
            return;
        }

        if (!_owner.IsLoaded || !_owner.IsVisible)
        {
            End();
            return;
        }

        double t = Clock() - _springStart;
        double x = SpringAt(_springFrom, _springSpeed, t);
        if (Math.Abs(x) * _scale < 0.5 && t > 50)
        {
            End();
            return;
        }

        // A bounce goes as far as a pull at most (the rubber's limit), and half a viewport.
        double limit = Viewport() * 0.5;
        Show(Math.Clamp(x, -limit, limit));
    }

    // The content moved by whole device pixels: the renderer shifts the pixels (a scroll) instead of redrawing them.
    private void Show(double offset)
    {
        _offset = offset;
        double shown = Math.Round(offset * _scale) / _scale;
        if (_vertical)
        {
            _translate.Y = shown;
        }
        else
        {
            _translate.X = shown;
        }
    }

    private void StopRendering()
    {
        if (_rendering)
        {
            _rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void End()
    {
        StopRendering();
        _springing = false;
        _raw = _offset = 0;
        if (s_current == this)
        {
            s_current = null;
        }

        if (_content.RenderTransform == _translate)
        {
            if (_previousTransform == DependencyProperty.UnsetValue)
            {
                _content.ClearValue(UIElement.RenderTransformProperty);
            }
            else
            {
                _content.SetValue(UIElement.RenderTransformProperty, _previousTransform);
            }
        }
    }

    // The viewport in logical units (a scroll viewer's offsets and viewport may count items): its presenter's size.
    private double Viewport()
    {
        FrameworkElement area = _owner.Template?.FindName("PART_ScrollContentPresenter", _owner) as FrameworkElement is { ActualHeight: > 0 } presenter ? presenter : _owner;
        return Math.Max(1, _vertical ? area.ActualHeight : area.ActualWidth);
    }
}
