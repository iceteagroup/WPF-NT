// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WpfNt.Platform;
using WpfNt.Platform.Dialogs;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The asynchronous forms of WPF's blocking calls (docs/WASM.md): <c>Application.RunAsync</c>,
/// <c>Window.ShowDialogAsync</c>, <c>MessageBox.ShowAsync</c>, <c>Dispatcher.PushFrameAsync</c> and
/// <c>DoEventsAsync</c>, <c>DragDrop.DoDragDropAsync</c> and the common dialogs' <c>ShowDialogAsync</c>, and the
/// headless platform's "no nested loops" mode (<see cref="HeadlessPlatform.NoNestedLoops"/>), in which the blocking
/// calls throw as in a web page whose browser has no JavaScript Promise Integration. An application with menus, combo
/// boxes, popups, dialogs, message boxes and drags runs in that mode: the browser's constraint, proved without a browser.
/// </summary>
public sealed class AsyncModalTests : ModernTest
{
    private static HeadlessDialogs Dialogs => Platform.HeadlessDialogs;

    /// <summary>
    /// Milliseconds of <c>DoEvents</c> that let the thread pool run the continuation of an await made without a
    /// synchronization context (the test's own code): in a page the pool only runs when the loop yields to the
    /// browser, which a busy loop does every 30 ms.
    /// </summary>
    private const int PoolTurn = 80;

    private static void NoNestedLoops(Action test)
    {
        Dialogs.Reset();
        Platform.NoNestedLoops = true;
        try
        {
            test();
        }
        finally
        {
            Platform.NoNestedLoops = false;
            Dialogs.Reset();
        }
    }

