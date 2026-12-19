// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Mobile;
using WpfNt.Platform.Windowing;
using WpfNt.Windows.Input;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The core touch recognizer (<see cref="TouchGestures"/>, docs/TOUCH.md), as every touch target uses it: the device of
/// the mouse input made from a finger (<c>MouseEventArgs.StylusDevice</c>), taps and double taps, a pan that scrolls the
/// scroll viewer and its fling, a long press as a right click with the system gestures, and two fingers: WPF's
/// <c>ManipulationDelta.Scale</c> on an element with <c>IsManipulationEnabled</c>, else Ctrl+wheel notches only to an
/// element that zooms with the wheel, never a scroll viewer. Modelled on WinForms NT's PointerSourceTests, PinchTests and
/// WaylandTouchTests. Two paths: the touch-first backends' (a host as the remote and browser backends', with their pan
/// targets and the events' own times) and the desktop backends' (raw fingers through <c>OnTouch</c>: Wayland).
/// </summary>
public sealed class TouchGestureTests : ModernTest
{
    /// <summary>A touch-first backend's side (as RemoteTouchInput and BrowserTouchInput): one headless window, scale 1.</summary>
    private sealed class TestHost(HeadlessWindow window) : ITouchGestureHost
    {
        private PresentationSource Source => Windowing.Windows.Contains(window) ? PresentationSourceOf(window) : null;

        public double Scale => 1;

        public object WindowAt(double x, double y) => window;

        public PresentationSource SourceOf(object w) => Source;

        public Point ToClient(object w, double x, double y) => new(x, y);

        public double WindowScale(object w) => 1;

        public void SendPointer(int kind, double x, double y, int button, int time, int clicks)
        {
            PointerButton b = button == 2 ? PointerButton.Right : PointerButton.Left;
            var client = (IPlatformWindowClient)Source;
            PointerEvent e = kind switch
            {
                0 => new PointerEvent(PointerEventKind.Move, x, y, PointerButton.None, 0, 0, 0, KeyModifiers.None, time),
                1 => new PointerEvent(PointerEventKind.ButtonDown, x, y, b, clicks, 0, 0, KeyModifiers.None, time),
                _ => new PointerEvent(PointerEventKind.ButtonUp, x, y, b, 1, 0, 0, KeyModifiers.None, time),
            };
            client.OnPointer(e with { Source = PointerSource.Touch });
            if (kind == 0)
            {
                Mouse.PrimaryDevice.Synchronize();
            }
        }

        public void Leave() => ((IPlatformWindowClient)Source)?.OnPointer(new PointerEvent(PointerEventKind.Leave, 0, 0, PointerButton.None, 0, 0, 0, KeyModifiers.None, 0) { Source = PointerSource.Touch });

        public ITouchPanTarget FindPan(object w, Visual root, Point client, Action<int> wheel) => TouchPanTarget.Find(root, client, 1, wheel);
    }

    private static PresentationSource PresentationSourceOf(HeadlessWindow window) =>
        PresentationSource.CurrentSources.OfType<PresentationSource>().First(s => s is MS.Internal.WpfNt.Hosting.PlatformPresentationSource p && p.Window == window);

    private static Point Center(FrameworkElement element) => CenterOf(element);

    /// <summary>A tap clicks a button, as touch: the mouse events carry the touch stylus device, the system gesture is Tap.</summary>
    [Test]
    public void Tap_ClicksAButton_TheMouseEventsCarryTheTouchStylusDevice()
    {
        var button = new Button { Content = "Tap", Width = 120, Height = 40 };
        int clicks = 0;
        StylusDevice down = null;
        var gestures = new List<SystemGesture>();
        var touches = new List<string>();
        button.Click += (_, _) => clicks++;
        button.PreviewMouseLeftButtonDown += (_, e) => down = e.StylusDevice;
        button.StylusSystemGesture += (_, e) => gestures.Add(e.SystemGesture);
        button.TouchDown += (_, _) => touches.Add("down");
        button.TouchUp += (_, _) => touches.Add("up");
        HeadlessWindow window = Host(button, 300, 200);
        Point at = Center(button);

        // Through the desktop backends' path (Wayland: raw fingers to OnTouch).
        window.Tap(at.X, at.Y);
        DoEvents();
        Equal(1, clicks);
        True(down is not null, "the press carries a stylus device");
        Equal(TabletDeviceType.Touch, down.TabletDevice.Type);
        True(gestures.Contains(SystemGesture.Tap), $"a Tap gesture ({string.Join(",", gestures)})");
        Equal("down,up", string.Join(",", touches));

        // The mouse itself: no stylus device.
        StylusDevice mouse = null;
        bool seen = false;
        button.PreviewMouseLeftButtonDown += (_, e) => { seen = true; mouse = e.StylusDevice; };
        window.Click(at.X, at.Y);
        DoEvents();
        True(seen && mouse is null, "a mouse click has no stylus device");
        Equal(2, clicks);
    }

