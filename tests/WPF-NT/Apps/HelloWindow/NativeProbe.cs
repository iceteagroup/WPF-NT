// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WpfNt.Apps.HelloWindow;

/// <summary>
/// Native.xaml: the window features of the native Windows backend, for scripts/windows-native-probe.ps1. Sets
/// <see cref="Window.Icon"/> from probe-icon.svg, a cursor file (a 32x32 magenta square with a black frame, hot spot
/// 7,9) on <c>CursorArea</c>, binds the custom title bar's buttons to <see cref="SystemCommands"/>, and prints what
/// happens: <c>STATE</c>, <c>TAP CLICK n</c>, <c>TOUCHDOWN</c>/<c>TOUCHUP</c>, <c>MANIPULATION</c>, <c>LIVE n</c>,
/// <c>IME START/UPDATE</c>, <c>IMEBOX text</c>, <c>DPICHANGED</c> and the elements' positions (<c>AT name x y</c>).
/// <c>HELLO_KEYBOARD_LAYOUT</c> (a KLID such as 00000804) activates a keyboard layout for the process once the window
/// is shown.
/// </summary>
internal static class NativeProbe
{
    internal static string[] Names { get; } = ["MoveCaption", "TitleBar", "MinButton", "MaxButton", "CloseButton", "CursorArea", "HelpArea", "TapButton", "LiveButton", "LiveText", "TouchArea", "TouchTarget", "ImeBox"];

