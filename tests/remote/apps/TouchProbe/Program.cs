// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TouchProbe;

/// <summary>
/// The application of tests/remote/touch.js (docs/TOUCH.md): a page (a scroll viewer) with a button, an element that
/// zooms with Ctrl+wheel (a MouseWheel handler: a pinch's notches go to it), an element with IsManipulationEnabled (a
/// pinch is WPF's ManipulationDelta.Scale there) and rows. The text box "state" says what the fingers did.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new MainWindow();
        app.MainWindow = window;
        window.Show();
        return app.Run();
    }
}

/// <summary>The main window: the page.</summary>
public sealed class MainWindow : Window
{
    private readonly TextBox _state;
    private int _clicks;
    private string _clickSource = "none";
    private int _zoom;
    private int _notches;
    private int _notchesWithoutCtrl;
    private double _scale = 1;
    private int _manipulations;
    private int _taps;

    public MainWindow()
    {
        Name = "mainWindow";
        Title = "Touch Probe";
        Width = 640;
        Height = 900;
        Background = Brushes.White;

        var rows = new StackPanel { Name = "rows" };
        _state = new TextBox { Name = "state", Height = 36, Margin = new Thickness(12, 8, 12, 4), IsReadOnly = true, FontSize = 12 };
        var button = new Button { Name = "tapButton", Content = "Tap me", Height = 50, Margin = new Thickness(12, 4, 12, 4) };
        button.PreviewMouseLeftButtonDown += (_, e) => _clickSource = e.StylusDevice is null ? "mouse" : e.StylusDevice.TabletDevice.Type.ToString().ToLowerInvariant();
        button.Click += (_, _) => { _clicks++; Report(); };
        button.StylusSystemGesture += (_, e) => { if (e.SystemGesture == SystemGesture.Tap) { _taps++; } };

        var zoomer = new Border { Name = "zoomer", Height = 220, Margin = new Thickness(12, 4, 12, 4), Background = Brushes.LightSteelBlue, Child = new TextBlock { Text = "Pinch to zoom (Ctrl+wheel)", Margin = new Thickness(12) } };
        zoomer.MouseWheel += (_, e) =>
        {
            _notches++;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                _zoom += Math.Sign(e.Delta);
            }
            else
            {
                _notchesWithoutCtrl++;
            }

            e.Handled = true;
            Report();
        };

        var canvas = new Border { Name = "canvas", Height = 220, Margin = new Thickness(12, 4, 12, 4), Background = Brushes.LightGreen, IsManipulationEnabled = true, Child = new TextBlock { Text = "Manipulation", Margin = new Thickness(12) } };
        canvas.ManipulationStarted += (_, _) => { _manipulations++; Report(); };
        canvas.ManipulationDelta += (_, e) => { _scale *= e.DeltaManipulation.Scale.X; Report(); };

        rows.Children.Add(_state);
        rows.Children.Add(button);
        rows.Children.Add(zoomer);
        rows.Children.Add(canvas);
        for (int i = 0; i < 60; i++)
        {
            rows.Children.Add(new Border
            {
                Name = $"row{i}",
                Height = 56,
                Margin = new Thickness(12, 0, 12, 4),
                Background = new SolidColorBrush(Color.FromRgb((byte)(230 - (i * 7 % 60)), (byte)(235 - (i * 13 % 50)), (byte)(245 - (i * 5 % 40)))),
                Child = new TextBlock { Text = $"Row {i}", FontSize = 18, Margin = new Thickness(10, 14, 10, 0) },
            });
        }

        Content = new ScrollViewer { Name = "page", Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Report();
    }

    private void Report() => _state.Text = string.Create(CultureInfo.InvariantCulture,
        $"clicks={_clicks} source={_clickSource} taps={_taps} zoom={_zoom} notches={_notches} plain={_notchesWithoutCtrl} manipulations={_manipulations} scale={_scale:0.00}");
}
