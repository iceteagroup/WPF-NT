// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The mobile "tap outside a text box" behavior (switch <c>WpfNt.Input.UnfocusEditorOnTapOutside</c>, set by the
/// Android and iOS backends): a press nothing handles takes the focus from the text box, so the soft keyboard closes.
/// </summary>
public sealed class TapOutsideEditorTests : ModernTest
{
    private const string Switch = "WpfNt.Input.UnfocusEditorOnTapOutside";

    [Test]
    public void TapOnEmptySpace_UnfocusesTheEditor_OtherTapsKeepIt()
    {
        var text = new TextBox { Width = 200, Height = 30, Text = "hello" };
        var password = new PasswordBox { Width = 200, Height = 30 };
        int clicks = 0;
        var send = new Button { Content = "Send", Width = 80, Height = 30, Focusable = false };
        send.Click += (_, _) => clicks++;
        var empty = new Border { Height = 120, Background = Brushes.Transparent };
        var panel = new StackPanel { Children = { text, password, send, empty } };
        var window = Host(panel, 300, 300);

        AppContext.SetSwitch(Switch, true);
        try
        {
            // Empty space: the focus leaves the text box.
            text.Focus();
            DoEvents();
            True(text.IsKeyboardFocused, "text box focused");
            Point p = CenterOf(empty);
            window.Click(p.X, p.Y);
            DoEvents();
            True(!text.IsKeyboardFocusWithin, "tap on empty space unfocuses the text box");
            True(Keyboard.FocusedElement is not (TextBox or PasswordBox), "no editor keeps the focus");

            // A button that handles the press (even without taking the focus) keeps the editor focused.
            text.Focus();
            DoEvents();
            p = CenterOf(send);
            window.Click(p.X, p.Y);
            DoEvents();
            Equal(1, clicks);
            True(text.IsKeyboardFocused, "tapping a button keeps the editor focused");

            // A tap inside the focused editor keeps it focused.
            p = PointIn(text, new Point(150, 15));
            window.Click(p.X, p.Y);
            DoEvents();
            True(text.IsKeyboardFocused, "tap inside the text box keeps it focused");

            // Another editor takes the focus itself.
            p = CenterOf(password);
            window.Click(p.X, p.Y);
            DoEvents();
            True(password.IsKeyboardFocused, "tap on another editor focuses it");

            // A password box loses it the same way.
            p = CenterOf(empty);
            window.Click(p.X, p.Y);
            DoEvents();
            True(!password.IsKeyboardFocusWithin, "tap on empty space unfocuses the password box");

            // Off (desktop default): the focus stays.
            AppContext.SetSwitch(Switch, false);
            text.Focus();
            DoEvents();
            window.Click(p.X, p.Y);
            DoEvents();
            True(text.IsKeyboardFocused, "switch off: the focus stays (desktop WPF)");
        }
        finally
        {
            AppContext.SetSwitch(Switch, false);
            CloseWindows();
        }
    }
}