    internal static void Attach(Window window)
    {
        if (window.FindName("MoveCaption") is Border moveCaption)
        {
            AttachDragMove(window, moveCaption);
            return;
        }

        if (window.FindName("TitleBar") is not Border titleBar)
        {
            return;
        }

        // HELLO_SYSTEM_CAPTION_BUTTONS=1: the chrome keeps the system's caption buttons (UseAeroCaptionButtons; on macOS
        // the close, minimize and zoom buttons in the caption, scripts/macos-probe.py part "chrome"), the title moved
        // right of them.
        if (Environment.GetEnvironmentVariable("HELLO_SYSTEM_CAPTION_BUTTONS") == "1" && System.Windows.Shell.WindowChrome.GetWindowChrome(window) is { } chrome)
        {
            chrome.UseAeroCaptionButtons = true;
            titleBar.Padding = new Thickness(76, 0, 0, 0);
        }

        string iconPath = Path.Combine(AppContext.BaseDirectory, "probe-icon.svg");
        if (File.Exists(iconPath))
        {
            BitmapFrame icon = BitmapFrame.Create(new Uri(iconPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            window.Icon = icon;
            if (window.FindName("TitleIcon") is Image titleIcon)
            {
                titleIcon.Source = icon;
            }

            Console.WriteLine($"ICON {icon.PixelWidth}x{icon.PixelHeight}");
        }

        if (window.FindName("CursorArea") is Border cursorArea)
        {
            cursorArea.Cursor = new Cursor(new MemoryStream(CursorFile(7, 9)));
        }

        window.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => SystemCommands.MaximizeWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => SystemCommands.RestoreWindow(window)));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(window)));
        var minimize = (Button)window.FindName("MinButton");
        var maximize = (Button)window.FindName("MaxButton");
        var close = (Button)window.FindName("CloseButton");
        minimize.Command = SystemCommands.MinimizeWindowCommand;
        close.Command = SystemCommands.CloseWindowCommand;
        maximize.Command = SystemCommands.MaximizeWindowCommand;
        maximize.Click += (_, _) => Console.WriteLine("MAXBUTTON CLICK");
        window.StateChanged += (_, _) =>
        {
            maximize.Command = window.WindowState == WindowState.Maximized ? SystemCommands.RestoreWindowCommand : SystemCommands.MaximizeWindowCommand;
            maximize.Content = window.WindowState == WindowState.Maximized ? "❐" : "□";
            Console.WriteLine($"STATE {window.WindowState}");
        };
        window.LocationChanged += (_, _) => Console.WriteLine(FormattableString.Invariant($"MOVED {window.Left:0} {window.Top:0}"));
        window.SizeChanged += (_, e) => Console.WriteLine(FormattableString.Invariant($"SIZE {e.NewSize.Width:0} {e.NewSize.Height:0}"));
        window.DpiChanged += (_, e) =>
        {
            Console.WriteLine(FormattableString.Invariant($"DPICHANGED {e.OldDpi.PixelsPerDip:0.##} {e.NewDpi.PixelsPerDip:0.##}"));
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () => PrintPositions(window));
        };

        AttachTouch(window);
        AttachLive(window);
        AttachIme(window);
        window.ContentRendered += (_, _) => ActivateKeyboardLayout();
    }

    // DragMove.xaml: the caption of a borderless window moves it with Window.DragMove (OrderDialog's caption).
    private static void AttachDragMove(Window window, Border caption)
    {
        caption.MouseLeftButtonDown += (_, _) =>
        {
            Console.WriteLine(FormattableString.Invariant($"DRAGMOVE BEGIN {window.Left:0} {window.Top:0}"));
            window.DragMove();
            Console.WriteLine(FormattableString.Invariant($"DRAGMOVE RETURNED {window.Left:0} {window.Top:0} left={Mouse.LeftButton}"));
        };
        caption.MouseLeftButtonUp += (_, _) => Console.WriteLine(FormattableString.Invariant($"CAPTION UP {window.Left:0} {window.Top:0}"));
        window.LocationChanged += (_, _) => Console.WriteLine(FormattableString.Invariant($"MOVED {window.Left:0} {window.Top:0}"));
    }

    /// <summary>Prints where the named elements are on the screen (device pixels) and the window's scale.</summary>
    internal static void PrintPositions(Window window)
    {
        if (PresentationSource.FromVisual(window) is not { } source)
        {
            return;
        }

        Point origin = window.PointToScreen(new Point(0, 0));
        Console.WriteLine(FormattableString.Invariant($"ORIGIN {origin.X:0} {origin.Y:0}"));
        foreach (string name in Names)
        {
            if (window.FindName(name) is FrameworkElement element && element.IsVisible)
            {
                Point center = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                Console.WriteLine(FormattableString.Invariant($"AT {name} {center.X:0} {center.Y:0}"));
            }
        }

        double scale = source.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        Console.WriteLine(FormattableString.Invariant($"SCALE {scale:0.##} PLATFORM {WpfNt.Platform.PlatformServices.Current.Name}"));
    }

    private static void AttachTouch(Window window)
    {
        var tap = (Button)window.FindName("TapButton");
        var tapText = (TextBlock)window.FindName("TapText");
        int taps = 0;
        tap.Click += (_, _) =>
        {
            tapText.Text = $"Tapped {++taps}";
            Console.WriteLine($"TAP CLICK {taps}");
        };
        tap.TouchDown += (_, e) => Console.WriteLine(FormattableString.Invariant($"TOUCHDOWN TapButton {e.TouchDevice.Id} {e.GetTouchPoint(tap).Position.X:0},{e.GetTouchPoint(tap).Position.Y:0}"));
        tap.TouchUp += (_, e) => Console.WriteLine($"TOUCHUP TapButton {e.TouchDevice.Id}");

        var area = (Border)window.FindName("TouchArea");
        var target = (Border)window.FindName("TouchTarget");
        var transform = (MatrixTransform)target.RenderTransform;
        double totalX = 0, totalY = 0, totalScale = 1;
        target.TouchDown += (_, e) => Console.WriteLine($"TOUCHDOWN TouchTarget {e.TouchDevice.Id}");
        window.PreviewTouchDown += (_, e) => Console.WriteLine(FormattableString.Invariant($"PREVIEWTOUCHDOWN {(e.OriginalSource as FrameworkElement)?.Name ?? e.OriginalSource?.GetType().Name} {e.TouchDevice.Id} {e.GetTouchPoint(window).Position.X:0},{e.GetTouchPoint(window).Position.Y:0}"));
        target.ManipulationStarting += (_, e) =>
        {
            e.ManipulationContainer = area;
            e.Mode = ManipulationModes.All;
            Console.WriteLine("MANIPULATION STARTING");
        };
        target.ManipulationDelta += (_, e) =>
        {
            Matrix matrix = transform.Matrix;
            ManipulationDelta delta = e.DeltaManipulation;
            Point center = new Point(target.ActualWidth / 2, target.ActualHeight / 2);
            matrix.ScaleAt(delta.Scale.X, delta.Scale.Y, center.X, center.Y);
            matrix.RotateAt(delta.Rotation, center.X, center.Y);
            matrix.Translate(delta.Translation.X, delta.Translation.Y);
            transform.Matrix = matrix;
            totalX += delta.Translation.X;
            totalY += delta.Translation.Y;
            totalScale *= delta.Scale.X;
            e.Handled = true;
        };
        target.ManipulationInertiaStarting += (_, e) => e.TranslationBehavior.DesiredDeceleration = 0.01;
        target.ManipulationCompleted += (_, _) =>
        {
            Console.WriteLine(FormattableString.Invariant($"MANIPULATION COMPLETED dx={totalX:0} dy={totalY:0} scale={totalScale:0.00}"));

            // Where the element is now (screen, device pixels), for the next gesture.
            target.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                Point center = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
                Console.WriteLine(FormattableString.Invariant($"TARGET {center.X:0} {center.Y:0}"));
                double scale = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
                Point client = target.TransformToAncestor(window).Transform(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
                Console.WriteLine(FormattableString.Invariant($"TARGETCLIENT {client.X * scale:0} {client.Y * scale:0}"));
            }));
        };
    }

    private static void AttachLive(Window window)
    {
        var button = (Button)window.FindName("LiveButton");
        var text = (TextBlock)window.FindName("LiveText");
        int count = 0;
        button.Click += (_, _) =>
        {
            text.Text = $"Announced {++count}";
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(text);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            Console.WriteLine($"LIVE {count} listening={AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)}");
        };
    }

    private static void AttachIme(Window window)
    {
        var box = (TextBox)window.FindName("ImeBox");
        TextCompositionManager.AddPreviewTextInputStartHandler(box, (_, e) => Console.WriteLine($"IME START '{e.TextComposition.CompositionText}'"));
        TextCompositionManager.AddPreviewTextInputUpdateHandler(box, (_, e) => Console.WriteLine($"IME UPDATE '{e.TextComposition.CompositionText}'"));
        box.TextChanged += (_, _) => Console.WriteLine($"IMEBOX '{box.Text}' {Escape(box.Text)}");
        box.GotKeyboardFocus += (_, _) => Console.WriteLine("FOCUS ImeBox");
    }

    // The text's code points (the console may not show Chinese or Japanese characters).
    private static string Escape(string text) => string.Join(" ", text.EnumerateRunes().Select(r => $"U+{r.Value:X4}"));

    // A cursor file: one 32x32 32-bit image (magenta with a black frame) and its hot spot.
    internal static byte[] CursorFile(int hotX, int hotY)
    {
        const int size = 32;
        int dibSize = 40 + (size * size * 4) + (size * size / 8);
        var data = new byte[6 + 16 + dibSize];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 2);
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
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool frame = x < 2 || y < 2 || x >= size - 2 || y >= size - 2;
                int i = 40 + (((y * size) + x) * 4);
                dib[i] = frame ? (byte)0 : (byte)0xFF;
                dib[i + 1] = 0;
                dib[i + 2] = frame ? (byte)0 : (byte)0xFF;
                dib[i + 3] = 0xFF;
            }
        }

        return data;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadKeyboardLayoutW")]
    private static extern IntPtr LoadKeyboardLayout(string klid, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);

    private static void ActivateKeyboardLayout()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("HELLO_KEYBOARD_LAYOUT") is not { Length: > 0 } klid)
        {
            return;
        }

        const uint KLF_ACTIVATE = 0x1, KLF_SETFORPROCESS = 0x100;
        IntPtr hkl = LoadKeyboardLayout(klid, KLF_ACTIVATE | KLF_SETFORPROCESS);
        IntPtr previous = ActivateKeyboardLayout(hkl, KLF_SETFORPROCESS);
        Console.WriteLine(FormattableString.Invariant($"LAYOUT {klid} hkl={hkl:X} previous={previous:X}"));
    }
}
