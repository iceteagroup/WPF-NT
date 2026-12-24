// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>A tooltip of an element that draws outside its layout size.</summary>
public sealed class ToolTipDrawingAreaTests : ModernTest
{
    [Test]
    public void ToolTip_StaysOpenOverEveryPartOfTheDrawing()
    {
        var path = new System.Windows.Shapes.Path { Fill = Brushes.Black, Data = new EllipseGeometry(new Point(0, 0), 50, 50) };
        var tip = new ToolTip { Content = "Hello" };
        path.ToolTip = tip;
        ToolTipService.SetInitialShowDelay(path, 0);
        ToolTipService.SetBetweenShowDelay(path, 0);
        var canvas = new Canvas { Background = Brushes.White };
        Canvas.SetLeft(path, 100);
        Canvas.SetTop(path, 100);
        canvas.Children.Add(path);
        HeadlessWindow window = Host(canvas, 300, 300);
        foreach (Vector v in new[] { new Vector(-20, -20), new Vector(20, -20), new Vector(-20, 20), new Vector(20, 20) })
        {
            Point p = PointIn(canvas, new Point(100, 100) + v);
            window.MouseMove(p.X, p.Y);
            for (int i = 0; i < 50 && !tip.IsOpen; i++)
            {
                DoEvents(60); // the first tooltip can take a while on a busy computer
            }
            window.MouseMove(p.X + 1, p.Y);
            DoEvents(60);
            window.MouseMove(p.X, p.Y + 1);
            DoEvents(60);
            True(tip.IsOpen, $"the tooltip isn't open at {v}");
            Point away = PointIn(canvas, new Point(280, 10));
            window.MouseMove(away.X, away.Y);
            DoEvents(60);
            window.MouseMove(away.X - 1, away.Y);
            DoEvents(200);
            True(!tip.IsOpen, $"the tooltip stays open after {v}");
        }
    }
}
