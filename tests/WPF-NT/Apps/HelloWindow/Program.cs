// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;

namespace WpfNt.Apps.HelloWindow;

/// <summary>
/// A WPF application: <see cref="Application"/> runs a <see cref="Window"/> loaded from XAML on the platform WPF NT
/// selects (<c>WPFNT_PLATFORM</c> names one).
/// </summary>
/// <remarks>
/// <c>--exit-after &lt;ms&gt;</c> closes the window after a delay (for scripted runs and screenshots).
/// </remarks>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application();
        if (OpacityProbe.IsEnabled)
        {
            return OpacityProbe.Run(app);
        }

        string xamlFile = Environment.GetEnvironmentVariable("HELLO_XAML") ?? "MainWindow.xaml";
        var window = (Window)XamlReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, xamlFile)));

        // HELLO_POSITION=x,y: where the window goes (a second instance next to the first, for drag and drop runs).
        if (Environment.GetEnvironmentVariable("HELLO_POSITION") is { } position && position.Split(',') is [string left, string top])
        {
            window.Left = double.Parse(left, System.Globalization.CultureInfo.InvariantCulture);
            window.Top = double.Parse(top, System.Globalization.CultureInfo.InvariantCulture);
        }

        int clicks = 0;
        var button = window.FindName("CountButton") as Button ?? new Button();
        var countText = window.FindName("CountText") as TextBlock ?? new TextBlock();
        button.Click += (_, _) => countText.Text = $"Clicked {++clicks} time{(clicks == 1 ? string.Empty : "s")}";
        if (Environment.GetEnvironmentVariable("HELLO_TRACE") is not null)
        {
            button.PreviewMouseLeftButtonDown += (_, e) => Console.WriteLine($"PreviewMouseLeftButtonDown {e.GetPosition(button)}");
            button.PreviewMouseLeftButtonUp += (_, e) => Console.WriteLine($"PreviewMouseLeftButtonUp {e.GetPosition(button)}");
            button.GotMouseCapture += (_, _) => Console.WriteLine("GotMouseCapture");
            button.LostMouseCapture += (_, _) => Console.WriteLine("LostMouseCapture");
            button.MouseEnter += (_, _) => Console.WriteLine("MouseEnter");
            button.MouseLeave += (_, _) => Console.WriteLine("MouseLeave");
            button.Click += (_, _) => Console.WriteLine("Click");
            foreach (var combo in FindAll<ComboBox>(window))
            {
                combo.DropDownOpened += (_, _) => Console.WriteLine("DropDownOpened");
                combo.DropDownClosed += (_, _) => Console.WriteLine("DropDownClosed\n" + Environment.StackTrace);
                combo.GotMouseCapture += (_, e) => Console.WriteLine($"Combo GotMouseCapture {e.OriginalSource}");
                combo.LostMouseCapture += (_, e) => Console.WriteLine($"Combo LostMouseCapture {e.OriginalSource} now={Mouse.Captured}\n{Environment.StackTrace}");
                combo.IsKeyboardFocusWithinChanged += (_, e) => Console.WriteLine($"Combo IsKeyboardFocusWithin={e.NewValue}");
            }
        }

        window.Loaded += (_, _) => Console.WriteLine("Loaded");
        TraceProbe(window);
        DragDropProbe.Attach(window);
        NativeProbe.Attach(window);
        if (Environment.GetEnvironmentVariable("HELLO_IME") is not null && window.FindName("Input") is TextBox input)
        {
            SdlImeScript.Run(window, input);
        }

        // For scripted runs: the client area's screen origin (device pixels) once the window manager placed it.
        var originTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        originTimer.Tick += (_, _) =>
        {
            originTimer.Stop();
            if (window.Content is UIElement content && PresentationSource.FromVisual(window) is not null)
            {
                Point origin = window.PointToScreen(new Point(0, 0));
                Console.WriteLine(FormattableString.Invariant($"ORIGIN {origin.X:0} {origin.Y:0}"));

                // The centers of the named elements on the screen (device pixels), for scripts that click them.
                foreach (string name in new[] { "CountButton", "DialogButton", "Check", "Input", "Combo", "List", "FileMenu", "Banner", "DragSource", "DropTarget" }.Concat(NativeProbe.Names))
                {
                    if (window.FindName(name) is FrameworkElement element && element.IsVisible)
                    {
                        Point center = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                        Console.WriteLine(FormattableString.Invariant($"AT {name} {center.X:0} {center.Y:0}"));
                    }
                }

                PresentationSource source = PresentationSource.FromVisual(window);
                double scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                Console.WriteLine(FormattableString.Invariant($"SCALE {scale:0.##} PLATFORM {WpfNt.Platform.PlatformServices.Current.Name}"));
            }
        };
        originTimer.Start();
        window.Activated += (_, _) => Console.WriteLine("Activated");
        window.Closed += (_, _) => Console.WriteLine("Closed");

        int exitAfter = args.Length >= 2 && args[0] == "--exit-after" ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
        if (exitAfter > 0)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(exitAfter) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                window.Close();
            };
            timer.Start();
        }

        return app.Run(window);
    }

    // Probe.xaml: the menu, the modal dialog and, with HELLO_TRACE, what happens to the named elements.
    private static void TraceProbe(Window window)
    {
        bool trace = Environment.GetEnvironmentVariable("HELLO_TRACE") is not null;
        if (window.FindName("ExitItem") is MenuItem exit)
        {
            exit.Click += (_, _) => window.Close();
        }

        if (window.FindName("OpenItem") is MenuItem open)
        {
            open.Click += (_, _) => Console.WriteLine("MENU Open");
        }

        if (window.FindName("DialogButton") is Button dialogButton)
        {
            dialogButton.Click += (_, _) =>
            {
                var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
                var dialog = new Window
                {
                    Title = "Probe dialog",
                    Owner = window,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    SizeToContent = SizeToContent.WidthAndHeight,
                    ResizeMode = ResizeMode.NoResize,
                    Content = new StackPanel { Margin = new Thickness(16), Children = { new TextBlock { Text = "A modal dialog: its owner is disabled." }, ok } },
                };
                ok.Click += (_, _) => dialog.DialogResult = true;
                dialog.ContentRendered += (_, _) =>
                {
                    Point center = ok.PointToScreen(new Point(ok.ActualWidth / 2, ok.ActualHeight / 2));
                    Console.WriteLine(FormattableString.Invariant($"DIALOG OPEN AT OK {center.X:0} {center.Y:0}"));
                };
                Console.WriteLine($"DIALOG RESULT {dialog.ShowDialog()}");
            };
        }

        if (!trace)
        {
            return;
        }

        if (window.FindName("Input") is TextBox input)
        {
            input.TextChanged += (_, _) => Console.WriteLine($"TEXT {input.Text}");
            TextCompositionManager.AddPreviewTextInputStartHandler(input, (_, e) => Console.WriteLine($"IME START '{e.TextComposition.CompositionText}'"));
            TextCompositionManager.AddPreviewTextInputUpdateHandler(input, (_, e) => Console.WriteLine($"IME UPDATE '{e.TextComposition.CompositionText}'"));
        }

        // The window manager's changes (Native.xaml prints its own).
        if (window.FindName("TitleBar") is null)
        {
            window.LocationChanged += (_, _) => Console.WriteLine(FormattableString.Invariant($"MOVED {window.Left:0} {window.Top:0}"));
            window.DpiChanged += (_, e) => Console.WriteLine(FormattableString.Invariant($"DPICHANGED {e.OldDpi.PixelsPerDip:0.##} {e.NewDpi.PixelsPerDip:0.##}"));
        }

        if (window.FindName("Check") is CheckBox check)
        {
            check.Click += (_, _) => Console.WriteLine($"CHECK {check.IsChecked}");
        }

        if (window.FindName("Combo") is ComboBox combo)
        {
            combo.SelectionChanged += (_, _) => Console.WriteLine($"COMBO {combo.SelectedIndex}");
        }

        if (window.FindName("List") is ListBox list)
        {
            list.PreviewMouseWheel += (_, e) => Console.WriteLine($"WHEEL {e.Delta}");
            list.MouseDoubleClick += (_, _) => Console.WriteLine("DOUBLECLICK");
        }

        window.KeyDown += (_, e) => Console.WriteLine($"KEY {e.Key} {Keyboard.Modifiers}");
        window.SizeChanged += (_, e) => Console.WriteLine(FormattableString.Invariant($"SIZE {e.NewSize.Width:0} {e.NewSize.Height:0}"));
        window.StateChanged += (_, _) => Console.WriteLine($"STATE {window.WindowState}");
        window.Deactivated += (_, _) => Console.WriteLine("Deactivated");
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d)
            {
                if (d is T match)
                {
                    yield return match;
                }

                foreach (T nested in FindAll<T>(d))
                {
                    yield return nested;
                }
            }
        }
    }
}
