// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Text dragged from another application (a platform drop event with text, as SDL reports DROP_TEXT): WPF raises Drop
/// with a data object holding the text, and a TextBox inserts it.
/// </summary>
public sealed class PlatformTextDropTests : ModernTest
{
    [Test]
    public void DroppedTextReachesTextBox()
    {
        var box = new TextBox { Width = 300, Height = 32 };
        var label = new TextBlock { Text = "No drops here", Height = 40 };
        string dropped = null;
        box.AddHandler(DragDrop.DropEvent, new DragEventHandler((s, e) => dropped = e.Data.GetData(DataFormats.UnicodeText) as string), handledEventsToo: true);
        HeadlessWindow window = Host(new StackPanel { Children = { box, label } }, 400, 160);
        Point inside = CenterOf(box);
        Point outside = CenterOf(label);

        True(window.DropText(inside.X, inside.Y, "Hello from another app"), "drop accepted");
        DoEvents();
        Equal("Hello from another app", dropped);
        Equal("Hello from another app", box.Text);

        // The text is also offered as ANSI text (DataFormats.Text), as OLE's CF_UNICODETEXT converts.
        string asText = null;
        box.AddHandler(DragDrop.DropEvent, new DragEventHandler((s, e) => asText = e.Data.GetData(DataFormats.Text) as string), handledEventsToo: true);
        box.Text = string.Empty;
        True(window.DropText(inside.X, inside.Y, "again"));
        DoEvents();
        Equal("again", asText);

        // Over a TextBlock (AllowDrop false): refused, nothing changes.
        True(!window.DropText(outside.X, outside.Y, "ignored"));
        DoEvents();
        Equal("again", box.Text);
    }
}
