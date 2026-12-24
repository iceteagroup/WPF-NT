// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WpfNt.Modern.Tests;

/// <summary>Animations of a property whose value comes from the parent.</summary>
public sealed class InheritedPropertyAnimationTests : ModernTest
{
    private static readonly Duration s_short = new(TimeSpan.FromMilliseconds(50));

    [Test]
    public void AnInheritedValue_CanBeAnimated()
    {
        var inner = new TextBlock { Text = "inner" };
        var control = new ContentControl { Content = inner };
        var parent = new Border { Child = control };
        TextElement.SetFontSize(parent, 33);
        Host(parent, 200, 100);
        Equal(33.0, control.FontSize);
        control.BeginAnimation(Control.FontSizeProperty, new DoubleAnimation(10, 50, s_short));
        DoEvents(200);
        Equal(50.0, control.FontSize);
        Equal(50.0, inner.FontSize);
        TextElement.SetFontSize(parent, 20);
        Equal(50.0, control.FontSize);
        control.BeginAnimation(Control.FontSizeProperty, null);
        Equal(20.0, control.FontSize);
        Equal(20.0, inner.FontSize);
        TextElement.SetFontSize(parent, 21);
        Equal(21.0, control.FontSize);
        Equal(21.0, inner.FontSize);
    }

    [Test]
    public void TheColorOfAnInheritedBrush_CanBeAnimated()
    {
        foreach (bool animateOther in new[] { false, true })
        {
            var text = new TextBlock { Text = "text" };
            var parent = new Border { Child = text };
            var blue = new SolidColorBrush(Colors.Blue);
            blue.Freeze();
            TextElement.SetForeground(parent, blue);
            Host(parent, 200, 100);
            if (animateOther)
            {
                text.BeginAnimation(TextBlock.LineHeightProperty, new DoubleAnimation(20, 40, s_short));
                DoEvents(200);
                Equal(40.0, text.LineHeight);
            }

            var animation = new ColorAnimation(Colors.Red, s_short);
            Storyboard.SetTarget(animation, text);
            Storyboard.SetTargetProperty(animation, new PropertyPath("(0).(1)", TextElement.ForegroundProperty, SolidColorBrush.ColorProperty));
            new Storyboard { Children = { animation } }.Begin();
            DoEvents(200);
            Equal(Colors.Red, ((SolidColorBrush)text.Foreground).Color);
            Equal(Colors.Blue, blue.Color);
            TextElement.SetForeground(parent, Brushes.Green);
            Equal(Colors.Green, ((SolidColorBrush)text.Foreground).Color);
            CloseWindows();
        }
    }
}
