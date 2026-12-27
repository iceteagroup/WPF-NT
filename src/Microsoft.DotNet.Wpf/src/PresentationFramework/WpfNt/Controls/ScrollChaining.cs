// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfNt.Windows.Controls
{
    /// <summary>
    /// A control that scrolls its content itself (not through a <see cref="ScrollViewer"/>) and takes part in scroll
    /// chaining (<see cref="ScrollChaining"/>): a finger pans it, and a pan or a wheel notch that it cannot use goes on to
    /// the scrollable element around it.
    /// </summary>
    public interface IScrollChainElement
    {
        /// <summary>Whether the content can scroll along an axis in the direction of <paramref name="delta"/> (positive: towards the end) for input at a point (the element's coordinates).</summary>
        bool CanScroll(Orientation axis, double delta, Point position);

        /// <summary>
        /// Scrolls the content along an axis by a distance in logical units (positive: towards the end, the offset grows)
        /// for input at a point (the element's coordinates); returns the part it did not use (all of it at the end).
        /// </summary>
        double ScrollBy(Orientation axis, double delta, Point position);
    }

    /// <summary>
    /// An <see cref="IScrollChainElement"/> that says what its scrolling moves, so that the page of the remote backend can
    /// move it before the server answers (docs/REMOTE.md, "Local scrolling").
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface IScrollAreaElement : IScrollChainElement
    {
        /// <summary>Adds the areas that scroll now, as last drawn, an outer one before those inside it (the element's coordinates).</summary>
        void GetScrollAreas(IList<ScrollArea> areas);
    }

    /// <summary>What scrolls in an <see cref="IScrollAreaElement"/>, in logical units.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class ScrollArea
    {
        /// <summary>Gets what tells the area from the element's others while it lives (a scroll bar, the element).</summary>
        public object Key { get; init; }

        /// <summary>Gets what moves: the viewport, with the headers beside it that move along (<see cref="Parts"/>).</summary>
        public Rect Bounds { get; init; }

        /// <summary>Gets how far it is scrolled.</summary>
        public Point Position { get; init; }

        /// <summary>Gets the largest <see cref="Position"/> (0 on an axis it does not scroll).</summary>
        public Point Maximum { get; init; }

        /// <summary>Gets what a wheel notch scrolls it down (0: nothing).</summary>
        public double Wheel { get; init; }

        /// <summary>Gets what a wheel notch scrolls it sideways, when the wheel does (<see cref="WheelTurns"/>).</summary>
        public double WheelSideways { get; init; }

        /// <summary>Gets whether the wheel scrolls it sideways.</summary>
        public bool WheelTurns { get; init; }

        /// <summary>Gets the parts that move and the axes they move on (none: all of it, on both).</summary>
        public IReadOnlyList<(Rect Bounds, bool Horizontal, bool Vertical)> Parts { get; init; } = [];

        /// <summary>Gets the scroll bar thumbs drawn over what moves.</summary>
        public IReadOnlyList<Rect> Thumbs { get; init; } = [];

        /// <summary>Gets the scroll bars whose thumb the mouse drags: where the thumb runs and where it is, as drawn (empty: hidden).</summary>
        public IReadOnlyList<(bool Vertical, Rect Track, Rect Thumb)> Bars { get; init; } = [];
    }

    /// <summary>
    /// Scroll chaining, as browsers and mobile platforms do it: when the scrollable element under the pointer cannot
    /// scroll any further in the direction of a pan or of the mouse wheel (it is at that end, or does not scroll along
    /// that axis), the scrollable element around it scrolls instead. One mechanism for the wheel
    /// (<see cref="ScrollViewer"/>'s <c>OnMouseWheel</c> and the modern controls'), WPF's touch manipulation of a
    /// scroll viewer (<see cref="ScrollViewer"/>'s <c>OnManipulationDelta</c>), and the touch panning of the mobile and
    /// browser backends (<see cref="ScrollChain"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The wheel: a notch that the scroll viewer under the pointer cannot use (at the end in the wheel's direction, or
    /// not scrollable vertically) is left unhandled, so it bubbles to the scroll viewer around it. A notch that it can
    /// use scrolls it (to its end at most: the rest of that notch is not passed on). While the wheel turns, the scroll
    /// viewer that scrolled keeps the wheel for <see cref="WheelTransactionMs"/> after each notch even when a scroll
    /// viewer inside it comes under the pointer (browsers' wheel transaction: a list that the page scrolls under the
    /// pointer does not take the wheel over). WPF marks every wheel event handled in a scroll viewer, at its ends too:
    /// the AppContext switch <c>WpfNt.Input.WheelScrollChaining</c> set to false restores that.
    /// </para>
    /// <para>
    /// Touch follows the platform's own nested scrolling (<see cref="TouchPolicy"/>, supplied by the platform layer:
    /// <see cref="global::WpfNt.Platform.ISystemSettings.TouchScrollChaining"/>). Latched (browsers, iOS, the desktops):
    /// a gesture is latched, per axis, to the innermost element that can scroll in the direction of its first movement
    /// along that axis (Chrome's and Safari's scroll latching); it then scrolls that element only, to its end, and the
    /// next gesture chains on; a fling continues in the element(s) the gesture was latched to and stops at their end.
    /// Handed over (Android, Windows touch screens): every move goes to the innermost element first and what it cannot
    /// use goes on outwards in the same gesture, the fling too. The switch <c>WpfNt.Input.TouchScrollChaining</c> set to
    /// false restores WPF's manipulation of a scroll viewer (desktop touch screens: the touched scroll viewer only, with
    /// its boundary feedback). <see cref="IsHorizontalScrollChainingEnabledProperty"/> and
    /// <see cref="IsVerticalScrollChainingEnabledProperty"/> set to false on an element keep a pan and the wheel from
    /// going beyond it (CSS's <c>overscroll-behavior: contain</c>, WinUI's <c>IsVerticalScrollChainingEnabled</c>).
    /// </para>
    /// </remarks>
    public static class ScrollChaining
    {
        /// <summary>The AppContext switch that turns wheel chaining off (false): WPF's behaviour.</summary>
        public const string WheelSwitchName = "WpfNt.Input.WheelScrollChaining";

        /// <summary>The AppContext switch that turns chaining of WPF's touch manipulation of scroll viewers off (false).</summary>
        public const string TouchSwitchName = "WpfNt.Input.TouchScrollChaining";

        /// <summary>
        /// The AppContext data (a runtime configuration option) that overrides the platform's touch chaining policy:
        /// <c>Latch</c>, <c>HandOver</c>, <c>HandOverPan</c> or <c>HandOverFling</c>
        /// (<see cref="global::WpfNt.Platform.TouchScrollChainingPolicy.Parse"/>).
        /// </summary>
        public const string TouchPolicyDataName = "WpfNt.Input.TouchScrollHandOver";

        /// <summary>How long after a wheel notch the scroll viewer that used it keeps the wheel (milliseconds).</summary>
        public const int WheelTransactionMs = 400;

        /// <summary>
        /// Identifies the attached property that, set to false on a scroll viewer or a chained element, keeps horizontal
        /// pans from going beyond it to the elements around it (CSS's <c>overscroll-behavior-x: contain</c>, WinUI's
        /// <c>ScrollViewer.IsHorizontalScrollChainingEnabled</c>). True by default.
        /// </summary>
        public static readonly DependencyProperty IsHorizontalScrollChainingEnabledProperty = DependencyProperty.RegisterAttached(
            "IsHorizontalScrollChainingEnabled", typeof(bool), typeof(ScrollChaining), new PropertyMetadata(true));

        /// <summary>
        /// Identifies the attached property that, set to false on a scroll viewer or a chained element, keeps vertical
        /// pans and wheel notches from going beyond it to the elements around it (CSS's
        /// <c>overscroll-behavior-y: contain</c>, WinUI's <c>ScrollViewer.IsVerticalScrollChainingEnabled</c>). True by default.
        /// </summary>
        public static readonly DependencyProperty IsVerticalScrollChainingEnabledProperty = DependencyProperty.RegisterAttached(
            "IsVerticalScrollChainingEnabled", typeof(bool), typeof(ScrollChaining), new PropertyMetadata(true));

        /// <summary>Gets whether horizontal pans go beyond an element (<see cref="IsHorizontalScrollChainingEnabledProperty"/>).</summary>
        public static bool GetIsHorizontalScrollChainingEnabled(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(IsHorizontalScrollChainingEnabledProperty);
        }

        /// <summary>Sets whether horizontal pans go beyond an element (<see cref="IsHorizontalScrollChainingEnabledProperty"/>).</summary>
        public static void SetIsHorizontalScrollChainingEnabled(DependencyObject element, bool value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(IsHorizontalScrollChainingEnabledProperty, value);
        }

        /// <summary>Gets whether vertical pans and wheel notches go beyond an element (<see cref="IsVerticalScrollChainingEnabledProperty"/>).</summary>
        public static bool GetIsVerticalScrollChainingEnabled(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(IsVerticalScrollChainingEnabledProperty);
        }

        /// <summary>Sets whether vertical pans and wheel notches go beyond an element (<see cref="IsVerticalScrollChainingEnabledProperty"/>).</summary>
        public static void SetIsVerticalScrollChainingEnabled(DependencyObject element, bool value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(IsVerticalScrollChainingEnabledProperty, value);
        }

        /// <summary>Whether a pan along an axis may go beyond an element (the attached properties; a templated part follows its control's value).</summary>
        internal static bool Chains(DependencyObject element, Orientation axis)
        {
            DependencyProperty property = axis == Orientation.Vertical ? IsVerticalScrollChainingEnabledProperty : IsHorizontalScrollChainingEnabledProperty;
            for (DependencyObject d = element; d is not null; d = (d as FrameworkElement)?.TemplatedParent)
            {
                if (!(bool)d.GetValue(property))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Gets or sets the application's touch chaining policy, which replaces the platform's (null: the platform's,
        /// or the runtime configuration option <see cref="TouchPolicyDataName"/>). Read when a pan starts.
        /// </summary>
        public static global::WpfNt.Platform.TouchScrollChainingPolicy? TouchPolicyOverride { get; set; }

        /// <summary>
        /// Gets the touch chaining policy in effect: <see cref="TouchPolicyOverride"/>, else the runtime configuration
        /// option <see cref="TouchPolicyDataName"/>, else the platform's
        /// (<see cref="global::WpfNt.Platform.ISystemSettings.TouchScrollChaining"/>: latched in browsers, on iOS and the
        /// desktops; handed over on Android and on Windows touch screens).
        /// </summary>
        public static global::WpfNt.Platform.TouchScrollChainingPolicy TouchPolicy
        {
            get
            {
                if (TouchPolicyOverride is { } policy)
                {
                    return policy;
                }

                if (global::WpfNt.Platform.TouchScrollChainingPolicy.Parse(AppContext.GetData(TouchPolicyDataName) as string) is { } configured)
                {
                    return configured;
                }

                try
                {
                    return global::WpfNt.Platform.PlatformServices.Current.SystemSettings.TouchScrollChaining;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // No platform (or a settings reader that fails): the browsers' latching.
                    return global::WpfNt.Platform.TouchScrollChainingPolicy.Latch;
                }
            }
        }

        private static WeakReference<DependencyObject> s_wheelLatch;
        private static int s_wheelLatchTime;

        /// <summary>Gets whether the wheel chains (the switch <c>WpfNt.Input.WheelScrollChaining</c>, on unless set to false).</summary>
        public static bool IsWheelChainingEnabled => !(AppContext.TryGetSwitch(WheelSwitchName, out bool on) && !on);

        /// <summary>Gets whether WPF's touch manipulation of scroll viewers chains (the switch <c>WpfNt.Input.TouchScrollChaining</c>, on unless set to false).</summary>
        public static bool IsTouchChainingEnabled => !(AppContext.TryGetSwitch(TouchSwitchName, out bool on) && !on);

        /// <summary>
        /// Whether a wheel event that reached a scrollable element is left for the elements around it (not handled
        /// there): chaining is on and the element cannot use it (<paramref name="canScroll"/> false), or an element around
        /// it took the previous notches and can still scroll that way (the wheel transaction).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool ShouldPassWheel(DependencyObject element, MouseWheelEventArgs e, bool canScroll)
        {
            ArgumentNullException.ThrowIfNull(element);
            ArgumentNullException.ThrowIfNull(e);
            if (!IsWheelChainingEnabled || e.Delta == 0)
            {
                return false;
            }

            if (!canScroll)
            {
                // At its end: on to the elements around it, unless the application keeps the wheel here.
                return Chains(element, Orientation.Vertical);
            }

            if (s_wheelLatch is not null && s_wheelLatch.TryGetTarget(out DependencyObject latched) && latched != element
                && unchecked(e.Timestamp - s_wheelLatchTime) is >= 0 and < WheelTransactionMs
                && IsAncestor(latched, element) && CanWheel(latched, e))
            {
                return true;
            }

            return false;
        }

        /// <summary>Records that an element scrolled with a wheel event (the wheel transaction).</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void OnWheelScrolled(DependencyObject element, MouseWheelEventArgs e)
        {
            ArgumentNullException.ThrowIfNull(e);
            s_wheelLatch = element is null ? null : new WeakReference<DependencyObject>(element);
            s_wheelLatchTime = e.Timestamp;
        }

        /// <summary>Forgets the wheel transaction (tests).</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void ResetWheelTransaction() => s_wheelLatch = null;

        /// <summary>Whether a scroll viewer can use a wheel notch (WPF's wheel scrolls vertically; positive delta: up).</summary>
        internal static bool CanWheel(ScrollViewer viewer, int delta) => CanScroll(viewer, Orientation.Vertical, -delta);

        private static bool CanWheel(DependencyObject element, MouseWheelEventArgs e) => element switch
        {
            ScrollViewer viewer => CanWheel(viewer, e.Delta),
            IScrollChainElement chained when element is IInputElement input => chained.CanScroll(Orientation.Vertical, -e.Delta, e.GetPosition(input)),
            _ => false,
        };

        /// <summary>Whether a scroll viewer can scroll along an axis in the direction of a delta (positive: towards the end).</summary>
        public static bool CanScroll(ScrollViewer viewer, Orientation axis, double delta)
        {
            ArgumentNullException.ThrowIfNull(viewer);
            bool vertical = axis == Orientation.Vertical;
            double max = vertical ? viewer.ScrollableHeight : viewer.ScrollableWidth;
            double offset = vertical ? viewer.VerticalOffset : viewer.HorizontalOffset;
            if (!(max > Epsilon) || delta == 0)
            {
                return false;
            }

            return delta > 0 ? offset < max - Epsilon : offset > Epsilon;
        }

        internal const double Epsilon = 1e-6;

        /// <summary>The parent of an element for the scroll chain: visual, else logical (content elements); none above a popup's root.</summary>
        internal static DependencyObject Parent(DependencyObject d)
        {
            if (d is PopupRoot)
            {
                return null;
            }

            return d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }

        private static bool IsAncestor(DependencyObject ancestor, DependencyObject element)
        {
            for (DependencyObject d = Parent(element); d is not null; d = Parent(d))
            {
                if (d == ancestor)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The axes a finger pans a scroll viewer along (touch-first platforms, where the backend pans scroll viewers
        /// itself): both, unless the application set <see cref="ScrollViewer.PanningMode"/> itself (a local value or one of
        /// its styles, on the scroll viewer or on the control whose template holds it) to <c>None</c> (neither),
        /// <c>HorizontalOnly</c> or <c>VerticalOnly</c>. WPF's default (<c>None</c>) and the themes' values pan both ways.
        /// </summary>
        public static void GetTouchAxes(ScrollViewer viewer, out bool horizontal, out bool vertical)
        {
            ArgumentNullException.ThrowIfNull(viewer);
            horizontal = vertical = true;
            PanningMode mode = viewer.PanningMode;
            if (mode is PanningMode.Both or PanningMode.HorizontalFirst or PanningMode.VerticalFirst || !IsSetByApplication(viewer))
            {
                return;
            }

            horizontal = mode == PanningMode.HorizontalOnly;
            vertical = mode == PanningMode.VerticalOnly;
        }

        private static bool IsSetByApplication(DependencyObject d)
        {
            for (int depth = 0; d is not null && depth < 4; depth++)
            {
                ValueSource source = DependencyPropertyHelper.GetValueSource(d, ScrollViewer.PanningModeProperty);
                if (source.IsExpression && d is FrameworkElement { TemplatedParent: DependencyObject parent })
                {
                    // Bound to the templated parent (a list box's scroll viewer): where the list box's value comes from.
                    d = parent;
                    continue;
                }

                return source.BaseValueSource is BaseValueSource.Local or BaseValueSource.Style or BaseValueSource.StyleTrigger
                    or BaseValueSource.ImplicitStyleReference or BaseValueSource.TemplateTrigger or BaseValueSource.ParentTemplate
                    or BaseValueSource.ParentTemplateTrigger;
            }

            return false;
        }

        /// <summary>
        /// Scrolls a scroll viewer along an axis by a distance in logical units (positive: towards the end); returns
        /// the part it did not use. Item-based scrolling (virtualizing lists) moves by the items that distance covers.
        /// </summary>
        public static double ScrollBy(ScrollViewer viewer, Orientation axis, double delta)
        {
            ArgumentNullException.ThrowIfNull(viewer);
            var link = new ViewerLink(viewer, true, true);
            return link.Scroll(axis, delta, 0);
        }

        /// <summary>One element of a scroll chain.</summary>
        internal abstract class Link
        {
            internal abstract DependencyObject Element { get; }

            internal abstract bool HasRange { get; }

            /// <summary>Whether a pan along an axis may go beyond this element (<see cref="IsVerticalScrollChainingEnabledProperty"/>).</summary>
            internal bool Chains(Orientation axis) => Element is not { } element || ScrollChaining.Chains(element, axis);

            /// <summary>Scrolls along an axis (logical units, positive: towards the end) and returns what was not used; scale: device pixels per unit, for whole-pixel offsets (0: none).</summary>
            internal abstract double Scroll(Orientation axis, double delta, double scale);
        }

        /// <summary>A scroll viewer in a chain: the offsets it is scrolled to (fractions kept here between moves).</summary>
        internal sealed class ViewerLink : Link
        {
            private readonly ScrollViewer _viewer;
            private readonly bool _horizontal;
            private readonly bool _vertical;
            private double _x;
            private double _y;
            private double _unitsX;
            private double _unitsY;

            internal ViewerLink(ScrollViewer viewer, bool horizontal, bool vertical)
            {
                _viewer = viewer;
                _horizontal = horizontal;
                _vertical = vertical;
                _x = viewer.HorizontalOffset;
                _y = viewer.VerticalOffset;
            }

            internal ScrollViewer Viewer => _viewer;

            internal override DependencyObject Element => _viewer;

            internal override bool HasRange => (_horizontal && _viewer.ScrollableWidth > Epsilon) || (_vertical && _viewer.ScrollableHeight > Epsilon);

            internal override double Scroll(Orientation axis, double delta, double scale)
            {
                bool vertical = axis == Orientation.Vertical;
                if (delta == 0 || !(vertical ? _vertical : _horizontal))
                {
                    return delta;
                }

                double max = vertical ? _viewer.ScrollableHeight : _viewer.ScrollableWidth;
                if (!(max > Epsilon))
                {
                    return delta;
                }

                // The offsets are kept here from the gesture's start (a scroll viewer applies a new offset at its next
                // layout, which several moves may come before).
                ref double offset = ref vertical ? ref _y : ref _x;

                // As the gesture found it, like ScrollViewer's own panning: when items differ in size, the number in the
                // viewport changes as it scrolls, and the remote page, which scrolls ahead, counts with the same one.
                ref double units = ref vertical ? ref _unitsY : ref _unitsX;
                double unitsPerPixel = units > 0 ? units : units = UnitsPerPixel(vertical);
                offset = Math.Clamp(offset, 0, max);
                double target = Math.Clamp(offset + (delta * unitsPerPixel), 0, max);
                if (Math.Abs(target - offset) < Epsilon)
                {
                    return delta;
                }

                double used = (target - offset) / unitsPerPixel;
                offset = target;

                // Pixel offsets move by whole device pixels (the remainder stays in the offset kept here): the renderer
                // then shifts the pixels that stay visible and paints the uncovered strip, where a move by a fraction
                // of a pixel redraws the viewport. Item offsets are passed as they are, and so is an end: a viewer left a
                // fraction short of its end (a range of 560.4, shown at 560) would take the next gesture's latch for it.
                bool atEnd = target <= 0 || target >= max;
                double shown = unitsPerPixel == 1.0 && scale > 0 && !atEnd ? Math.Clamp(Math.Round(target * scale) / scale, 0, max) : target;
                if (vertical)
                {
                    _viewer.ScrollToVerticalOffset(shown);
                }
                else
                {
                    _viewer.ScrollToHorizontalOffset(shown);
                }

                return Math.Abs(delta - used) < Epsilon ? 0 : delta - used;
            }

            // Offset units per logical pixel: 1 for pixel scrolling; item-based scrolling (a virtualizing panel that
            // scrolls by items along its orientation) counts items, converted with the viewport's size in items.
            private double UnitsPerPixel(bool vertical)
            {
                IScrollInfo info = _viewer.ScrollInfo;
                if (!_viewer.CanContentScroll || info is null or ScrollContentPresenter)
                {
                    return 1.0;
                }

                double viewport = vertical ? _viewer.ViewportHeight : _viewer.ViewportWidth;
                double pixels = info is FrameworkElement panel ? (vertical ? panel.ActualHeight : panel.ActualWidth) : 0;
                if (!(pixels > 0))
                {
                    pixels = vertical ? _viewer.ActualHeight : _viewer.ActualWidth;
                }

                if (info is VirtualizingStackPanel stack)
                {
                    bool items = !stack.IsPixelBased && (stack.Orientation == Orientation.Vertical) == vertical;
                    return items && viewport > 0 && pixels > 0 ? viewport / pixels : 1.0;
                }

                // Other panels (StackPanel's item scrolling, custom IScrollInfo): items when the viewport is much smaller
                // than the pixels it covers.
                return pixels > 0 && viewport > 0 && viewport < pixels * 0.9 ? viewport / pixels : 1.0;
            }
        }

        /// <summary>A control with its own scrolling in a chain.</summary>
        internal sealed class ElementLink : Link
        {
            private readonly IScrollChainElement _element;
            private readonly Point _position;

            internal ElementLink(IScrollChainElement element, Point position)
            {
                _element = element;
                _position = position;
            }

            internal override DependencyObject Element => _element as DependencyObject;

            internal override bool HasRange =>
                _element.CanScroll(Orientation.Vertical, 1, _position) || _element.CanScroll(Orientation.Vertical, -1, _position)
                || _element.CanScroll(Orientation.Horizontal, 1, _position) || _element.CanScroll(Orientation.Horizontal, -1, _position);

            internal override double Scroll(Orientation axis, double delta, double scale) =>
                delta == 0 || !_element.CanScroll(axis, delta, _position) ? delta : _element.ScrollBy(axis, delta, _position);
        }
    }

    /// <summary>
    /// The scrollable elements under a finger, innermost first, for one touch gesture (the mobile and browser backends'
    /// panning, and the scroll viewers around one that WPF's manipulation pans), chained by a
    /// <see cref="Policy"/> (<see cref="ScrollChaining.TouchPolicy"/> when the chain is made). Latched: each axis is
    /// latched to the innermost element that can scroll in the direction of the gesture's first movement along it, and
    /// stays with it to its end. Handed over: every move goes to the innermost element first, and what it does not use
    /// goes on outwards (<see cref="ScrollChaining"/>).
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class ScrollChain
    {
        private readonly List<ScrollChaining.Link> _links;
        private int _latchX = -1;
        private int _latchY = -1;
        private bool _ended;
        private bool _railX;
        private bool _railY;

        private ScrollChain(List<ScrollChaining.Link> links)
        {
            _links = links;
            Policy = ScrollChaining.TouchPolicy;
        }

        /// <summary>Gets or sets how the gesture chains (latched, or handed over during the pan and/or the fling).</summary>
        public global::WpfNt.Platform.TouchScrollChainingPolicy Policy { get; set; }

        /// <summary>Gets or sets the device pixels per logical unit: pixel offsets move by whole device pixels (0: no rounding).</summary>
        public double DeviceScale { get; set; }

        /// <summary>Gets whether an element of the chain can scroll at all (the press under the finger is held back then).</summary>
        public bool CanScroll => _links.Exists(static l => l.HasRange);

        /// <summary>Gets the number of elements in the chain (tests).</summary>
        public int Count => _links.Count;

        /// <summary>Gets the element an axis is latched to (handed over: the innermost one the last move scrolled), or null (tests and diagnostics).</summary>
        public DependencyObject GetLatched(Orientation axis)
        {
            int index = axis == Orientation.Vertical ? _latchY : _latchX;
            return index >= 0 ? _links[index].Element : null;
        }

        /// <summary>
        /// Gets how quickly a fling slows down (logical units per square millisecond): the <c>PanningDeceleration</c> of the
        /// scroll viewer the gesture is latched to (the innermost one before that), as WPF's inertia for a panned scroll viewer.
        /// </summary>
        public double Deceleration
        {
            get
            {
                int index = _latchY >= 0 ? _latchY : _latchX;
                if (index >= 0 && _links[index] is ScrollChaining.ViewerLink latched)
                {
                    return latched.Viewer.PanningDeceleration;
                }

                foreach (ScrollChaining.Link link in _links)
                {
                    if (link is ScrollChaining.ViewerLink viewer)
                    {
                        return viewer.Viewer.PanningDeceleration;
                    }
                }

                return 0.001;
            }
        }

        /// <summary>
        /// The chain a finger pans at a point of a root visual (logical units), starting from the element hit there:
        /// the scroll viewers (both axes unless the application restricted their <see cref="ScrollViewer.PanningMode"/>:
        /// <see cref="ScrollChaining.GetTouchAxes"/>) and <see cref="IScrollChainElement"/> controls that contain it, up
        /// to the root (a popup's root at most). Null when there is none.
        /// </summary>
        public static ScrollChain ForTouch(Visual root, Point point, DependencyObject hit)
        {
            var links = new List<ScrollChaining.Link>();
            for (DependencyObject d = hit; d is not null; d = ScrollChaining.Parent(d))
            {
                Add(links, d, root, point);
            }

            return links.Count > 0 ? new ScrollChain(links) : null;
        }

        /// <summary>The chain of the scrollable elements around an element (the element itself excluded).</summary>
        public static ScrollChain ForAncestors(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            var links = new List<ScrollChaining.Link>();
            for (DependencyObject d = ScrollChaining.Parent(element); d is not null; d = ScrollChaining.Parent(d))
            {
                Add(links, d, null, default);
            }

            return new ScrollChain(links);
        }

        private static void Add(List<ScrollChaining.Link> links, DependencyObject d, Visual root, Point point)
        {
            switch (d)
            {
                case ScrollViewer viewer:
                    ScrollChaining.GetTouchAxes(viewer, out bool horizontal, out bool vertical);
                    if (horizontal || vertical)
                    {
                        links.Add(new ScrollChaining.ViewerLink(viewer, horizontal, vertical));
                    }

                    break;
                case IScrollChainElement element:
                    Point position = default;
                    if (root is not null && d is Visual visual && root.IsAncestorOf(visual) && root.TransformToDescendant(visual) is { } transform)
                    {
                        position = transform.Transform(point);
                    }

                    links.Add(new ScrollChaining.ElementLink(element, position));
                    break;
            }
        }

        /// <summary>
        /// Locks the gesture to one axis when its first movement (from where the finger went down) is clearly along it:
        /// within about 26 degrees of an axis, the other axis does not move for the rest of the gesture (rails).
        /// </summary>
        public void SetRails(double dx, double dy)
        {
            _railY = Math.Abs(dy) >= 2 * Math.Abs(dx) && dy != 0;
            _railX = !_railY && Math.Abs(dx) >= 2 * Math.Abs(dy) && dx != 0;
        }

        /// <summary>The finger was lifted: the moves that follow are a fling (latched: it moves only what the gesture was latched to).</summary>
        public void EndGesture() => _ended = true;

        /// <summary>Scrolls by a distance in logical units (positive: towards the end); returns the parts not used.</summary>
        public Vector ScrollBy(Vector delta) =>
            new(ScrollBy(Orientation.Horizontal, delta.X), ScrollBy(Orientation.Vertical, delta.Y));

        /// <summary>Scrolls along one axis by a distance in logical units (positive: towards the end); returns the part not used.</summary>
        public double ScrollBy(Orientation axis, double delta) => ScrollBy(axis, delta, _ended);

        /// <summary>
        /// Scrolls along one axis by a distance in logical units (positive: towards the end), as a finger's move or as
        /// a fling (<paramref name="fling"/>: the policy's fling hand-over applies); returns the part not used.
        /// </summary>
        public double ScrollBy(Orientation axis, double delta, bool fling)
        {
            bool vertical = axis == Orientation.Vertical;
            if (delta == 0 || (vertical ? _railX : _railY))
            {
                return delta;
            }

            int latched = vertical ? _latchY : _latchX;
            if (fling ? Policy.HandOverFling : Policy.HandOverDuringPan)
            {
                // Handed over (Android's nested scrolling): the innermost element first (a pan handed over: from the
                // element under the finger; a fling after a latched pan: from what the pan was latched to), and what it
                // cannot use goes on outwards in the same move, to an element that keeps its pans at most.
                int first = Policy.HandOverDuringPan ? 0 : Math.Max(latched, 0);
                if (fling && !Policy.HandOverDuringPan && latched < 0)
                {
                    return delta;
                }

                double rest = delta;
                int scrolled = -1;
                for (int i = first; i < _links.Count && rest != 0; i++)
                {
                    double left = _links[i].Scroll(axis, rest, DeviceScale);
                    if (scrolled < 0 && Math.Abs(left - rest) > ScrollChaining.Epsilon)
                    {
                        scrolled = i;
                    }

                    rest = left;
                    if (!_links[i].Chains(axis))
                    {
                        break;
                    }
                }

                if (scrolled >= 0)
                {
                    if (vertical)
                    {
                        _latchY = scrolled;
                    }
                    else
                    {
                        _latchX = scrolled;
                    }
                }

                return rest;
            }

            if (latched >= 0)
            {
                // Latched: that element only, to its end (no hand-over in the middle of a gesture).
                return _links[latched].Scroll(axis, delta, DeviceScale);
            }

            if (_ended)
            {
                return delta;
            }

            for (int i = 0; i < _links.Count; i++)
            {
                double rest = _links[i].Scroll(axis, delta, DeviceScale);
                if (Math.Abs(rest - delta) > ScrollChaining.Epsilon)
                {
                    if (vertical)
                    {
                        _latchY = i;
                    }
                    else
                    {
                        _latchX = i;
                    }

                    return rest;
                }

                if (!_links[i].Chains(axis))
                {
                    // The application keeps pans here (overscroll-behavior: contain).
                    break;
                }
            }

            return delta;
        }
    }
}