    /// <summary>A pen delivered as the mouse (the web pages' pen pointers) carries the pen's stylus device.</summary>
    [Test]
    public void PenAsTheMouse_CarriesThePensStylusDevice()
    {
        var border = new Border { Width = 200, Height = 100, Background = Brushes.LightGray };
        StylusDevice device = null;
        border.MouseLeftButtonDown += (_, e) => device = e.StylusDevice;
        HeadlessWindow window = Host(border, 300, 200);
        Point at = Center(border);
        var client = (IPlatformWindowClient)PresentationSourceOf(window);
        client.OnPointer(new PointerEvent(PointerEventKind.Move, at.X, at.Y, PointerButton.None, 0, 0, 0, KeyModifiers.None, Environment.TickCount) { Source = PointerSource.Pen });
        client.OnPointer(new PointerEvent(PointerEventKind.ButtonDown, at.X, at.Y, PointerButton.Left, 1, 0, 0, KeyModifiers.None, Environment.TickCount) { Source = PointerSource.Pen });
        client.OnPointer(new PointerEvent(PointerEventKind.ButtonUp, at.X, at.Y, PointerButton.Left, 1, 0, 0, KeyModifiers.None, Environment.TickCount) { Source = PointerSource.Pen });
        DoEvents();
        True(device is not null, "the pen's press carries a stylus device");
        Equal(TabletDeviceType.Stylus, device.TabletDevice.Type);
    }

    /// <summary>Two taps close in time and place are a double click, counted from when the fingers went down.</summary>
    [Test]
    public void DoubleTap_IsADoubleClick()
    {
        var border = new Border { Width = 200, Height = 100, Background = Brushes.LightGray };
        var counts = new List<int>();
        border.MouseLeftButtonDown += (_, e) => counts.Add(e.ClickCount);
        HeadlessWindow window = Host(border, 300, 200);
        var gestures = new TouchGestures(new TestHost(window));
        Point at = Center(border);
        int t = Environment.TickCount;
        gestures.Down(1, at.X, at.Y, t);
        gestures.Up(1, at.X, at.Y, t + 60);
        gestures.Down(2, at.X + 3, at.Y + 2, t + 160);
        gestures.Up(2, at.X + 3, at.Y + 2, t + 220);
        DoEvents();
        Equal("1,2", string.Join(",", counts));
    }

