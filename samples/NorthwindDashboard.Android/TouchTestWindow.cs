// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NorthwindDashboard;

/// <summary>
/// A test page for the Android platform (started with <c>--es test touch</c>): a card that pinches, rotates and moves
/// with WPF manipulations (<c>IsManipulationEnabled</c>), a log of the touch and manipulation events, and two text
/// boxes for the clipboard (long press: Cut, Copy, Paste) and the soft keyboard.
/// </summary>
internal sealed class TouchTestWindow : Window
{
    private readonly TextBlock _status = new() { Margin = new Thickness(16, 8, 16, 8), TextWrapping = TextWrapping.Wrap, FontSize = 14 };
    private readonly Border _card;
    private readonly MatrixTransform _transform = new();
    private double _scale = 1;
    private double _rotation;
    private int _deltas;
    private int _touchDowns;
    private string _phase = "none";
    private string _composition = "none";

    public TouchTestWindow()
    {
        Title = "Touch test";
        Background = Brushes.White;
        var root = new DockPanel();

        var header = new TextBlock
        {
            Text = "Touch, manipulation, clipboard",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(16, 12, 16, 4),
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var source = new TextBox { Text = "Copied through the Android clipboard", Margin = new Thickness(16, 4, 16, 4), FontSize = 16, Padding = new Thickness(6) };
        var target = new TextBox { Margin = new Thickness(16, 4, 16, 4), FontSize = 16, Padding = new Thickness(6) };
        AutomationName(source, "Clipboard source");
        AutomationName(target, "Clipboard target");

        // WPF's composition events of the input method (composing text is shown underlined in the box).
        TextCompositionManager.AddTextInputStartHandler(target, (s, e) => { _composition = $"start '{e.TextComposition.CompositionText}'"; Update(); });
        TextCompositionManager.AddTextInputUpdateHandler(target, (s, e) => { _composition = $"update '{e.TextComposition.CompositionText}'"; Update(); });
        target.AddHandler(TextInputEvent, new TextCompositionEventHandler((s, e) => { _composition = $"text input '{e.Text}'"; Update(); }), true);
        var boxes = new StackPanel();
        boxes.Children.Add(source);
        boxes.Children.Add(target);
        DockPanel.SetDock(boxes, Dock.Top);
        root.Children.Add(boxes);

        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(_status);

        _card = new Border
        {
            Width = 160,
            Height = 160,
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
            CornerRadius = new CornerRadius(12),
            IsManipulationEnabled = true,
            RenderTransform = _transform,
            Child = new TextBlock
            {
                Text = "Pinch me",
                Foreground = Brushes.White,
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        AutomationName(_card, "Pinch card");
        var canvas = new Canvas { Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)), ClipToBounds = true };
        Canvas.SetLeft(_card, 110);
        Canvas.SetTop(_card, 120);
        canvas.Children.Add(_card);
        root.Children.Add(canvas);
        Content = root;

        _card.TouchDown += (s, e) =>
        {
            _touchDowns++;
            Update();
        };
        _card.ManipulationStarting += (s, e) =>
        {
            e.ManipulationContainer = canvas;
            e.Mode = ManipulationModes.All;
        };
        _card.ManipulationStarted += (s, e) =>
        {
            _phase = "started";
            Update();
        };
        _card.ManipulationDelta += (s, e) =>
        {
            Matrix matrix = _transform.Matrix;
            Point center = new Point(_card.ActualWidth / 2, _card.ActualHeight / 2);
            center = matrix.Transform(center);
            matrix.ScaleAt(e.DeltaManipulation.Scale.X, e.DeltaManipulation.Scale.Y, center.X, center.Y);
            matrix.RotateAt(e.DeltaManipulation.Rotation, center.X, center.Y);
            matrix.Translate(e.DeltaManipulation.Translation.X, e.DeltaManipulation.Translation.Y);
            _transform.Matrix = matrix;
            _scale *= e.DeltaManipulation.Scale.X;
            _rotation += e.DeltaManipulation.Rotation;
            _deltas++;
            _phase = "delta";
            Update();
        };
        _card.ManipulationCompleted += (s, e) =>
        {
            _phase = "completed";
            Update();
        };
        Update();
    }

    private static void AutomationName(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    private void Update()
    {
        _status.Text = $"Touch downs: {_touchDowns}   Manipulation: {_phase}   Deltas: {_deltas}\nScale: {_scale:0.00}x   Rotation: {_rotation:0.0}°\nComposition: {_composition}";
        Android.Util.Log.Info("WpfNt", "touch test: " + _status.Text.Replace('\n', ' '));
    }
}
