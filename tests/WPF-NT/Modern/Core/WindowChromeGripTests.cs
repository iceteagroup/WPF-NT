// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>Resize grips and client elements of a <see cref="WindowChrome"/> inside each other.</summary>
public sealed class WindowChromeGripTests : ModernTest
{
    [Test]
    public void TheCloserOfAGripAndAClientElement_Counts()
    {
        // A grip over the top of a caption button, and a button in a grip.
        var gripInButton = new Border { Height = 5, Background = Brushes.Gray, VerticalAlignment = VerticalAlignment.Top };
        var button = new Border { Width = 40, Height = 25, Background = Brushes.LightGray, Child = gripInButton, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        var buttonInGrip = new Border { Width = 10, Height = 10, Background = Brushes.Red, HorizontalAlignment = HorizontalAlignment.Left };
        var grip = new Border { Width = 30, Height = 20, Background = Brushes.Gray, Child = buttonInGrip, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        var both = new Border { Width = 20, Height = 20, Background = Brushes.Green };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        WindowChrome.SetResizeGripDirection(gripInButton, ResizeGripDirection.Top);
        WindowChrome.SetResizeGripDirection(grip, ResizeGripDirection.BottomLeft);
        WindowChrome.SetIsHitTestVisibleInChrome(buttonInGrip, true);
        WindowChrome.SetResizeGripDirection(both, ResizeGripDirection.Left);
        WindowChrome.SetIsHitTestVisibleInChrome(both, true);

        var window = new Window { Width = 300, Height = 200, Background = Brushes.White, Content = new Grid { Children = { button, grip, both } } };
        WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = 30, ResizeBorderThickness = new Thickness(0) });
        window.Show();
        DoEvents();
        HeadlessWindow host = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        PlatformHitTest At(FrameworkElement element, double x, double y)
        {
            Point p = PointIn(element, new Point(x, y));
            return host.HitTest(p.X, p.Y);
        }

        Equal(PlatformHitTest.Top, At(button, 20, 2));
        Equal(PlatformHitTest.Client, At(button, 20, 15));
        Equal(PlatformHitTest.BottomLeft, At(grip, 25, 10));
        Equal(PlatformHitTest.Client, At(buttonInGrip, 5, 5));
        Equal(PlatformHitTest.Client, At(both, 10, 10));
        window.Close();
    }
}
