// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using WpfNt.Windows;

namespace WpfNt.Modern.Tests;

/// <summary><c>Window.ShowDialogAsync</c> (WpfNt.Windows.WindowExtensions): modal without a nested dispatcher frame.</summary>
public sealed class ShowDialogAsyncTests : ModernTest
{
    [Test]
    public void ShowDialogAsync_ReturnsAtOnce_ModalUntilClosed_CompletesWithResult()
    {
        int clicks = 0;
        var button = new Button { Content = "Main", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        HeadlessWindow main = Host(new StackPanel { Children = { button } }, 400, 300);
        Window mainWindow = Window.GetWindow(button);
        var dialog = new Window { Owner = mainWindow, Width = 120, Height = 80, WindowStyle = WindowStyle.None, Content = new Border() };

        Task<bool?> task = dialog.ShowDialogAsync();
        True(!task.IsCompleted, "returns while the dialog is open");
        True(dialog.IsVisible, "shown");
        DoEvents();

        // Modal: the owner takes no input.
        Point p = CenterOf(button);
        main.Click(p.X, p.Y);
        DoEvents();
        Equal(0, clicks);
        True(!task.IsCompleted, "still open");

        dialog.DialogResult = true;
        DoEvents();
        True(task.IsCompleted, "completed when closed");
        Equal<bool?>(true, task.Result);
        True(!dialog.IsVisible, "closed");

        // The owner takes input again.
        main.Click(p.X, p.Y);
        DoEvents();
        Equal(1, clicks);
    }

    [Test]
    public void ShowDialogAsync_ClosedWithoutResult_IsFalse_AndAwaitContinues()
    {
        Host(new Border(), 200, 100);
        var dialog = new Window { Width = 100, Height = 60, WindowStyle = WindowStyle.None, Content = new Border() };
        bool? result = null;
        bool continued = false;
        async void Run()
        {
            result = await dialog.ShowDialogAsync();
            continued = true;
        }

        Run();
        DoEvents();
        True(!continued, "awaiting");
        dialog.Close();
        DoEvents();
        True(continued, "continued after close");
        Equal<bool?>(false, result);
    }

    [Test]
    public void ShowDialogAsync_TwoDialogs_NoNestedFrames()
    {
        Host(new Border(), 200, 100);
        var first = new Window { Width = 100, Height = 60, WindowStyle = WindowStyle.None, Content = new Border() };
        var second = new Window { Width = 100, Height = 60, WindowStyle = WindowStyle.None, Content = new Border() };
        Task<bool?> a = first.ShowDialogAsync();
        Task<bool?> b = second.ShowDialogAsync();

        // Closing the first one first is fine (a nested ShowDialog would have to unwind the second one first).
        first.DialogResult = true;
        DoEvents();
        True(a.IsCompleted && !b.IsCompleted, "first completed, second open");
        second.DialogResult = false;
        DoEvents();
        Equal<bool?>(true, a.Result);
        Equal<bool?>(false, b.Result);
        Throws<InvalidOperationException>(() => first.ShowDialogAsync());
    }
}
