// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Diagnostics;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Input;
using WpfNt.Platform.Mobile;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Overscroll as a rubber band (<see cref="TouchOverscroll"/>, docs/WASM.md "Touch and the soft keyboard"): a pan step
/// that no element takes pulls the outermost scroll viewer at its end with UIScrollView's resistance, a step back takes
/// back the pull first, the finger lifted springs back (critically damped), a fling step not taken stops the fling and
/// bounces; the scroll position does not change: the content is moved by whole device pixels, which the renderer shifts
/// as a scroll, so the gap shows the real background. Backends opt in (<see cref="TouchOverscroll.Supported"/>);
/// <c>WPFNT_OVERSCROLL=off</c> turns it off.
/// </summary>
public sealed class OverscrollTests : ModernTest
{
    private static readonly Type WindowTarget = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.Resources.WindowRenderTargetResource", throwOnError: true)!;

    private static readonly Color Gap = Color.FromRgb(0x33, 0x66, 0xCC);
    private static readonly Color Row = Color.FromRgb(0xEE, 0xEE, 0xEE);

    private static double s_now;

    private static bool Verify
    {
        get => (bool)WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        set => WindowTarget.GetProperty("VerifyDirtyRegions", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
    }

    private static int VerifyFailures => (int)WindowTarget.GetProperty("VerifyFailures", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    // A page 300 high (its viewport) with 30 rows of 40: a blue background behind light rows with gaps of 2 between them.
    private static ScrollViewer Page(out StackPanel rows)
    {
        rows = new StackPanel();
        for (int i = 0; i < 30; i++)
        {
            rows.Children.Add(new Border { Height = 38, Margin = new Thickness(0, 0, 0, 2), Background = new SolidColorBrush(Row) });
        }

        return new ScrollViewer
        {
            Content = rows,
            Background = new SolidColorBrush(Gap),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    // Runs a test with overscroll supported (as the remote and browser backends) and the overscroll's clock in hand.
    private static void WithOverscroll(Action test, bool supported = true, bool disabled = false)
    {
        bool wasSupported = TouchOverscroll.Supported, wasDisabled = TouchOverscroll.Disabled;
        Func<double> clock = TouchOverscroll.Clock;
        TouchOverscroll.Supported = supported;
        TouchOverscroll.Disabled = disabled;
        s_now = 1000;
        TouchOverscroll.Clock = static () => s_now;
        try
        {
            test();
        }
        finally
        {
            TouchOverscroll.Cancel();
            TouchOverscroll.Supported = wasSupported;
            TouchOverscroll.Disabled = wasDisabled;
            TouchOverscroll.Clock = clock;
        }
    }

    // A finger at the element's center (logical units; a finger moving down drags the content down), in steps.
    private static TouchScrollTarget Drag(FrameworkElement at, double dy, int steps = 10)
    {
        var root = (Visual)PresentationSource.FromVisual(at).RootVisual;
        TouchScrollTarget target = TouchScrollTarget.Find(root, CenterOf(at), Windowing.Scale, null);
        True(target is not null, "a scrollable area under the finger");
        target.Begin(0, -dy / steps);
        Move(target, dy, steps);
        return target;
    }

    private static void Move(TouchScrollTarget target, double dy, int steps = 10)
    {
        for (int i = 0; i < steps; i++)
        {
            target.ScrollBy(0, -dy / steps);
            DoEvents();
        }
    }

    private static double ShownY(UIElement content) => content.RenderTransform is TranslateTransform t ? t.Y : 0;

    /// <summary>UIScrollView's resistance: about 0.55 of the finger at first, never the viewport; its inverse.</summary>
    [Test]
    public void Rubber_UIScrollViewResistance()
    {
        foreach (double d in new[] { 300.0, 800.0 })
        {
            foreach (double x in new[] { 1.0, 10.0, 100.0, 1000.0, 1e6 })
            {
                double expected = (1 - (1 / ((x * 0.55 / d) + 1))) * d;
                Near(expected, TouchOverscroll.Rubber(x, d), 1e-9);
                Near(-expected, TouchOverscroll.Rubber(-x, d), 1e-9);
                True(TouchOverscroll.Rubber(x, d) < d, "never the whole viewport");
                if (x < 1e5)
                {
                    Near(x, TouchOverscroll.Unrubber(TouchOverscroll.Rubber(x, d), d), 1e-6 * x);
                }
            }

            Near(0.55, TouchOverscroll.Rubber(0.01, d) / 0.01, 0.001);
        }
    }

    /// <summary>
    /// A finger dragging the page down at its top pulls it with resistance: the content moves by whole device pixels,
    /// the scroll position stays 0, the gap shows the page's background (opaque, every frame equal to a whole redraw
    /// and shifted as a scroll); the inner list at its top under the finger does not take the pull, the page does.
    /// </summary>
    [Test]
    public void Pull_AtTheTop_MovesTheOutermostContent_GapShowsTheBackground() => WithOverscroll(() =>
    {
        bool verify = Verify;
        Verify = true;
        try
        {
            ScrollViewer page = Page(out StackPanel rows);
            var inner = new ListBox { Height = 120 };
            for (int i = 0; i < 20; i++)
            {
                inner.Items.Add($"Item {i}");
            }

            rows.Children.Insert(1, inner);
            HeadlessWindow window = Host(page, 300, 300);
            int failures = VerifyFailures;
            long scrolled = RenderStatistics.ScrolledFrames;

            TouchScrollTarget target = Drag(inner, 100);
            TouchOverscroll overscroll = TouchOverscroll.Current;
            True(overscroll is not null, "the content is pulled");
            Equal(page, overscroll.Owner);
            Near(100, overscroll.Raw, 1e-6);
            Near(TouchOverscroll.Rubber(100, page.ViewportHeight), overscroll.Offset, 1e-6);
            Equal(0.0, page.VerticalOffset);
            double scale = Windowing.Scale;
            double shown = ShownY(overscroll.Content);
            Near(Math.Round(overscroll.Offset * scale) / scale, shown, 1e-9);

            DoEvents();
            int gap = (int)Math.Floor(shown * scale) - 1;
            True(gap > 10, $"a gap of {gap} px");
            for (int y = 0; y < gap; y += 5)
            {
                Equal(Gap, PixelAt(window, 150, y));
            }

            Equal(Row, PixelAt(window, 150, (int)Math.Ceiling(shown * scale) + 2));
            (byte[] pixels, _, _) = window.GetFrame().Value;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 255)
                {
                    True(false, $"a transparent pixel at {i / 4}");
                }
            }

            True(RenderStatistics.ScrolledFrames - scrolled >= 5, $"{RenderStatistics.ScrolledFrames - scrolled} frames shifted the content");
            Equal(failures, VerifyFailures);
            target.End();
        }
        finally
        {
            Verify = verify;
        }
    });

    /// <summary>A step back first takes back the pull; what is left beyond it scrolls the content.</summary>
    [Test]
    public void StepBack_TakesBackThePullFirst() => WithOverscroll(() =>
    {
        ScrollViewer page = Page(out _);
        Host(page, 300, 300);
        TouchScrollTarget target = Drag(page, 100);
        Near(100, TouchOverscroll.Current.Raw, 1e-6);

        Move(target, -40, 4);
        Near(60, TouchOverscroll.Current.Raw, 1e-6);
        Equal(0.0, page.VerticalOffset);

        Move(target, -100, 5);
        DoEvents();
        True(TouchOverscroll.Current is null, "the pull is taken back");
        Near(40, page.VerticalOffset, 1);
        Equal(0.0, ShownY((UIElement)page.Content));
        target.End();
        False(target.SpringsBack);
    });

    /// <summary>The finger lifted: a critically damped spring back (omega 0.016 per ms): past its peak at once, under 5% at 300 ms, over by 500 ms.</summary>
    [Test]
    public void Release_SpringsBack_CriticallyDamped() => WithOverscroll(() =>
    {
        ScrollViewer page = Page(out _);
        Host(page, 300, 300);
        TouchScrollTarget target = Drag(page, 120);
        TouchOverscroll overscroll = TouchOverscroll.Current;
        double from = overscroll.Offset;
        UIElement content = overscroll.Content;

        target.End();
        True(target.SpringsBack, "springs back: no fling");
        True(overscroll.IsSpringing);
        foreach (double t in new[] { 50.0, 100.0, 200.0, 300.0 })
        {
            s_now = 1000 + t;
            overscroll.Step();
            Near(TouchOverscroll.SpringAt(from, 0, t), overscroll.Offset, 1e-9);
        }

        True(overscroll.Offset < from * 0.05 && overscroll.Offset > 0, $"{overscroll.Offset:0.00} of {from:0.00} at 300 ms");
        s_now = 1500;
        overscroll.Step();
        True(TouchOverscroll.Current is null, "settled");
        Equal(0.0, ShownY(content));
        Equal(0.0, page.VerticalOffset);
    });

    /// <summary>A fling that reaches the end: the step not taken returns false (the backend stops the fling) and the content bounces at the fling's speed.</summary>
    [Test]
    public void Fling_ReachingTheEnd_StopsAndBounces() => WithOverscroll(() =>
    {
        ScrollViewer page = Page(out _);
        Host(page, 300, 300);
        page.ScrollToVerticalOffset(page.ScrollableHeight - 200);
        DoEvents();

        // A finger flicked up (the content goes on up) and lifted.
        TouchScrollTarget target = Drag(page, -20, 2);
        target.End();
        False(target.SpringsBack);
        var fling = new TouchFling(0, -3, target.Deceleration, 0);
        bool taken = true;
        double t = 0;
        while (taken)
        {
            t += 16;
            s_now = 1000 + t;
            True(fling.Step(t, out _, out double dy), "the fling still moves when it reaches the end");
            taken = target.ScrollBy(0, -dy);
            DoEvents();
        }

        TouchOverscroll overscroll = TouchOverscroll.Current;
        True(overscroll is { IsSpringing: true }, "the content bounces");
        Near(page.ScrollableHeight, page.VerticalOffset, 1);
        s_now += 60;
        overscroll.Step();
        True(overscroll.Offset < -20, $"bounced up at the fling's speed ({overscroll.Offset:0.0})");
        s_now += 1000;
        overscroll.Step();
        True(TouchOverscroll.Current is null, "settled");
    });

    /// <summary><c>WPFNT_OVERSCROLL=off</c>, or a backend that does not drive it: the pan at the end is not taken, nothing moves.</summary>
    [Test]
    public void OffSwitch_AndUnsupportedBackends_NoPull()
    {
        foreach ((bool supported, bool disabled) in new[] { (true, true), (false, false) })
        {
            WithOverscroll(() =>
            {
                ScrollViewer page = Page(out _);
                Host(page, 300, 300);
                var root = (Visual)PresentationSource.FromVisual(page).RootVisual;
                TouchScrollTarget target = TouchScrollTarget.Find(root, CenterOf(page), Windowing.Scale, null);
                target.Begin(0, -10);
                False(target.ScrollBy(0, -10), "not taken");
                True(TouchOverscroll.Current is null);
                Equal(0.0, ShownY((UIElement)page.Content));
                target.End();
                False(target.SpringsBack);
                CloseWindows();
            }, supported, disabled);
        }
    }

    /// <summary>
    /// The scroll layer of the wheel of the remote and browser backends (<see cref="ScrollInput.NoteWheel"/>) has a
    /// quarter of a viewport above and below; a finger on that viewport replaces it with a finger's (one viewport).
    /// </summary>
    [Test]
    public void ScrollLayer_WheelMarginIsAQuarter_AFingerWidensIt()
    {
        Type layerType = typeof(Visual).Assembly.GetType("MS.Internal.WpfNt.Composition.ScrollLayer", throwOnError: true)!;
        PropertyInfo last = layerType.GetProperty("LastCreated", BindingFlags.Static | BindingFlags.NonPublic)!;
        ScrollInput.Reset();
        try
        {
            ScrollViewer page = Page(out _);
            HeadlessWindow window = Host(page, 300, 300);
            ScrollInput.NoteWheel();
            window.Wheel(150, 150, -1);
            DoEvents();
            var (viewport, extent, wheel) = ((System.Drawing.Rectangle, System.Drawing.Rectangle, bool))last.GetValue(null)!;
            True(wheel, "made for the wheel");
            True(extent.Height >= viewport.Height * 1.5 && extent.Height < (viewport.Height * 1.5) + 32, $"extent {extent.Height} for a viewport of {viewport.Height}");

            long widened = RenderStatistics.ScrollLayerReleasesFor(ScrollLayerRelease.Widened);
            ScrollInput.NoteTouchPan();
            page.ScrollToVerticalOffset(page.VerticalOffset + 30);
            DoEvents();
            page.ScrollToVerticalOffset(page.VerticalOffset + 30);
            DoEvents();
            Equal(widened + 1, RenderStatistics.ScrollLayerReleasesFor(ScrollLayerRelease.Widened));
            (viewport, extent, wheel) = ((System.Drawing.Rectangle, System.Drawing.Rectangle, bool))last.GetValue(null)!;
            False(wheel, "a finger's layer");
            True(extent.Height >= viewport.Height * 2.9, $"extent {extent.Height} for a viewport of {viewport.Height}");
        }
        finally
        {
            ScrollInput.Reset();
        }
    }

    private static void False(bool condition, string message = "expected false") => True(!condition, message);
}
