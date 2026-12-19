// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

namespace NorthwindDashboard;

/// <summary>
/// A pen test page for the Android platform (started with <c>--es test ink</c>): a WPF <see cref="InkCanvas"/> that
/// draws with the pen's pressure (the eraser end erases strokes), and the last stylus event (device, pressure,
/// inverted, barrel button) as text.
/// </summary>
internal sealed class InkTestWindow : Window
{
    private readonly TextBlock _status = new() { Margin = new Thickness(16, 4, 16, 8), TextWrapping = TextWrapping.Wrap, FontSize = 14 };

    public InkTestWindow()
    {
        Title = "Ink test";
        Background = Brushes.White;
        var root = new DockPanel();
        var header = new TextBlock
        {
            Text = "Pen and ink (InkCanvas)",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(16, 12, 16, 4),
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(_status);

        var ink = new InkCanvas
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)),
            EditingModeInverted = InkCanvasEditingMode.EraseByStroke,
        };
        ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = Color.FromRgb(0x1D, 0x4E, 0xD8),
            Width = 7,
            Height = 7,
            FitToCurve = true,
            IgnorePressure = false,
        };
        root.Children.Add(ink);
        Content = root;

        int moves = 0;
        void Show(string name, StylusEventArgs e)
        {
            StylusPointCollection points = e.GetStylusPoints(ink);
            float pressure = points.Count > 0 ? points[points.Count - 1].PressureFactor : 0;
            bool barrel = false;
            foreach (StylusButton button in e.StylusDevice.StylusButtons)
            {
                barrel |= button.Guid == StylusPointProperties.BarrelButton.Id && button.StylusButtonState == StylusButtonState.Down;
            }

            _status.Text = $"{name} ({e.StylusDevice.Name}, {e.StylusDevice.TabletDevice.Name})  pressure {pressure:0.00}  inverted {e.Inverted}  barrel {barrel}\nStrokes: {ink.Strokes.Count}  moves: {moves}";
            Android.Util.Log.Info("WpfNt", "ink test: " + _status.Text.Replace('\n', ' '));
        }

        ink.PreviewStylusDown += (s, e) => Show("StylusDown", e);
        ink.PreviewStylusMove += (s, e) =>
        {
            moves++;
            if (moves % 8 == 0)
            {
                Show("StylusMove", e);
            }
        };
        ink.PreviewStylusUp += (s, e) => Dispatcher.BeginInvoke(new System.Action(() => Show("StylusUp", e)));
        _status.Text = "Draw with a pen; the eraser end erases strokes.";
    }
}
