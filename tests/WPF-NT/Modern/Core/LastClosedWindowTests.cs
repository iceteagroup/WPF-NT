// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The window that had the keyboard focus and the mouse is freed after it closed, also when no other window takes them: an
/// application that stays open without a window (in the tray) doesn't keep the last one with its data.
/// </summary>
public sealed class LastClosedWindowTests : ModernTest
{
    [Test]
    public void TheLastUsedWindow_IsFreed()
    {
        var windows = new List<(string Name, WeakReference Window)>
        {
            ("shown", UseAndClose(_ => { })),
            ("typed in", UseAndClose(w => w.Type("text"))),
            ("clicked", UseAndClose(w => w.Click(20, 20))),
            ("clicked last", UseAndClose(w =>
            {
                w.Click(20, 20);
                w.Type("text");
            })),
        };
        for (int i = 0; i < 40 && windows.Any(w => w.Window.IsAlive); i++)
        {
            DoEvents();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Thread.Sleep(10);
        }

        Equal("", string.Join(", ", windows.Where(w => w.Window.IsAlive).Select(w => w.Name)));
        True(Keyboard.PrimaryDevice.ActiveSource is null && Keyboard.FocusedElement is null, "nothing has the focus");
        True(Mouse.PrimaryDevice.ActiveSource is null && Mouse.DirectlyOver is null, "nothing has the mouse");
    }

    /// <summary>The focused element hears that it lost the focus, once, when its window closes.</summary>
    [Test]
    public void Close_TakesTheFocusOnce_AndTheNextWindowGetsIt()
    {
        var first = new TextBox();
        var second = new TextBox();
        int lost = 0;
        first.LostKeyboardFocus += (_, _) => lost++;
        var owner = new Window { Width = 200, Height = 100, Content = second };
        var window = new Window { Width = 200, Height = 100, Content = first };
        owner.Show();
        second.Focus();
        DoEvents();
        window.Show();
        first.Focus();
        DoEvents();
        True(first.IsKeyboardFocused);
        window.Close();
        DoEvents();
        Equal(1, lost);
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        headless.Activate();
        DoEvents();
        True(second.IsKeyboardFocused, "the other window has it back");
        owner.Close();
        DoEvents();
    }

    // Its own frame: no local keeps the window alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference UseAndClose(Action<HeadlessWindow> use)
    {
        var box = new TextBox();
        var window = new Window { Width = 200, Height = 100, Content = box };
        window.Show();
        box.Focus();
        DoEvents();
        use(Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel));
        DoEvents();
        window.Close();
        DoEvents();
        return new WeakReference(window);
    }
}
