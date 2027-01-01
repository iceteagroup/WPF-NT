// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="ContextMenu"/> that opens while the one of another element still fades out.</summary>
public sealed class SecondContextMenuTests : ModernTest
{
    private static Button NewButton(string name) => new() { Content = name, ContextMenu = new ContextMenu { Items = { new MenuItem { Header = name } } } };

    /// <summary>The mouse is over an item of the first menu when that closes, and used in the second.</summary>
    [Test]
    public void TheMouseGoesOnInIt()
    {
        Button a = NewButton("A"), b = NewButton("B");
        int clicks = 0;
        ((MenuItem)b.ContextMenu.Items[0]).Click += (_, _) => clicks++;
        HeadlessWindow window = Host(new StackPanel { Children = { a, b } }, 300, 200);
        Point on = CenterOf(a);
        window.MouseMove(on.X, on.Y);
        window.Click(on.X, on.Y, WpfNt.Platform.Windowing.PointerButton.Right);
        Wait(400);
        MenuItem item = (MenuItem)a.ContextMenu.Items[0];
        MoveTo(item);
        True(item.IsMouseOver);
        window.Key(0x1B);
        Wait(20);
        b.ContextMenu.IsOpen = true;
        Wait(500);
        True(b.ContextMenu.IsOpen);
        True(Mouse.DirectlyOver is not Visual over || PresentationSource.FromVisual(over) is not null, "the mouse is over an element of the closed window");
        True(!item.IsMouseOver, "the mouse is still over the item of the closed menu");
        item = (MenuItem)b.ContextMenu.Items[0];
        Point p = MoveTo(item);
        True(item.IsHighlighted);
        WindowOf(item).Click(p.X, p.Y);
        Wait(400);
        True(!b.ContextMenu.IsOpen && clicks == 1 && Mouse.Captured is null, $"{clicks} clicks, the mouse is captured by {Mouse.Captured}");
    }

    /// <summary>A popup closes that had the capture before another one took it.</summary>
    [Test]
    public void TheCaptureOfAnotherPopupStays()
    {
        Button host = new() { Content = "Host" }, a = new() { Content = "A" }, b = new() { Content = "B" };
        HeadlessWindow window = Host(host, 300, 200);
        Point p = CenterOf(host);
        window.MouseMove(p.X, p.Y);
        Popup first = new() { Child = a, PlacementTarget = host, StaysOpen = true };
        Popup second = new() { Child = b, PlacementTarget = host, Placement = PlacementMode.Right, StaysOpen = true };
        first.IsOpen = second.IsOpen = true;
        Wait(100);
        True(Mouse.Capture(a) && Mouse.Capture(b));
        first.IsOpen = false;
        Wait(300);
        True(Mouse.Captured == b, $"the mouse is captured by {Mouse.Captured}");
        second.IsOpen = false;
        Wait(300);
        True(Mouse.Captured is null, $"the mouse is captured by {Mouse.Captured}");
    }

    private static HeadlessWindow WindowOf(Visual element) => Windowing.Windows.Last(w => w.Handle == ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(element)).Handle);

    private static Point MoveTo(FrameworkElement element)
    {
        Point p = CenterOf(element);
        WindowOf(element).MouseMove(p.X - 2, p.Y);
        WindowOf(element).MouseMove(p.X, p.Y);
        DoEvents();
        return p;
    }

    [Test]
    public void ItStaysOpen()
    {
        foreach (int wait in new[] { 0, 20, 60, 120, 400 })
        {
            Button a = NewButton("A"), b = NewButton("B");
            HeadlessWindow window = Host(new StackPanel { Children = { a, b } }, 300, 200);
            a.Focus();
            a.ContextMenu.PlacementTarget = a;
            a.ContextMenu.IsOpen = true;
            Wait(400);
            window.Key(0x1B);
            Wait(wait);
            b.Focus();
            b.ContextMenu.PlacementTarget = b;
            b.ContextMenu.IsOpen = true;
            Wait(500);
            True(!a.ContextMenu.IsOpen, $"{wait} ms: the first menu is closed");
            True(b.ContextMenu.IsOpen, $"{wait} ms: the second menu is open");
            True(b.ContextMenu.IsKeyboardFocusWithin, $"{wait} ms: the focus is on {Keyboard.FocusedElement}");
            window.Key(0x1B);
            Wait(300);
            True(!b.ContextMenu.IsOpen && b.IsKeyboardFocused, $"{wait} ms: the focus is on {Keyboard.FocusedElement}");
            CloseWindows();
        }
    }
}
