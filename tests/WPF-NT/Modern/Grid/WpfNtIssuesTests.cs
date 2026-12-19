// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Minimal repros of WPF NT issues met while porting the grid columns (fixed in WPF NT; see also WpfNtCoreTests).
/// </summary>
public sealed class WpfNtIssuesTests : GridTest
{
    /// <summary>
    /// A ContextMenu opened from code and closed with IsOpen = false releases the mouse capture (it used to keep it after
    /// its popup window was destroyed, so the window got no more mouse input).
    /// </summary>
    [Test]
    public void ClosedContextMenu_ReleasesMouseCapture()
    {
        int clicks = 0;
        var button = new Button { Content = "Click", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        var window = HostGrid(new StackPanel { Children = { button } }, 300, 200);
        var menu = new ContextMenu { PlacementTarget = button, Items = { new MenuItem { Header = "Item" } } };
        menu.Closed += (_, _) => Console.WriteLine($"  Closed: captured={Mouse.Captured}");
        menu.IsOpen = true;
        Wait(100);
        bool capturedWhileOpen = Mouse.Captured == menu;
        menu.IsOpen = false;
        Wait(300);
        bool stillCaptured = Mouse.Captured == menu;
        Point p = CenterOf(button);
        window.Click(p.X, p.Y);
        DoEvents();
        Console.WriteLine($"  captured while open: {capturedWhileOpen}; after close: {stillCaptured} (visible={menu.IsVisible}, source={PresentationSource.FromVisual(menu) is not null}); button clicks: {clicks}");
        True(capturedWhileOpen, "the menu captures while open");
        True(!stillCaptured, "the closed menu released the capture");
        Equal(1, clicks);
    }
}
