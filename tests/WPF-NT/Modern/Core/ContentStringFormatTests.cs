// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>Changing the format of a content's text while it is shown.</summary>
public sealed class ContentStringFormatTests : ModernTest
{
    private static string TextOf(DependencyObject root)
    {
        if (root is TextBlock text)
        {
            return text.Text;
        }

        if (root is AccessText access)
        {
            return access.Text;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (TextOf(VisualTreeHelper.GetChild(root, i)) is string found)
            {
                return found;
            }
        }

        return null;
    }

    [Test]
    public void ANewFormat_ShowsAtOnce()
    {
        foreach (object content in new object[] { 3.1, "3.1", "_3.1" })
        {
            var label = new Label { Content = content };
            Host(label, 200, 60);
            Equal(content.ToString(), TextOf(label));
            foreach (string format in new[] { "a {0}", "b {0}", null })
            {
                label.ContentStringFormat = format;
                DoEvents();
                Equal(format is null ? content.ToString() : string.Format(format, content), TextOf(label));
            }
        }
    }

    [Test]
    public void ATemplate_KeepsItsVisuals()
    {
        var factory = new FrameworkElementFactory(typeof(CheckBox));
        var control = new ContentControl { Content = 3.1, ContentTemplate = new DataTemplate { VisualTree = factory } };
        Host(control, 200, 60);
        DependencyObject Shown() => VisualTreeHelper.GetChild(VisualTreeHelper.GetChild(control, 0), 0);
        DependencyObject before = Shown();
        True(before is CheckBox, "the template isn't shown");
        control.ContentStringFormat = "a {0}";
        DoEvents();
        True(ReferenceEquals(before, Shown()), "the template was built again");
    }
}