    private static (ScrollViewer Page, Border Zoomer, Border Plain) Page()
    {
        var rows = new StackPanel();
        var zoomer = new Border { Height = 150, Background = Brushes.LightBlue };
        var plain = new Border { Height = 150, Background = Brushes.LightYellow };
        rows.Children.Add(zoomer);
        rows.Children.Add(plain);
        for (int i = 0; i < 40; i++)
        {
            rows.Children.Add(new Border { Height = 40, Background = i % 2 == 0 ? Brushes.White : Brushes.AliceBlue });
        }

        var page = new ScrollViewer { Content = rows, Width = 300, Height = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return (page, zoomer, plain);
    }

    /// <summary>A drag on a scroll viewer pans it (no click), and a lift while moving flings it further.</summary>
    [Test]
    public void Pan_ScrollsTheScrollViewer_AndTheLiftFlingsIt()
    {
        (ScrollViewer page, _, Border plain) = Page();
        int downs = 0;
        page.PreviewMouseLeftButtonDown += (_, _) => downs++;
        HeadlessWindow window = Host(page, 300, 400);
        var gestures = new TouchGestures(new TestHost(window));
        Point at = Center(plain);
        int t = Environment.TickCount;
        gestures.Down(1, at.X, 300, t);
        for (int i = 1; i <= 12; i++)
        {
            gestures.Move(1, at.X, 300 - (i * 15), t + (i * 10));
        }

        DoEvents();
        double panned = page.VerticalOffset;
        True(panned > 120, $"the page follows the finger ({panned})");
        gestures.Up(1, at.X, 300 - 180, t + 125);
        True(gestures.IsFlinging, "a lift while moving flings");
        DoEvents(400);
        True(page.VerticalOffset > panned + 20, $"the fling goes on ({panned} -> {page.VerticalOffset})");
        Equal(0, downs);
    }

    /// <summary>A long press on an element with a context menu opens it (a right click), with HoldEnter; no left click.</summary>
    [Test]
    public void LongPress_OpensTheContextMenu_AsARightClick()
    {
        var border = new Border { Width = 200, Height = 100, Background = Brushes.LightGray, ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "Copy" } } } };
        int rights = 0;
        int lefts = 0;
        bool opening = false;
        var gestures = new List<SystemGesture>();
        border.MouseRightButtonUp += (_, _) => rights++;
        border.MouseLeftButtonDown += (_, _) => lefts++;
        border.ContextMenuOpening += (_, _) => opening = true;
        border.StylusSystemGesture += (_, e) => gestures.Add(e.SystemGesture);
        HeadlessWindow window = Host(border, 300, 200);
        var recognizer = new TouchGestures(new TestHost(window));
        Point at = Center(border);
        int t = Environment.TickCount;
        recognizer.Down(1, at.X, at.Y, t);
        DoEvents(TouchGestures.LongPressMs + 150);
        True(rights == 1, $"a right click ({rights})");
        True(opening, "the context menu opens");
        True(gestures.Contains(SystemGesture.HoldEnter) && gestures.Contains(SystemGesture.RightTap), $"HoldEnter and RightTap ({string.Join(",", gestures)})");
        recognizer.Up(1, at.X, at.Y, t + TouchGestures.LongPressMs + 200);
        DoEvents();
        Equal(0, lefts);
        border.ContextMenu.IsOpen = false;
        DoEvents();
    }

    // Two fingers spread from 40 apart to 160 (four times: log 4 / log 1.2 = 7 notches) around a point.
    private static void Spread(Action<int, double, double, int> down, Action<int, double, double, int> move, Action<int, double, double, int> up, Point at, int t)
    {
        down(1, at.X - 20, at.Y, t);
        down(2, at.X + 20, at.Y, t + 10);
        for (int i = 1; i <= 12; i++)
        {
            move(1, at.X - 20 - (i * 5), at.Y, t + 10 + (i * 10));
            move(2, at.X + 20 + (i * 5), at.Y, t + 10 + (i * 10));
        }

        up(1, at.X - 80, at.Y, t + 200);
        up(2, at.X + 80, at.Y, t + 210);
    }

    /// <summary>
    /// A pinch over an element that zooms with the wheel (a MouseWheel handler): Ctrl+wheel notches at the fingers'
    /// midpoint, and the page around it does not scroll; over a part of the page that does not zoom, nothing scrolls.
    /// </summary>
    [Test]
    public void Pinch_GoesToTheZoomingElement_NeverScrollsThePage()
    {
        (ScrollViewer page, Border zoomer, Border plain) = Page();
        var notches = new List<(int Delta, ModifierKeys Modifiers)>();
        zoomer.MouseWheel += (_, e) => notches.Add((e.Delta, Keyboard.Modifiers));
        int clicks = 0;
        page.PreviewMouseLeftButtonUp += (_, _) => clicks++;
        HeadlessWindow window = Host(page, 300, 400);
        page.ScrollToVerticalOffset(0);
        DoEvents();
        var gestures = new TouchGestures(new TestHost(window));
        int t = Environment.TickCount;
        Spread(gestures.Down, gestures.Move, gestures.Up, Center(zoomer), t);
        DoEvents();
        True(notches.Count >= 6 && notches.All(n => n.Delta == 120), $"zoom-in notches ({notches.Count})");
        True(notches.All(n => (n.Modifiers & ModifierKeys.Control) != 0), "with Ctrl down");
        True((Keyboard.Modifiers & ModifierKeys.Control) == 0, "Ctrl up again");
        Near(0, page.VerticalOffset, 0.01);

        // Over the plain part: no element zooms, the page does not scroll.
        notches.Clear();
        Spread(gestures.Down, gestures.Move, gestures.Up, Center(plain), t + 1000);
        DoEvents();
        Equal(0, notches.Count);
        Near(0, page.VerticalOffset, 0.01);
        Equal(0, clicks);

        // The same on the desktop backends' path (raw fingers through OnTouch).
        Point z = Center(zoomer);
        Spread((id, x, y, _) => window.Touch(TouchEventKind.Down, id, x, y, id == 1), (id, x, y, _) => window.Touch(TouchEventKind.Move, id, x, y, id == 1),
            (id, x, y, _) => window.Touch(TouchEventKind.Up, id, x, y, id == 1), z, 0);
        DoEvents();
        True(notches.Count >= 6, $"notches through OnTouch ({notches.Count})");
        Near(0, page.VerticalOffset, 0.01);
    }

    /// <summary>A first finger that pans a little before the second lands: the pan is abandoned (no fling), the fingers pinch.</summary>
    [Test]
    public void Pinch_AfterTheFirstFingerMoved_AbandonsItsPan()
    {
        (ScrollViewer page, Border zoomer, _) = Page();
        var notches = new List<int>();
        zoomer.MouseWheel += (_, e) => notches.Add(e.Delta);
        HeadlessWindow window = Host(page, 300, 400);
        var gestures = new TouchGestures(new TestHost(window));
        Point at = Center(zoomer);
        int t = Environment.TickCount;
        gestures.Down(1, at.X - 20, at.Y, t);
        gestures.Move(1, at.X - 20, at.Y - 12, t + 16);
        gestures.Move(1, at.X - 20, at.Y - 20, t + 32);
        DoEvents();
        double panned = page.VerticalOffset;
        gestures.Down(2, at.X + 20, at.Y - 20, t + 40);
        for (int i = 1; i <= 10; i++)
        {
            gestures.Move(1, at.X - 20 - (i * 6), at.Y - 20, t + 40 + (i * 10));
            gestures.Move(2, at.X + 20 + (i * 6), at.Y - 20, t + 40 + (i * 10));
        }

        gestures.Up(1, at.X - 80, at.Y - 20, t + 160);
        gestures.Up(2, at.X + 80, at.Y - 20, t + 170);
        True(!(gestures.IsFlinging), "no fling");
        DoEvents(100);
        True(notches.Count >= 5, $"the fingers pinch ({notches.Count})");
        Near(panned, page.VerticalOffset, 0.01);
    }

    /// <summary>Two fingers on an element with IsManipulationEnabled: WPF's manipulation scales; no Ctrl+wheel notches.</summary>
    [Test]
    public void Pinch_OnAManipulatedElement_IsManipulationDeltaScale()
    {
        var canvas = new Border { Width = 300, Height = 300, Background = Brushes.LightGreen, IsManipulationEnabled = true };
        double scale = 1;
        int notches = 0;
        bool started = false;
        canvas.ManipulationStarted += (_, _) => started = true;
        canvas.ManipulationDelta += (_, e) => scale *= e.DeltaManipulation.Scale.X;
        canvas.MouseWheel += (_, _) => notches++;
        HeadlessWindow window = Host(canvas, 320, 320);
        Point at = Center(canvas);
        window.Touch(TouchEventKind.Down, 1, at.X - 20, at.Y, true);
        window.Touch(TouchEventKind.Down, 2, at.X + 20, at.Y, false);
        DoEvents();
        for (int i = 1; i <= 10; i++)
        {
            window.Touch(TouchEventKind.Move, 1, at.X - 20 - (i * 6), at.Y, true);
            window.Touch(TouchEventKind.Move, 2, at.X + 20 + (i * 6), at.Y, false);
            DoEvents(16);
        }

        window.Touch(TouchEventKind.Up, 1, at.X - 80, at.Y, true);
        window.Touch(TouchEventKind.Up, 2, at.X + 80, at.Y, false);
        DoEvents(50);
        True(started, "the manipulation started");
        True(scale > 2, $"ManipulationDelta.Scale ({scale:0.00})");
        Equal(0, notches);
    }

    /// <summary>Which elements take a pinch's notches: the zooming ones, not the ones that only scroll.</summary>
    [Test]
    public void TakesPinch_TheZoomingElements()
    {
        var handled = new Border();
        handled.MouseWheel += (_, _) => { };
        True(TouchGestures.TakesPinch(handled), "a MouseWheel handler");
        True(TouchGestures.TakesPinch(new OrgChart()), "OrgChart");
        True(TouchGestures.TakesPinch(new GanttView()), "GanttView");
        True(TouchGestures.TakesPinch(new MapView()), "MapView");
        True(TouchGestures.TakesPinch(new FlowDocumentScrollViewer()), "FlowDocumentScrollViewer");
        True(!(TouchGestures.TakesPinch(new ScrollViewer())), "ScrollViewer");
        True(!(TouchGestures.TakesPinch(new ListBox())), "ListBox");
        True(!(TouchGestures.TakesPinch(new TextBox())), "TextBox");
        True(!(TouchGestures.TakesPinch(new Border())), "Border");
    }
}
