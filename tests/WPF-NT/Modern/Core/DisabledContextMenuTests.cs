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
}
