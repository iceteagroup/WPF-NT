// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Platform.Windows;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Window icons, cursors, <c>WindowChrome</c>, touch input and the TSF text store's document: the platform-neutral
/// parts (through the headless platform) and the native Windows backend's pure logic. The Windows parts themselves run
/// in .github/workflows/wpfnt-windows.yml (input <c>native_only</c>).
/// </summary>
public sealed class NativeWindowFeatureTests : ModernTest
{
    // A cursor file (ICONDIR type 2) with one 32x32 32-bit DIB image and its hot spot.
    internal static byte[] CursorFileBytes(int hotX = 3, int hotY = 5, int type = 2)
    {
        const int size = 32;
        int dibSize = 40 + (size * size * 4) + (size * size / 8);
        var data = new byte[6 + 16 + dibSize];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), (ushort)type);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 1);
        Span<byte> entry = data.AsSpan(6, 16);
        entry[0] = size;
        entry[1] = size;
        BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], (ushort)hotX);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], (ushort)hotY);
        BinaryPrimitives.WriteInt32LittleEndian(entry[8..], dibSize);
        BinaryPrimitives.WriteInt32LittleEndian(entry[12..], 22);
        Span<byte> dib = data.AsSpan(22);
        BinaryPrimitives.WriteInt32LittleEndian(dib, 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib[4..], size);
        BinaryPrimitives.WriteInt32LittleEndian(dib[8..], size * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(dib[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib[14..], 32);
        for (int i = 0; i < size * size; i++)
        {
            // Opaque magenta: B, G, R, A.
            dib[40 + (i * 4)] = 0xFF;
            dib[40 + (i * 4) + 2] = 0xFF;
            dib[40 + (i * 4) + 3] = 0xFF;
        }

        return data;
    }

    // An animated cursor (RIFF ACON) with the given frames.
    internal static byte[] AnimatedCursorBytes(int frames)
    {
        using var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(0);
        writer.Write("ACON"u8);
        writer.Write("anih"u8);
        writer.Write(36);
        writer.Write(36);
        writer.Write(frames);
        writer.Write(frames);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(6); // jiffies
        writer.Write(1); // AF_ICON
        writer.Write("LIST"u8);
        long sizeAt = stream.Position;
        writer.Write(0);
        writer.Write("fram"u8);
        for (int i = 0; i < frames; i++)
        {
            byte[] frame = CursorFileBytes(i, i);
            writer.Write("icon"u8);
            writer.Write(frame.Length);
            writer.Write(frame);
        }

        long end = stream.Position;
        stream.Position = sizeAt;
        writer.Write((int)(end - sizeAt - 4));
        stream.Position = 4;
        writer.Write((int)(end - 8));
        writer.Flush();
        return stream.ToArray();
    }

    [Test]
    public void CursorFiles_AreDescribed_AndOthersRefused()
    {
        CursorFileInfo cursor = CursorFile.Describe(CursorFileBytes(3, 5));
        True(cursor is { Animated: false, Steps: 1 });
        Equal(new CursorFrameInfo(32, 32, 3, 5, false), cursor.Frames[0]);

        // An icon used as a cursor: the hot spot is its center.
        Equal(new CursorFrameInfo(32, 32, 16, 16, false), CursorFile.Describe(CursorFileBytes(type: 1)).Frames[0]);

        CursorFileInfo animated = CursorFile.Describe(AnimatedCursorBytes(3));
        True(animated is { Animated: true, Steps: 3, DefaultRate: 6 });
        Equal(3, animated.Frames.Count);
        Equal(2, animated.Frames[2].HotspotX);

        Equal<CursorFileInfo>(null, CursorFile.Describe("not a cursor"u8));
        Equal<CursorFileInfo>(null, CursorFile.Describe(CursorFileBytes()[..30]));
        Throws<ArgumentException>(() => new PlatformCursorImage(new byte[] { 0, 0, 2, 0 }, false));
    }

    [Test]
    public void Cursors_FilesAndEveryStandardCursor_ReachThePlatformWindow()
    {
        var border = new Border { Width = 100, Height = 100, Background = Brushes.LightGray };
        HeadlessWindow window = Host(border, 200, 200);
        Point center = CenterOf(border);

        using var stream = new MemoryStream(CursorFileBytes(7, 9));
        var custom = new Cursor(stream);
        border.Cursor = custom;
        window.MouseMove(center.X, center.Y);
        DoEvents();
        True(window.CustomCursor is not null, "a cursor file reaches the platform window");
        Equal(7, window.CustomCursor.Info.Frames[0].HotspotX);

        border.Cursor = Cursors.Help;
        window.MouseMove(center.X + 1, center.Y);
        DoEvents();
        True(window.CustomCursor is null);
        Equal(PlatformCursor.Help, window.Cursor);

        (Cursor Cursor, PlatformCursor Platform)[] standard =
        [
            (Cursors.AppStarting, PlatformCursor.AppStarting), (Cursors.UpArrow, PlatformCursor.UpArrow), (Cursors.Pen, PlatformCursor.Pen),
            (Cursors.ScrollAll, PlatformCursor.ScrollAll), (Cursors.ScrollNS, PlatformCursor.ScrollNS), (Cursors.ScrollSE, PlatformCursor.ScrollSE),
            (Cursors.ArrowCD, PlatformCursor.ArrowCD), (Cursors.Wait, PlatformCursor.Wait), (Cursors.SizeNWSE, PlatformCursor.SizeNWSE),
        ];
        foreach ((Cursor c, PlatformCursor expected) in standard)
        {
            border.Cursor = c;
            window.MouseMove(center.X, center.Y + 1);
            window.MouseMove(center.X, center.Y);
            DoEvents();
            Equal(expected, window.Cursor);
        }

        Throws<ArgumentException>(() => new Cursor(new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6 })));

        // The Win32 ids of the cursors without IDC_ names (as WPF's Cursor loads them).
        Equal(32631, WindowsInput.ExtendedCursorId(PlatformCursor.Pen));
        Equal(32652, WindowsInput.ExtendedCursorId(PlatformCursor.ScrollNS));
        Equal(32663, WindowsInput.ExtendedCursorId(PlatformCursor.ArrowCD));
    }

    [Test]
    public void WindowIcon_ReachesThePlatformWindow_AndIsScaledToIconSizes()
    {
        var pixels = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++)
        {
            pixels[(i * 4) + 2] = 200;
            pixels[(i * 4) + 3] = 255;
        }

        var icon = BitmapSourceFrom(pixels, 4, 4);
        var window = new Window { Width = 120, Height = 80, Icon = icon, Content = new Border() };
        window.Show();
        DoEvents();
        HeadlessWindow host = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        Equal<(int, int)?>((4, 4), host.IconSize);
        window.Close();

        // An opaque square scaled up stays opaque and keeps its color.
        byte[] big = WindowsIcons.Scale(pixels, 4, 4, 32);
        Equal((byte)200, big[2]);
        Equal((byte)255, big[3]);
        Equal((byte)255, big[(32 * 32 * 4) - 1]);

        // A wide image (8x2 into 4x4: 4x1 at y 1.5) is centered: the rows above and below are transparent, the rows it
        // half covers half transparent; transparent pixels (every other column) do not darken the color.
        var wide = new byte[8 * 2 * 4];
        for (int i = 0; i < 16; i++)
        {
            wide[i * 4] = 100;
            wide[(i * 4) + 3] = i % 2 == 0 ? (byte)255 : (byte)0;
        }

        byte[] scaled = WindowsIcons.Scale(wide, 8, 2, 4);
        Equal((byte)0, scaled[3]);
        True(scaled[(4 * 4) + 3] is > 54 and < 74, $"half-covered, half-transparent pixel ({scaled[(4 * 4) + 3]})");
        Equal((byte)100, scaled[4 * 4]);
        Equal((byte)0, scaled[(12 * 4) + 3]);
    }

    private static System.Windows.Media.Imaging.BitmapSource BitmapSourceFrom(byte[] pixels, int width, int height) =>
        System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);

    [Test]
    public void DragMove_WithoutSystemMove_MovesTheWindowWithThePointer()
    {
        // OrderDialog's caption: a borderless window whose caption calls DragMove on MouseLeftButtonDown.
        var caption = new Border { Height = 40, Background = Brushes.Indigo, VerticalAlignment = VerticalAlignment.Top };
        int ups = 0, moves = 0;
        caption.MouseLeftButtonDown += (s, e) => ((Window)Window.GetWindow(caption)).DragMove();
        caption.MouseLeftButtonUp += (_, _) => ups++;
        caption.MouseMove += (_, _) => moves++;
        var window = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 300, Height = 200, Left = 100, Top = 80, Background = Brushes.White, Content = new Grid { Children = { caption } } };
        window.Show();
        DoEvents();
        HeadlessWindow host = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        Equal(new PixelPoint(100, 80), host.ScreenPosition);

        // DragMove with the button up throws, as on Win32.
        Throws<InvalidOperationException>(() => window.DragMove());

        // The headless platform has no system move (BeginMove false): the window follows the pointer.
        host.MouseMove(50, 20);
        host.MouseDown(50, 20);
        True(host.HasCapture, "the window has the pointer during the move");
        moves = 0;
        host.MouseMove(60, 25);
        Equal(new PixelPoint(110, 85), host.ScreenPosition);
        // The pointer stays where it was on the moved window: client positions are relative to its new place.
        host.MouseMove(80, 50);
        Equal(new PixelPoint(140, 115), host.ScreenPosition);
        Equal(0, moves);
        DoEvents();
        Equal(140.0, window.Left);
        Equal(115.0, window.Top);
        host.MouseUp(50, 20);
        Equal(1, ups);
        True(!host.HasCapture, "the capture ends with the move");
        host.MouseMove(70, 30);
        Equal(new PixelPoint(140, 115), host.ScreenPosition);
        True(moves > 0, "WPF gets the pointer again after the move");

        // Escape cancels the move: the window goes back.
        host.MouseDown(50, 20);
        host.MouseMove(150, 120);
        Equal(new PixelPoint(240, 215), host.ScreenPosition);
        host.KeyDown(0x1B);
        Equal(new PixelPoint(140, 115), host.ScreenPosition);
        host.MouseMove(160, 130);
        Equal(new PixelPoint(140, 115), host.ScreenPosition);
        host.MouseUp(160, 130);

        // A maximized window does not move (as WPF on Win32).
        window.WindowState = WindowState.Maximized;
        DoEvents();
        PixelPoint maximized = host.ScreenPosition;
        host.MouseDown(50, 20);
        host.MouseMove(90, 60);
        Equal(maximized, host.ScreenPosition);
        host.MouseUp(90, 60);
        window.Close();
    }

    [Test]
    public void WindowChrome_HitTestsCaptionBordersAndButtons_LikeWindowChromeWorker()
    {
        var maximize = new Button { Content = "[]", Width = 30, Height = 20, Command = SystemCommands.MaximizeWindowCommand };
        var close = new Button { Content = "x", Width = 30, Height = 20 };
        var grip = new Border { Width = 12, Height = 12, Background = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        WindowChrome.SetIsHitTestVisibleInChrome(maximize, true);
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        WindowChrome.SetResizeGripDirection(grip, ResizeGripDirection.BottomRight);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Children = { maximize, close } };
        var window = new Window
        {
            Width = 300,
            Height = 200,
            Left = 10,
            Top = 10,
            Background = Brushes.White,
            Content = new Grid { Children = { buttons, grip } },
        };
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => { }));
        WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = 30, ResizeBorderThickness = new Thickness(5), GlassFrameThickness = new Thickness(-1) });
        window.Show();
        DoEvents();
        HeadlessWindow host = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        True(host.Chrome is { SheetOfGlass: true }, "the platform window has custom chrome with a sheet of glass");
        True(host.Chrome is { CaptionHeight: 30, UseSystemCaptionButtons: true }, "the caption's height and the system's caption buttons (macOS: close, minimize, zoom)");

        Equal(PlatformHitTest.Caption, host.HitTest(100, 15));
        Equal(PlatformHitTest.Top, host.HitTest(100, 2));
        Equal(PlatformHitTest.TopLeft, host.HitTest(2, 2));
        Equal(PlatformHitTest.Left, host.HitTest(2, 20));
        Equal(PlatformHitTest.Right, host.HitTest(298, 100));
        Equal(PlatformHitTest.Bottom, host.HitTest(100, 198));
        Equal(PlatformHitTest.Client, host.HitTest(100, 100));
        // A disabled button is not hit (InputHitTest): the maximize command's binding enables it once commands are requeried.
        CommandManager.InvalidateRequerySuggested();
        DoEvents();
        True(maximize.IsEnabled, "the maximize button is enabled by its command binding");
        Point max = PointIn(maximize, new Point(15, 10));
        Equal(PlatformHitTest.MaximizeButton, host.HitTest(max.X, max.Y));
        Point closePoint = PointIn(close, new Point(15, 10));
        Equal(PlatformHitTest.Client, host.HitTest(closePoint.X, closePoint.Y));
        Point gripPoint = PointIn(grip, new Point(6, 6));
        Equal(PlatformHitTest.BottomRight, host.HitTest(gripPoint.X, gripPoint.Y));

        // A window the user cannot resize has no resize border (the caption's height stays the caption).
        window.ResizeMode = ResizeMode.NoResize;
        Equal(PlatformHitTest.Caption, host.HitTest(2, 20));
        Equal(PlatformHitTest.Client, host.HitTest(2, 100));
        window.ResizeMode = ResizeMode.CanResize;

        // Changing the chrome reaches the platform window; removing it gives the system's frame back.
        WindowChrome.GetWindowChrome(window).UseAeroCaptionButtons = false;
        WindowChrome.GetWindowChrome(window).GlassFrameThickness = new Thickness(0, 30, 0, 0);
        DoEvents();
        True(host.Chrome is { SheetOfGlass: false, GlassTop: 30 }, "glass changed");
        True(host.Chrome is { UseSystemCaptionButtons: false }, "a chrome without the system's caption buttons (UseAeroCaptionButtons) hides them");
        window.ClearValue(WindowChrome.WindowChromeProperty);
        DoEvents();
        Equal<PlatformWindowChrome>(null, host.Chrome);
        Equal(PlatformHitTest.Client, host.HitTest(100, 15));

        // SystemCommands (a custom title bar's buttons) act on the platform window: posted, as WM_SYSCOMMAND on Win32.
        SystemCommands.MaximizeWindow(window);
        Equal(WindowState.Normal, window.WindowState);
        DoEvents();
        Equal(WindowState.Maximized, window.WindowState);
        SystemCommands.RestoreWindow(window);
        DoEvents();
        Equal(WindowState.Normal, window.WindowState);
        SystemCommands.MinimizeWindow(window);
        DoEvents();
        Equal(WindowState.Minimized, window.WindowState);
        SystemCommands.RestoreWindow(window);
        DoEvents();
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        SystemCommands.CloseWindow(window);
        DoEvents();
        True(closed, "SystemCommands.CloseWindow closes the window");
        SystemCommands.CloseWindow(window);
        DoEvents();

        // Win32: the hit-test codes, the client rectangle on NonClientFrameEdges and the glass margins.
        Equal(9, WindowsInput.HitTestCode(PlatformHitTest.MaximizeButton));
        Equal(2, WindowsInput.HitTestCode(PlatformHitTest.Caption));
        Equal(17, WindowsInput.HitTestCode(PlatformHitTest.BottomRight));
        Equal((100, 208, 500, 400), WindowsInput.ChromeClientRect(100, 200, 500, 400, PlatformFrameEdges.Top, 8, 8));
        Equal((108, 200, 492, 392), WindowsInput.ChromeClientRect(100, 200, 500, 400, PlatformFrameEdges.Left | PlatformFrameEdges.Right | PlatformFrameEdges.Bottom, 8, 8));
        Equal((108, 208, 492, 392), WindowsInput.ChromeClientRect(100, 200, 500, 400, PlatformFrameEdges.None, 8, 8, maximized: true));
        Equal((108, 208, 492, 392), WindowsInput.ChromeClientRect(100, 200, 500, 400, PlatformFrameEdges.Top, 8, 8, maximized: true));
        Equal((-1, -1, -1, -1), WindowsInput.GlassMargins(new PlatformWindowChrome { SheetOfGlass = true }, 1.5, 8, 8));
        Equal((0, 0, 37, 0), WindowsInput.GlassMargins(new PlatformWindowChrome { GlassTop = 30, NonClientFrameEdges = PlatformFrameEdges.Top }, 1.5, 8, 8));

        // X11: _NET_WM_MOVERESIZE directions (the caption moves; the client area is WPF's).
        Equal<long?>(8, WpfNt.Platform.X11.X11Input.MoveResizeDirection(PlatformHitTest.Caption));
        Equal<long?>(0, WpfNt.Platform.X11.X11Input.MoveResizeDirection(PlatformHitTest.TopLeft));
        Equal<long?>(4, WpfNt.Platform.X11.X11Input.MoveResizeDirection(PlatformHitTest.BottomRight));
        Equal<long?>(7, WpfNt.Platform.X11.X11Input.MoveResizeDirection(PlatformHitTest.Left));
        Equal<long?>(null, WpfNt.Platform.X11.X11Input.MoveResizeDirection(PlatformHitTest.MaximizeButton));
        Equal<long?>(null, WpfNt.Platform.X11.X11Input.MoveResizeDirection(PlatformHitTest.Client));
    }

    [Test]
    public void Touch_RaisesTouchEvents_AndThePrimaryFingerClicks()
    {
        var button = new Button { Content = "Tap", Width = 80, Height = 30 };
        var area = new Border { Width = 120, Height = 80, Background = Brushes.LightBlue };
        var panel = new StackPanel { Children = { button, area } };
        HeadlessWindow window = Host(panel, 300, 200);
        int clicks = 0, downs = 0, ups = 0, moves = 0;
        button.Click += (_, _) => clicks++;
        button.TouchDown += (_, _) => downs++;
        button.TouchUp += (_, _) => ups++;
        button.TouchMove += (_, _) => moves++;

        Point b = CenterOf(button);
        window.Touch(TouchEventKind.Down, 7, b.X, b.Y);
        DoEvents();
        window.Touch(TouchEventKind.Move, 7, b.X + 2, b.Y);
        window.Touch(TouchEventKind.Up, 7, b.X + 2, b.Y);
        DoEvents();
        Equal(1, downs);
        Equal(1, ups);
        True(moves >= 1, "TouchMove");
        Equal(1, clicks);

        // A handled TouchDown is not promoted to the mouse.
        area.TouchDown += (_, e) => e.Handled = true;
        int areaMouse = 0;
        area.MouseLeftButtonDown += (_, _) => areaMouse++;
        Point a = CenterOf(area);
        window.Tap(a.X, a.Y, 8);
        DoEvents();
        Equal(0, areaMouse);

        // A second finger is touch only; both are tracked while down.
        window.Touch(TouchEventKind.Down, 9, b.X, b.Y);
        window.Touch(TouchEventKind.Down, 10, a.X, a.Y, primary: false);
        DoEvents();
        True(button.AreAnyTouchesOver && area.AreAnyTouchesOver, "both fingers are down");
        window.Touch(TouchEventKind.Cancel, 10, a.X, a.Y, primary: false);
        DoEvents();
        True(!area.AreAnyTouchesOver, "the canceled finger is gone");
        window.Touch(TouchEventKind.Up, 9, b.X, b.Y);
        DoEvents();
        Equal(2, clicks);

        // Manipulations: an element with IsManipulationEnabled gets the finger's translation, not the mouse.
        var target = new Border { Width = 60, Height = 60, Background = Brushes.Orange, IsManipulationEnabled = true };
        panel.Children.Add(target);
        DoEvents();
        double translated = 0;
        int targetMouse = 0;
        target.ManipulationDelta += (_, e) => translated += e.DeltaManipulation.Translation.X;
        target.MouseLeftButtonDown += (_, _) => targetMouse++;
        Point t = CenterOf(target);
        window.Touch(TouchEventKind.Down, 11, t.X, t.Y);
        for (int i = 1; i <= 10; i++)
        {
            window.Touch(TouchEventKind.Move, 11, t.X + (i * 6), t.Y);
            Wait(15);
        }

        window.Touch(TouchEventKind.Up, 11, t.X + 60, t.Y);
        DoEvents();
        True(translated > 20, $"manipulation translated {translated}");
        Equal(0, targetMouse);

        // Two fingers moving apart scale the element (a pinch), the second finger not promoted.
        double scaled = 1;
        target.ManipulationDelta += (_, e) => scaled *= e.DeltaManipulation.Scale.X;
        Point c = CenterOf(target);
        window.Touch(TouchEventKind.Down, 21, c.X - 10, c.Y);
        window.Touch(TouchEventKind.Down, 22, c.X + 10, c.Y, primary: false);
        for (int i = 1; i <= 10; i++)
        {
            window.Touch(TouchEventKind.Move, 21, c.X - 10 - (i * 3), c.Y);
            window.Touch(TouchEventKind.Move, 22, c.X + 10 + (i * 3), c.Y, primary: false);
            Wait(15);
        }

        window.Touch(TouchEventKind.Up, 22, c.X + 40, c.Y, primary: false);
        window.Touch(TouchEventKind.Up, 21, c.X - 40, c.Y);
        DoEvents();
        True(scaled > 1.3, $"pinch scaled {scaled}");
        Equal(0, targetMouse);

        // Win32: the touch event of each pointer message.
        Equal(TouchEventKind.Down, WindowsInput.TouchKind(0x0246, 0x2000).Value);
        Equal(TouchEventKind.Move, WindowsInput.TouchKind(0x0245, 0).Value);
        Equal(TouchEventKind.Cancel, WindowsInput.TouchKind(0x0247, 0x8000).Value);
        Equal(TouchEventKind.Up, WindowsInput.TouchKind(0x0247, 0).Value);
        Equal<TouchEventKind?>(null, WindowsInput.TouchKind(0x0249, 0));
    }

    [Test]
    public void Touch_TwoFingers_PinchScalesAndRotates_AsTheBackendsReportThem()
    {
        // The Windows probe's element (tests/WPF-NT/Apps/HelloWindow/NativeProbe.cs): a manipulated element in an area
        // that is the manipulation container, on a 150 % window (touch points are device pixels).
        var target = new Border { Width = 160, Height = 120, Background = Brushes.Orange, IsManipulationEnabled = true, RenderTransform = new MatrixTransform() };
        var area = new Canvas { Width = 400, Height = 300, Background = Brushes.White, Children = { target } };
        Canvas.SetLeft(target, 120);
        Canvas.SetTop(target, 90);
        HeadlessWindow window = Host(area, 400, 300);
        window.ChangeScale(1.5);
        DoEvents();
        double scale = 1, rotation = 0, moved = 0;
        int deltas = 0, completed = 0, targetMouse = 0;
        target.ManipulationStarting += (_, e) =>
        {
            e.ManipulationContainer = area;
            e.Mode = ManipulationModes.All;
        };
        target.ManipulationDelta += (_, e) =>
        {
            deltas++;
            scale *= e.DeltaManipulation.Scale.X;
            rotation += e.DeltaManipulation.Rotation;
            moved += e.DeltaManipulation.Translation.X;
        };
        target.ManipulationCompleted += (_, _) => completed++;
        target.MouseLeftButtonDown += (_, _) => targetMouse++;
        Point center = CenterOf(target);
        double cx = center.X * 1.5, cy = center.Y * 1.5;

        // A pinch as WM_POINTER reports two contacts (InjectTouchInput frames): both go down, then each frame has one
        // update per contact; the fingers move apart horizontally from 40 to 160 device pixels.
        Pinch(cx, cy, 40, 160, interleaved: true);
        Equal(1, completed);
        True(scale > 1.3, $"WM_POINTER pinch scaled {scale} ({deltas} deltas)");
        True(Math.Abs(moved) < 10, $"a symmetric pinch does not translate ({moved})");
        Equal(0, targetMouse);

        // As Android and iOS report them: one event per frame with every finger's (absolute) position, the second
        // finger's move first; the fingers move together (a pinch closing).
        scale = 1;
        Pinch(cx, cy, 200, 80, interleaved: false);
        Equal(2, completed);
        True(scale < 0.75, $"frame-batched pinch closed to {scale}");

        // Rotation: two fingers 120 device pixels apart turn a quarter turn around their center.
        rotation = 0;
        scale = 1;
        window.Touch(TouchEventKind.Down, 41, cx - 60, cy);
        window.Touch(TouchEventKind.Down, 42, cx + 60, cy, primary: false);
        for (int i = 1; i <= 15; i++)
        {
            double angle = Math.PI / 2 * i / 15;
            double dx = 60 * Math.Cos(angle), dy = 60 * Math.Sin(angle);
            window.Touch(TouchEventKind.Move, 41, cx - dx, cy - dy);
            window.Touch(TouchEventKind.Move, 42, cx + dx, cy + dy, primary: false);
            Wait(16);
        }

        window.Touch(TouchEventKind.Up, 42, cx, cy + 60, primary: false);
        window.Touch(TouchEventKind.Up, 41, cx, cy - 60);
        DoEvents();
        True(rotation > 70 && rotation < 110, $"rotated {rotation} degrees");
        True(Math.Abs(scale - 1) < 0.05, $"a rotation does not scale ({scale})");

        // Fingers closer than WPF's minimum scale radius to their center (ManipulationProcessor2D.MinimumScaleRotateRadius,
        // 20 logical units) do not scale, as in WPF: a test runner's pinch inside a small element (XCUITest keeps the
        // fingers in the element's frame) is a translation only.
        scale = 1;
        Pinch(cx, cy, 15, 55, interleaved: true);
        Equal(1.0, scale);

        void Pinch(double x, double y, double from, double to, bool interleaved)
        {
            window.Touch(TouchEventKind.Down, 31, x - (from / 2), y);
            window.Touch(TouchEventKind.Down, 32, x + (from / 2), y, primary: false);
            for (int i = 1; i <= 20; i++)
            {
                double d = from + ((to - from) * i / 20);
                if (interleaved)
                {
                    window.Touch(TouchEventKind.Move, 31, x - (d / 2), y);
                    window.Touch(TouchEventKind.Move, 32, x + (d / 2), y, primary: false);
                }
                else
                {
                    window.Touch(TouchEventKind.Move, 32, x + (d / 2), y, primary: false);
                    window.Touch(TouchEventKind.Move, 31, x - (d / 2), y);
                }

                Wait(16);
            }

            window.Touch(TouchEventKind.Up, 32, x + (to / 2), y, primary: false);
            window.Touch(TouchEventKind.Up, 31, x - (to / 2), y);
            DoEvents();
        }
    }

    [Test]
    public void DpiChange_ReachesTheTree_AndKeepsTheLogicalSize()
    {
        var text = new TextBlock { Text = "Per-monitor DPI", FontSize = 14 };
        var window = new Window { Width = 200, Height = 100, Left = 10, Top = 10, WindowStyle = WindowStyle.None, Content = text };
        var changes = new List<(double Old, double New)>();
        window.DpiChanged += (_, e) => changes.Add((e.OldDpi.PixelsPerDip, e.NewDpi.PixelsPerDip));
        window.Show();
        DoEvents();
        HeadlessWindow host = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        Equal(1.0, VisualTreeHelper.GetDpi(text).DpiScaleX);

        // Moved to a 150 % monitor: the window's device size grows, its logical size and layout stay.
        host.ChangeScale(1.5);
        DoEvents();
        Equal(1.5, VisualTreeHelper.GetDpi(text).DpiScaleX);
        Equal(1, changes.Count);
        Equal((1.0, 1.5), changes[0]);
        Equal(new PixelSize(300, 150), host.ClientSize);
        Near(200, window.ActualWidth, 0.5);
        Equal(1.5, PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice.M11);
        (byte[] pixels, int width, int height) = host.GetFrame().Value;
        True(width == 300 && height == 150 && pixels.Length >= 300 * 150 * 4, "a frame at the device size");

        // And back.
        host.ChangeScale(1.0);
        DoEvents();
        Equal(1.0, VisualTreeHelper.GetDpi(text).DpiScaleX);
        Equal((1.5, 1.0), changes[1]);
        window.Close();
    }

    [Test]
    public void TsfDocument_ReportsCompositionsCommitsAndCancels()
    {
        var document = new TsfDocument();

        // Typing "ka" in a Japanese input method: the composition grows, then is converted.
        document.SetComposition(0, 0);
        document.InsertAtSelection("k");
        document.SetComposition(0, 1);
        List<CompositionEvent> events = document.Flush(out bool reset, out _);
        Equal(2, events.Count);
        Equal(CompositionEventKind.Start, events[0].Kind);
        Equal(CompositionEvent.Update("k", 1), events[1]);
        True(!reset);

        document.SetText(0, 1, "か");
        document.SetComposition(0, 1);
        document.SetAttributes(new[] { (0, 1, 1 /* TF_ATTR_TARGET_CONVERTED */) });
        events = document.Flush(out reset, out _);
        Equal(1, events.Count);
        Equal("か", events[0].Text);
        Equal(new CompositionClause(0, 1, CompositionClauseKind.Target), events[0].Clauses[0]);

        // The composition ends: its text is committed and the document emptied.
        document.EndComposition();
        events = document.Flush(out reset, out int oldLength);
        Equal(1, events.Count);
        Equal(CompositionEvent.Commit("か"), events[0]);
        True(reset && oldLength == 1 && document.Length == 0, "emptied");
        True(!document.ComposingReported);

        // Text inserted without a composition (a symbol from the input method's pad) is committed at once.
        document.InsertAtSelection("★");
        events = document.Flush(out reset, out _);
        Equal(2, events.Count);
        Equal(CompositionEventKind.Start, events[0].Kind);
        Equal(CompositionEvent.Commit("★"), events[1]);
        True(reset);

        // A partial commit: the start of the text is committed while the rest is still composed.
        document.InsertAtSelection("abc");
        document.SetComposition(1, 2);
        document.SetSelection(2, 2);
        events = document.Flush(out reset, out _);
        Equal(4, events.Count);
        Equal(CompositionEvent.Commit("a"), events[1]);
        Equal(CompositionEventKind.Start, events[2].Kind);
        Equal(CompositionEvent.Update("bc", 1), events[3]);
        True(!reset);

        // The composition is deleted (Escape): a cancel, without a commit of the deleted text.
        document.SetText(1, 3, string.Empty);
        document.EndComposition();
        events = document.Flush(out reset, out _);
        Equal(1, events.Count);
        Equal(CompositionEventKind.Cancel, events[0].Kind);
        True(reset && document.Length == 0, "emptied");

        // Positions are checked; the clause kinds of TSF's attributes.
        int end = 5;
        True(!document.ValidRange(0, ref end));
        end = -1;
        True(document.ValidRange(0, ref end) && end == 0, "-1 is the end");
        Equal(CompositionClauseKind.Converted, TsfDocument.ClauseKind(2));
        Equal(CompositionClauseKind.Target, TsfDocument.ClauseKind(3));
        Equal(CompositionClauseKind.Input, TsfDocument.ClauseKind(0));
    }
}