    private static T Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T e)
        {
            return e;
        }

        throw new Exception($"expected {typeof(T).Name}");
    }

    [Test]
    public void BlockingCallsSupported_FollowsThePlatform()
    {
        True(PlatformServices.BlockingCallsSupported, "the headless platform blocks by default");
        NoNestedLoops(() => True(!PlatformServices.BlockingCallsSupported, "not in the no nested loops mode"));
    }

    [Test]
    public void NoNestedLoops_BlockingCallsThrow_NamingTheAsyncForm()
    {
        HeadlessWindow main = Host(new Border { Width = 50, Height = 50 }, 200, 100);
        Window owner = Application.Current.Windows.OfType<Window>().Last();
        NoNestedLoops(() =>
        {
            var dialog = new Window { Width = 100, Height = 60 };
            True(Throws<PlatformNotSupportedException>(() => dialog.ShowDialog()).Message.Contains("ShowDialogAsync", StringComparison.Ordinal), "ShowDialog");
            True(!dialog.IsVisible, "nothing half shown");
            True(Throws<PlatformNotSupportedException>(() => MessageBox.Show("text")).Message.Contains("MessageBox.ShowAsync", StringComparison.Ordinal), "MessageBox.Show");
            Equal(0, Dialogs.MessageBoxes.Count);
            True(Throws<PlatformNotSupportedException>(() => new OpenFileDialog().ShowDialog()).Message.Contains("ShowDialogAsync", StringComparison.Ordinal), "OpenFileDialog.ShowDialog");
            True(Throws<PlatformNotSupportedException>(() => new SaveFileDialog().ShowDialog(owner)).Message.Contains("ShowDialogAsync", StringComparison.Ordinal), "SaveFileDialog.ShowDialog(owner)");
            True(Throws<PlatformNotSupportedException>(() => DragDrop.DoDragDrop(owner, "text", DragDropEffects.Copy)).Message.Contains("DoDragDropAsync", StringComparison.Ordinal), "DoDragDrop");
            True(Throws<PlatformNotSupportedException>(() => Application.Current.Run()).Message.Contains("RunAsync", StringComparison.Ordinal), "Application.Run");
            True(Throws<PlatformNotSupportedException>(() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background)).Message.Contains("InvokeAsync", StringComparison.Ordinal), "Invoke below Send");

            // A frame inside a running frame; the outermost one (the test's own pump) runs.
            Exception nested = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    Dispatcher.PushFrame(new DispatcherFrame());
                }
                catch (Exception e)
                {
                    nested = e;
                }
            }));
            DoEvents();
            True(nested is PlatformNotSupportedException && nested.Message.Contains("PushFrameAsync", StringComparison.Ordinal), "nested PushFrame: " + nested);
        });

        // Outside the mode they work again.
        Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.OK);
        Equal(MessageBoxResult.OK, MessageBox.Show("text"));
        Dialogs.Reset();
        True(main.IsVisible, "main window");
    }

    [Test]
    public void PushFrameAsync_CompletesWhenTheFrameEnds()
    {
        NoNestedLoops(() =>
        {
            var frame = new DispatcherFrame();
            Task task = Dispatcher.PushFrameAsync(frame);
            bool continued = false;
            async void Await()
            {
                await task;
                continued = true;
            }

            Await();
            DoEvents();
            True(!task.IsCompleted && !continued, "pending while the frame continues");
            frame.Continue = false;
            DoEvents(PoolTurn);
            True(task.IsCompleted && continued, "completed, and the awaiting code continued");

            // A frame that already ended; ExitAllFrames ends the frames that honor it.
            True(Dispatcher.PushFrameAsync(new DispatcherFrame { Continue = false }).IsCompleted, "an ended frame");
            Task honors = Dispatcher.PushFrameAsync(new DispatcherFrame());
            var stubborn = new DispatcherFrame(exitWhenRequested: false);
            Task ignores = Dispatcher.PushFrameAsync(stubborn);
            Dispatcher.ExitAllFrames();
            DoEvents(PoolTurn);
            True(honors.IsCompleted, "ExitAllFrames ends it");
            True(!ignores.IsCompleted, "but not a frame that does not exit when requested");
            stubborn.Continue = false;
            DoEvents(PoolTurn);
            True(ignores.IsCompleted, "which ends by itself");
        });
    }

    [Test]
    public void DoEventsAsync_CompletesAfterQueuedWork()
    {
        NoNestedLoops(() =>
        {
            var log = new List<string>();
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => log.Add("input")));
            dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => log.Add("render")));
            dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => log.Add("idle")));
            async void Run()
            {
                await dispatcher.DoEventsAsync();
                log.Add("after");
            }

            Run();
            Equal(0, log.Count);
            DoEvents(50);
            Equal("render,input,after", string.Join(",", log.Take(3)));
        });
    }

    [Test]
    public void MessageBoxShowAsync_Scripted_AndAnsweredLater()
    {
        HeadlessWindow main = Host(new Border(), 300, 200);
        Window owner = Application.Current.Windows.OfType<Window>().Last();
        NoNestedLoops(() =>
        {
            Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.No);
            Task<MessageBoxResult> first = MessageBox.ShowAsync(owner, "Delete?", "Northwind", MessageBoxButton.YesNo, MessageBoxImage.Question);
            DoEvents();
            Equal(MessageBoxResult.No, first.Result);
            PlatformMessageBoxRequest request = Dialogs.MessageBoxes.Single();
            Equal("Delete?", request.Text);
            Equal("Northwind", request.Title);
            Equal(PlatformMessageBoxButtons.YesNo, request.Buttons);
            True(ReferenceEquals(main, request.Owner), "owner");

            // Answered later: the owner takes no input meanwhile, and does again afterwards.
            var answer = new TaskCompletionSource<PlatformMessageBoxResult>();
            Dialogs.EnqueueMessageBox(_ => answer.Task);
            Task<MessageBoxResult> second = MessageBox.ShowAsync("Delete?", "Northwind", MessageBoxButton.YesNo);
            DoEvents();
            True(!second.IsCompleted, "open");
            True(!main.IsEnabled, "the owner is disabled while the box is open");
            answer.SetResult(PlatformMessageBoxResult.Of(PlatformMessageBoxButton.Yes));
            DoEvents();
            Equal(MessageBoxResult.Yes, second.Result);
            True(main.IsEnabled, "enabled again");
        });
    }

    [Test]
    public void MessageBoxShowAsync_DrawnByWpf_AnsweredByClickAndKeyboard()
    {
        Host(new Border(), 400, 300);
        NoNestedLoops(() =>
        {
            // No platform message box (Unavailable): WPF NT's own window, shown with ShowDialogAsync.
            Task<MessageBoxResult> task = MessageBox.ShowAsync("Delete the order?", "Northwind", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            DoEvents();
            True(!task.IsCompleted, "open");
            Window box = Application.Current.Windows.OfType<Window>().Last(w => w.Title == "Northwind");
            HeadlessWindow window = WindowOf(box);
            Snapshot(window, "Wasm", "messagebox.async");
            var yes = (Button)LogicalTreeHelper.FindLogicalNode(box, "ButtonYes");
            Point p = CenterOf(yes);
            window.Click(p.X, p.Y);
            DoEvents();
            Equal(MessageBoxResult.Yes, task.Result);
            True(!box.IsVisible, "closed");

            // Escape answers Cancel.
            task = MessageBox.ShowAsync("Save?", "Editor", MessageBoxButton.OKCancel);
            DoEvents();
            window = WindowOf(Application.Current.Windows.OfType<Window>().Last(w => w.Title == "Editor"));
            window.Key(0x1B);
            DoEvents();
            Equal(MessageBoxResult.Cancel, task.Result);
        });
    }

    [Test]
    public void DoDragDropAsync_DragsBetweenElements_WithoutANestedFrame()
    {
        var source = new Border { Width = 120, Height = 80, Background = Brushes.SteelBlue };
        var target = new Border { Width = 120, Height = 80, Background = Brushes.LightGray, AllowDrop = true, Margin = new Thickness(40, 0, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } }, 400, 120);
        var log = new List<string>();
        object dropped = null;
        target.DragEnter += (_, _) => log.Add("enter");
        target.DragOver += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        target.Drop += (_, e) =>
        {
            log.Add("drop");
            dropped = e.Data.GetData(DataFormats.UnicodeText);
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        int queries = 0;
        source.QueryContinueDrag += (_, _) => queries++;

        NoNestedLoops(() =>
        {
            Task<DragDropEffects> drag = null;
            bool returned = false;
            source.MouseMove += (_, e) =>
            {
                if (drag is null && e.LeftButton == MouseButtonState.Pressed)
                {
                    drag = DragDrop.DoDragDropAsync(source, "dragged text", DragDropEffects.Copy | DragDropEffects.Move);
                    returned = true;
                }
            };

            Point s = CenterOf(source), t = CenterOf(target);
            window.MouseMove(s.X, s.Y);
            window.MouseDown(s.X, s.Y);
            window.MouseMove(s.X + 6, s.Y);
            DoEvents();
            True(returned && drag is { IsCompleted: false }, "the drag started and DoDragDropAsync returned");
            window.MouseMove(t.X, t.Y);
            DoEvents();
            Equal("enter", string.Join(",", log));
            True(!drag.IsCompleted, "still dragging");
            window.MouseUp(t.X, t.Y);
            DoEvents();
            True(drag.IsCompleted, "the drop ended the drag");
            Equal(DragDropEffects.Copy, drag.Result);
            Equal("dragged text", dropped);
            Equal("enter,drop", string.Join(",", log));
            True(queries >= 2, $"QueryContinueDrag raised ({queries})");

            // Escape cancels a second drag; WPF's input works again afterwards.
            drag = null;
            window.MouseMove(s.X, s.Y);
            window.MouseDown(s.X, s.Y);
            window.MouseMove(s.X + 6, s.Y);
            DoEvents();
            True(drag is { IsCompleted: false }, "second drag");
            window.KeyDown(0x1B);
            window.KeyUp(0x1B);
            DoEvents();
            Equal(DragDropEffects.None, drag.Result);
            window.MouseUp(s.X + 6, s.Y);
            int clicks = 0;
            source.MouseLeftButtonUp += (_, _) => clicks++;
            window.Click(s.X, s.Y);
            DoEvents();
            Equal(1, clicks);
        });
    }

    [Test]
    public void TextDraggedBetweenTextBoxes_WithoutANestedFrame()
    {
        var from = new TextBox { Text = "drag me", Width = 200, Height = 32, FontSize = 16 };
        var to = new TextBox { Text = string.Empty, Width = 200, Height = 32, FontSize = 16, Margin = new Thickness(0, 40, 0, 0) };
        HeadlessWindow window = Host(new StackPanel { Children = { from, to } }, 300, 160);
        from.Focus();
        from.SelectAll();
        DoEvents();
        NoNestedLoops(() =>
        {
            Point start = PointIn(from, new Point(20, 16));
            Point end = CenterOf(to);
            window.MouseMove(start.X, start.Y);
            window.MouseDown(start.X, start.Y);
            for (int i = 1; i <= 4; i++)
            {
                window.MouseMove(start.X + (i * 5), start.Y + i);
            }

            DoEvents();
            window.MouseMove(end.X, end.Y);
            window.MouseMove(end.X + 2, end.Y);
            DoEvents();
            window.MouseUp(end.X + 2, end.Y);
            DoEvents();
            Equal("drag me", to.Text);
            Equal(string.Empty, from.Text);
        });
    }

    [Test]
    public void FileDialogs_ShowDialogAsync_Scripted_WithAwaitedPrompts()
    {
        Host(new Border(), 300, 200);
        Window owner = Application.Current.Windows.OfType<Window>().Last();
        string folder = Path.Combine(Path.GetTempPath(), "wpfnt-async-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        string existing = Path.Combine(folder, "report.txt");
        File.WriteAllText(existing, "x");
        NoNestedLoops(() =>
        {
            // Open.
            Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([existing]));
            var open = new OpenFileDialog { Filter = "Text|*.txt" };
            Task<bool?> opened = open.ShowDialogAsync(owner);
            DoEvents();
            Equal<bool?>(true, opened.Result);
            Equal(existing, open.FileName);
            Equal(PlatformFileDialogKind.Open, Dialogs.FileDialogs[0].Kind);

            // Canceled.
            Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Cancelled);
            Task<bool?> canceled = new OpenFileDialog().ShowDialogAsync();
            DoEvents();
            Equal<bool?>(false, canceled.Result);

            // Save over an existing file: the overwrite question is a message box, awaited; No shows the dialog
            // again, Yes accepts.
            Dialogs.Reset();
            Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([existing]));
            Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.No);
            Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([existing]));
            Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.Yes);
            var save = new SaveFileDialog { OverwritePrompt = true };
            Task<bool?> saved = save.ShowDialogAsync(owner);
            DoEvents();
            Equal<bool?>(true, saved.Result);
            Equal(existing, save.FileName);
            Equal(2, Dialogs.FileDialogs.Count);
            Equal(2, Dialogs.MessageBoxes.Count);
            Equal(PlatformMessageBoxButtons.YesNo, Dialogs.MessageBoxes[0].Buttons);

            // A folder.
            Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([folder]));
            var pick = new OpenFolderDialog();
            Task<bool?> picked = pick.ShowDialogAsync();
            DoEvents();
            Equal<bool?>(true, picked.Result);
            Equal(folder, pick.FolderName);
        });
    }

    [Test]
    public void FileDialog_ShowDialogAsync_DrawnByWpf()
    {
        Host(new Border(), 400, 300);
        string folder = Path.Combine(Path.GetTempPath(), "wpfnt-async-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes");
        NoNestedLoops(() =>
        {
            var dialog = new OpenFileDialog { Filter = "Text (*.txt)|*.txt", InitialDirectory = folder };
            Task<bool?> task = dialog.ShowDialogAsync();
            DoEvents();
            True(!task.IsCompleted, "open");
            Window chooser = Application.Current.Windows.OfType<Window>().Last(w => w.GetType().Namespace == "MS.Internal.WpfNt.Dialogs");
            HeadlessWindow window = WindowOf(chooser);
            ((TextBox)LogicalTreeHelper.FindLogicalNode(chooser, "FileName")).Text = "notes";
            Point p = CenterOf((Button)LogicalTreeHelper.FindLogicalNode(chooser, "Accept"));
            window.Click(p.X, p.Y);
            DoEvents();
            Equal<bool?>(true, task.Result);
            Equal(Path.Combine(folder, "notes.txt"), dialog.FileName);
        });
    }

    /// <summary>
    /// A small application driven by input only, in the no nested loops mode: a menu bar with a submenu, a context
    /// menu, a combo box, a popup, a tooltip, a modal dialog with a combo box of its own, a message box from the
    /// dialog, a drag. Any nested dispatcher frame anywhere in WPF would throw and fail the test.
    /// </summary>
    [Test]
    public void Application_WithMenusCombosPopupsDialogsAndDrags_RunsWithoutNestedLoops()
    {
        var log = new List<string>();
        var fileNew = new MenuItem { Header = "_New" };
        var recentOne = new MenuItem { Header = "One" };
        var fileRecent = new MenuItem { Header = "_Recent", Items = { recentOne } };
        var file = new MenuItem { Header = "_File", Items = { fileNew, fileRecent } };
        var menu = new Menu { Items = { file } };
        fileNew.Click += (_, _) => log.Add("new");
        recentOne.Click += (_, _) => log.Add("recent one");

        var combo = new ComboBox { Width = 140, Items = { "Alpha", "Beta", "Gamma" }, SelectedIndex = 0 };
        var contextItem = new MenuItem { Header = "Context action" };
        contextItem.Click += (_, _) => log.Add("context");
        var label = new TextBlock { Text = "Right click me", Width = 140, Height = 24, ContextMenu = new ContextMenu { Items = { contextItem } }, ToolTip = "A tooltip" };
        var popupButton = new Button { Content = "In popup", Width = 100, Height = 28 };
        popupButton.Click += (_, _) => log.Add("popup button");
        var toggle = new ToggleButton { Content = "Popup", Width = 100, Height = 28 };
        var popup = new Popup { PlacementTarget = toggle, Placement = PlacementMode.Bottom, StaysOpen = false, Child = new Border { Background = Brushes.White, Padding = new Thickness(8), Child = popupButton } };
        toggle.Checked += (_, _) => popup.IsOpen = true;
        var open = new Button { Content = "Edit...", Width = 100, Height = 28 };
        var source = new Border { Width = 60, Height = 28, Background = Brushes.SteelBlue };
        var target = new Border { Width = 60, Height = 28, Background = Brushes.LightGray, AllowDrop = true };
        target.Drop += (_, e) => log.Add("drop " + e.Data.GetData(DataFormats.UnicodeText));
        Task<DragDropEffects> drag = null;
        source.MouseMove += (_, e) =>
        {
            if (drag is null && e.LeftButton == MouseButtonState.Pressed)
            {
                drag = DragDrop.DoDragDropAsync(source, "payload", DragDropEffects.Copy);
            }
        };

        // The dialog: a combo box, OK asks with a message box before closing.
        Window dialog = null;
        ComboBox dialogCombo = null;
        Button ok = null;
        open.Click += async (_, _) =>
        {
            dialogCombo = new ComboBox { Width = 120, Items = { "Red", "Green" }, SelectedIndex = 0 };
            ok = new Button { Content = "OK", Width = 80, Height = 28 };
            dialog = new Window { Title = "Edit", Owner = Window.GetWindow(open), Width = 260, Height = 160, WindowStyle = WindowStyle.None, Content = new StackPanel { Children = { dialogCombo, ok } } };
            ok.Click += async (_, _) =>
            {
                if (await MessageBox.ShowAsync(dialog, "Save " + dialogCombo.SelectedItem + "?", "Edit", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    dialog.DialogResult = true;
                }
            };
            bool? result = await dialog.ShowDialogAsync();
            log.Add("dialog " + result + " " + dialogCombo.SelectedItem);
        };

        var panel = new StackPanel { Children = { menu, combo, label, toggle, popup, open, new StackPanel { Orientation = Orientation.Horizontal, Children = { source, target } } } };
        HeadlessWindow window = Host(panel, 420, 320);
        NoNestedLoops(() =>
        {
            // The menu bar: File > Recent > One, then File > New.
            Click(window, file);
            Click(PopupOf(fileRecent), fileRecent);
            Click(PopupOf(recentOne), recentOne);
            Click(window, file);
            Click(PopupOf(fileNew), fileNew);
            Equal("recent one,new", string.Join(",", log));
            log.Clear();

            // The combo box: open it, choose Gamma.
            Click(window, combo);
            True(combo.IsDropDownOpen, "drop-down open");
            var gamma = (ComboBoxItem)combo.ItemContainerGenerator.ContainerFromIndex(2);
            Click(PopupOf(gamma), gamma);
            Equal("Gamma", (string)combo.SelectedItem);
            True(!combo.IsDropDownOpen, "closed");

            // The context menu.
            Point c = CenterOf(label);
            window.Click(c.X, c.Y, PointerButton.Right);
            DoEvents(100);
            True(label.ContextMenu.IsOpen, "context menu open");
            Click(PopupOf(contextItem), contextItem);
            Equal("context", string.Join(",", log));
            log.Clear();

            // The tooltip.
            window.MouseMove(c.X, c.Y);
            window.MouseMove(c.X + 1, c.Y);
            DoEvents(1200);
            True(label.ToolTip is string && Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible), "tooltip shown");
            window.MouseMove(c.X, c.Y + 120);
            DoEvents(200);

            // The popup and the button inside it.
            Click(window, toggle);
            True(popup.IsOpen, "popup open");
            Click(PopupOf(popupButton), popupButton);
            Equal("popup button", string.Join(",", log));
            popup.IsOpen = false;
            log.Clear();
            DoEvents();

            // The dialog: its combo box, OK, the message box (No keeps it open, Yes closes it).
            Click(window, open);
            True(dialog is { IsVisible: true }, "dialog shown");
            HeadlessWindow dialogWindow = WindowOf(dialog);
            Click(dialogWindow, dialogCombo);
            var green = (ComboBoxItem)dialogCombo.ItemContainerGenerator.ContainerFromIndex(1);
            Click(PopupOf(green), green);
            Equal("Green", (string)dialogCombo.SelectedItem);
            int clicksOnMain = log.Count;
            Click(window, open); // modal: the main window takes no input
            Equal(clicksOnMain, log.Count);
            Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.No);
            Click(dialogWindow, ok);
            True(dialog.IsVisible, "No keeps the dialog open");
            Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.Yes);
            Click(dialogWindow, ok);
            True(!dialog.IsVisible, "Yes closes it");
            Equal("dialog True Green", string.Join(",", log));
            Equal("Save Green?", Dialogs.MessageBoxes[^1].Text);
            log.Clear();

            // The drag.
            Point s = CenterOf(source), t = CenterOf(target);
            window.MouseMove(s.X, s.Y);
            window.MouseDown(s.X, s.Y);
            window.MouseMove(s.X + 6, s.Y);
            DoEvents();
            window.MouseMove(t.X, t.Y);
            DoEvents();
            window.MouseUp(t.X, t.Y);
            DoEvents();
            True(drag is { IsCompleted: true }, "drag ended");
            Equal("drop payload", string.Join(",", log));
            Snapshot(window, "Wasm", "no-nested-loops.app");
        });
    }

    private static void Click(HeadlessWindow window, FrameworkElement element)
    {
        DoEvents();
        Point p = CenterOf(element);
        window.Click(p.X, p.Y);
        DoEvents(50);
    }

    private static HeadlessWindow WindowOf(Window window) => Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel && w.Title == window.Title && w.IsVisible);

    // The headless popup window an element of an open popup is shown in.
    private static HeadlessWindow PopupOf(FrameworkElement element)
    {
        DoEvents(50);
        PresentationSource source = PresentationSource.FromVisual(element) ?? throw new Exception("the element is not shown: " + element);
        IntPtr handle = ((System.Windows.Interop.IWin32Window)source).Handle;
        return Windowing.Windows.Last(w => w.Handle == handle);
    }
}

