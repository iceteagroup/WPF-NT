// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace WpfNt.Modern.Tests;

/// <summary>A closed window, its presentation source and its surface are not kept in memory.</summary>
public sealed class ClosedWindowMemoryTests : ModernTest
{
    // Its own frame: no local keeps the window alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference ShowAndClose()
    {
        var window = new Window { Width = 200, Height = 100, Content = new Button { Content = "Text" } };
        window.Show();
        DoEvents();
        window.Close();
        DoEvents();
        return new WeakReference(window);
    }

    // The composition thread may read the window's creation after it closed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ShowAndCloseAtOnce()
    {
        var window = new Window { Width = 200, Height = 100 };
        window.Show();
        window.Close();
        return new WeakReference(window);
    }

    private void Freed(List<WeakReference> windows)
    {
        // The last one may stay: the focus and the mouse remember the last element.
        for (int i = 0; i < 20 && windows.Count(w => w.IsAlive) > 1; i++)
        {
            DoEvents();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Thread.Sleep(10);
        }

        True(windows.Count(w => w.IsAlive) <= 1, $"{windows.Count(w => w.IsAlive)} of {windows.Count} closed windows are still in memory");
    }

    [Test]
    public void ClosedWindows_AreFreed() => Freed(Enumerable.Range(0, 5).Select(_ => ShowAndClose()).ToList());

    [Test]
    public void WindowsClosedBeforeTheirFirstFrame_AreFreed() => Freed(Enumerable.Range(0, 20).Select(_ => ShowAndCloseAtOnce()).ToList());
}
