// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>Text boxes ask whether they can paste (their context menu, a toolbar's Paste button) while the clipboard is empty.</summary>
public sealed class EmptyClipboardTests : ModernTest
{
    [Test]
    public void Paste_CannotRun()
    {
        Clipboard.Clear();
        foreach (Control box in new Control[] { new TextBox(), new PasswordBox(), new RichTextBox() })
        {
            Host(box, 200, 100);
            True(!ApplicationCommands.Paste.CanExecute(null, box), box.GetType().Name);
        }

        Clipboard.SetText("text");
        var text = new TextBox();
        Host(text, 200, 100);
        True(ApplicationCommands.Paste.CanExecute(null, text), "with a text");
        Clipboard.Clear();
    }

    [Test]
    public void RightClick_OpensTheMenu()
    {
        Clipboard.Clear();
        var box = new TextBox { Text = "text" };
        HeadlessWindow window = Host(box, 200, 100);
        Point p = CenterOf(box);
        window.MouseMove(p.X, p.Y);
        window.Click(p.X, p.Y, PointerButton.Right);
        DoEvents();
        window.Key(0x1B);
        DoEvents();
    }
}