/// <summary>
/// <c>Application.RunAsync</c>, probed in processes of their own (an application ends with it, and a process has one):
/// not where there are no processes (the tests in a web page, tests/WPF-NT/Wasm).
/// </summary>
[OnlyOn("Linux", "Windows", "macOS")]
public sealed class RunAsyncTests : ModernTest
{
    [Test]
    public void RunAsync_WhereTheThreadBlocks_RunsTheLoop_AndReturnsACompletedTask() => Equal("blocking completed=True exit=7 loaded=True", RunProbe("blocking"));

    [Test]
    public void RunAsync_WhereItCannotBlock_ReturnsAtOnce_TheHostPumps_CompletesAtShutdown() => Equal("pumped completedAtOnce=False exit=7 loaded=True", RunProbe("pumped"));

    // Application.RunAsync ends its application, and a process has one: probed in a process of its own.
    private static string RunProbe(string mode)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath) { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(RunAsyncTests).Assembly.Location);
        start.ArgumentList.Add(RunAsyncProbe.Argument);
        start.ArgumentList.Add(mode);
        using Process process = Process.Start(start);
        string output = process.StandardOutput.ReadToEnd();
        True(process.WaitForExit(60000), "the probe ended");
        return output.Split('\n').LastOrDefault(l => l.StartsWith("PROBE ", StringComparison.Ordinal))?.Substring(6).Trim() ?? "no result (exit " + process.ExitCode + "): " + output;
    }
}
