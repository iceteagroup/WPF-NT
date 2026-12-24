// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>Keyboard navigation and links in text that is not visible.</summary>
public sealed class HiddenHyperlinkFocusTests : ModernTest
{
    [Test]
    public void Tab_SkipsLinksInHiddenText()
    {
        foreach (Visibility visibility in new[] { Visibility.Collapsed, Visibility.Hidden, Visibility.Visible })
        {
            var link = new Hyperlink(new Run("link"));
            var text = new TextBlock(link) { Visibility = visibility };
            var first = new Button { Content = "first" };
            var last = new Button { Content = "last" };
            HeadlessWindow window = Host(new StackPanel { Children = { first, text, last } }, 200, 200);
            bool visible = visibility == Visibility.Visible;

            first.Focus();
            window.Key(0x09);
            DoEvents();
            Equal<object>(visible ? link : last, Keyboard.FocusedElement);

            last.Focus();
            last.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            Equal<object>(visible ? link : first, Keyboard.FocusedElement);
            CloseWindows();
        }
    }
}
