// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>A <see cref="ContextMenu"/> that is disabled when it opens closes like an enabled one.</summary>
public sealed class DisabledContextMenuTests : ModernTest
{
    /// <summary>Opens and closes a button's context menu, disabled and enabled in turn.</summary>
    private void OpenAndClose(Action<HeadlessWindow> close)
    {
        var menu = new ContextMenu { Items = { new MenuItem { Header = "item" } } };
        var button = new Button { Content = "button", Width = 100, Height = 40, ContextMenu = menu, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        HeadlessWindow window = Host(button, 400, 300);
        button.Focus();
        Point p = CenterOf(button);
        p.X -= 40;
        foreach (bool enabled in new[] { false, true, false, false })
        {
            menu.IsEnabled = enabled;
            p.X += 15; // not a double-click
            window.MouseMove(p.X, p.Y);
            window.Click(p.X, p.Y, PointerButton.Right);
            DoEvents();
            True(menu.IsOpen, $"enabled {enabled}: the menu did not open");

            close(window);
            DoEvents();
            True(!menu.IsOpen, $"enabled {enabled}: the menu is still open");
            True(Mouse.Captured is null, "the mouse is still captured by " + Mouse.Captured);
            True(button.IsKeyboardFocused, "focus is on " + Keyboard.FocusedElement);
        }
    }

    [Test]
    public void ClickOutside_ClosesIt() => OpenAndClose(window => window.Click(390, 290));

    [Test]
    public void Escape_ClosesIt() => OpenAndClose(window => window.Key(0x1B));

    [Test]
    public void WhileItIsClosed_EscapeReachesTheApplication()
    {
        OpenAndClose(window => window.Key(0x1B));
        int escapes = 0;
        var box = new TextBox();
        box.PreviewKeyDown += (_, e) => escapes += e.Key == Key.Escape ? 1 : 0;
        HeadlessWindow other = Host(box, 200, 100);
        box.Focus();
        other.Key(0x1B);
        DoEvents();
        Equal(1, escapes);
    }

    /// <summary>Opens a disabled menu, enables it while it is open, and opens the submenu of its first item.</summary>
    private HeadlessWindow OpenAndEnable(out ContextMenu menu, out MenuItem parent, out MenuItem child)
    {
        child = new MenuItem { Header = "child" };
        parent = new MenuItem { Header = "parent", Items = { child } };
        menu = new ContextMenu { Items = { parent, new MenuItem { Header = "other" } }, IsEnabled = false };
        var button = new Button { Content = "button", Width = 100, Height = 40, ContextMenu = menu, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        HeadlessWindow window = Host(button, 400, 300);
        button.Focus();
        menu.PlacementTarget = button;
        menu.IsOpen = true;
        DoEvents();
        menu.IsEnabled = true;
        DoEvents();
        Click(parent);
        Wait(600);
        True(menu.IsOpen && parent.IsSubmenuOpen && child.IsVisible, "the submenu did not open");
        return window;
    }

    /// <summary>Presses and releases the left button over an element, with the work of the press done before the release.</summary>
    private static void Click(FrameworkElement element)
    {
        Point screen = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        HeadlessWindow window = Windowing.WindowAt((int)screen.X, (int)screen.Y);
        double x = (screen.X - window.ScreenPosition.X) / window.Scale;
        double y = (screen.Y - window.ScreenPosition.Y) / window.Scale;
        window.MouseMove(x - 3, y);
        window.MouseMove(x, y);
        DoEvents();
        window.MouseDown(x, y);
        DoEvents();
        window.MouseUp(x, y);
        DoEvents();
    }

    [Test]
    public void EnabledWhileOpen_SubmenuItemIsClicked()
    {
        OpenAndEnable(out ContextMenu menu, out _, out MenuItem child);
        int clicks = 0;
        child.Click += (_, _) => clicks++;
        Click(child);
        Equal(1, clicks);
        True(!menu.IsOpen, "the menu is still open");
    }

    [Test]
    public void EnabledWhileOpen_EscapeClosesOneLevel()
    {
        HeadlessWindow window = OpenAndEnable(out ContextMenu menu, out MenuItem parent, out _);
        window.Key(0x1B);
        DoEvents();
        True(!parent.IsSubmenuOpen, "the submenu is still open");
        True(menu.IsOpen, "Escape closed the whole menu");
        window.Key(0x1B);
        DoEvents();
        True(!menu.IsOpen, "the menu is still open");
    }

    [Test]
    public void EnabledWhileOpen_ClickOutsideClosesIt()
    {
        HeadlessWindow window = OpenAndEnable(out ContextMenu menu, out _, out _);
        window.Click(390, 290);
        DoEvents();
        True(!menu.IsOpen, "the menu is still open");
    }
}
