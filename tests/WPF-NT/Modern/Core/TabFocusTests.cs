// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

/// <summary>Focus of a <see cref="TabItem"/> whose ancestor redirects it.</summary>
public sealed class TabFocusTests : ModernTest
{
    /// <summary>Sends the focus of anything but <see cref="Target"/> back to it.</summary>
    private sealed class Redirector : Border
    {
        public UIElement Target;
        public int Redirects;

        protected override void OnPreviewGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnPreviewGotKeyboardFocus(e);
            if (Target is not null && e.NewFocus != Target)
            {
                if (++Redirects > 200)
                {
                    throw new InvalidOperationException("the focus goes round in circles");
                }

                e.Handled = true;
                Target.Focus();
            }
        }
    }

    [Test]
    public void AncestorThatRedirectsFocusToTheTab_DoesNotRecurse()
    {
        var first = new TabItem { Header = "first", Content = new TextBox() };
        var second = new TabItem { Header = "second", Content = new TextBox() };
        var tabs = new TabControl { Items = { first, second } };
        var redirector = new Redirector { Child = tabs };
        var window = Host(redirector, 300, 200);
        redirector.Target = second;

        Point p = CenterOf(second);
        window.Click(p.X, p.Y);
        DoEvents();

        Equal(1, tabs.SelectedIndex);
        True(redirector.Redirects < 10, redirector.Redirects + " redirects");
        True(second.IsKeyboardFocused, "focus is on " + Keyboard.FocusedElement);
    }

    [Test]
    public void ClickOnATab_StillFocusesItsContent()
    {
        var text = new TextBox();
        var outside = new TextBox();
        var second = new TabItem { Header = "second", Content = text };
        var window = Host(new StackPanel { Children = { outside, new TabControl { Items = { new TabItem { Header = "first" }, second } } } }, 300, 200);
        outside.Focus();

        Point p = CenterOf(second);
        window.Click(p.X, p.Y);
        DoEvents();

        True(text.IsKeyboardFocused, "focus is on " + Keyboard.FocusedElement);
    }
}
