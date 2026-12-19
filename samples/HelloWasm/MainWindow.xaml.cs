// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WpfNt.Platform;

namespace HelloWasm;

/// <summary>
/// The main window: a text box, a button, a combo box and a menu, and both forms of the modal calls. The asynchronous
/// ones (<c>MessageBox.ShowAsync</c>, <c>ShowDialogAsync</c>) work in every browser; the blocking ones work where the
/// browser has JavaScript Promise Integration and report the exception elsewhere.
/// </summary>
public partial class MainWindow : Window
{
    private int _clicks;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    public MainWindow()
    {
        InitializeComponent();
        Mode.Text = PlatformServices.BlockingCallsSupported
            ? "This browser has JavaScript Promise Integration: blocking calls (ShowDialog, MessageBox.Show) work too."
            : "This browser has no JavaScript Promise Integration: blocking calls throw; the asynchronous ones work.";

        // A dispatcher timer: it keeps ticking while dialogs are open, in both modes.
        _timer.Tick += (_, _) => Progress.Value = (Progress.Value + 2) % 100;
        _timer.Start();
        for (int i = 1; i <= 60; i++)
        {
            Items.Items.Add($"Item {i}");
        }

        // Scroll chaining (touch.js): a horizontal list in the vertical page, a multi-line text box.
        for (int i = 1; i <= 30; i++)
        {
            Strip.Items.Add($"Card {i}");
        }

        Notes.Text = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"Note line {i}"));
    }

    private void OnItemSelected(object sender, SelectionChangedEventArgs e) => Report($"Selected {Items.SelectedItem}");

    // The browser's file picker: the picked file is copied into the page's in-memory file system.
    private async void OnOpenFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*", Multiselect = true };
        if (await dialog.ShowDialogAsync(this) == true)
        {
            string first = dialog.FileNames[0];
            Report($"Opened {dialog.FileNames.Length}: {System.IO.Path.GetFileName(first)}, {new System.IO.FileInfo(first).Length} bytes, \"{System.IO.File.ReadAllText(first).Trim()}\"");
        }
        else
        {
            Report("Open canceled");
        }
    }

    // The browser's save picker (Chromium), or a download of the file written after the dialog.
    private async void OnSaveFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Text files (*.txt)|*.txt", FileName = "hello.txt" };
        if (await dialog.ShowDialogAsync(this) == true)
        {
            System.IO.File.WriteAllText(dialog.FileName, Echo.Text);
            Report($"Saved {System.IO.Path.GetFileName(dialog.FileName)}");
        }
        else
        {
            Report("Save canceled");
        }
    }

    // The main window is the page: Hide(), a state other than Maximized and the system commands change nothing;
    // Close() ends the application (the tab closes where the browser allows it, else the end page is shown).
    private void OnHideMain(object sender, RoutedEventArgs e)
    {
        Hide();
        ReportWindow("Hide");
    }

    private void OnMinimizeMain(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
        ReportWindow("Minimized");
    }

    private void OnSystemClose(object sender, RoutedEventArgs e)
    {
        SystemCommands.MinimizeWindow(this);
        SystemCommands.CloseWindow(this);
        ReportWindow("SystemCommands");
    }

    private void OnCloseMain(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel |= CancelClose.IsChecked == true;
        TestHook.Log($"closing cancel={e.Cancel}");
    }

    // After the dispatcher has done what the call queued: what the window says about itself.
    private void ReportWindow(string what) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        Report($"{what}: IsVisible={IsVisible} WindowState={WindowState} WindowStyle={WindowStyle} size={ActualWidth:0}x{ActualHeight:0}"));

    private void Report(string text)
    {
        Status.Text = text;
        TestHook.Log("status " + text);
    }

    private void OnClick(object sender, RoutedEventArgs e) => Report($"Clicked {++_clicks} time{(_clicks == 1 ? string.Empty : "s")}");

    private void OnNameChanged(object sender, RoutedEventArgs e) => UpdateEcho();

    private void OnGreetingChanged(object sender, SelectionChangedEventArgs e) => UpdateEcho();

    private void UpdateEcho()
    {
        if (Echo is null || NameBox is null)
        {
            return;
        }

        string greeting = (Greeting.SelectedItem as ComboBoxItem)?.Content as string ?? "Hello";
        string text = $"{greeting}, {(NameBox.Text.Length > 0 ? NameBox.Text : "world")}";
        Echo.Text = Shout.IsChecked == true ? text.ToUpperInvariant() + "!" : text;
        TestHook.Log("echo " + Echo.Text);
    }

    private async void OnMessageAsync(object sender, RoutedEventArgs e)
    {
        MessageBoxResult result = await MessageBox.ShowAsync(this, "Delete the order?", "Northwind", MessageBoxButton.YesNo, MessageBoxImage.Question);
        Report("MessageBox.ShowAsync: " + result);
    }

    private async void OnDialogAsync(object sender, RoutedEventArgs e)
    {
        var dialog = new EditDialog { Owner = this };
        bool? result = await dialog.ShowDialogAsync();
        Report($"ShowDialogAsync: {result} ({dialog.Customer.Text}, {dialog.Quantity.Text})");
    }

    private void OnMessageSync(object sender, RoutedEventArgs e)
    {
        try
        {
            MessageBoxResult result = MessageBox.Show(this, "Delete the order?", "Northwind", MessageBoxButton.YesNo, MessageBoxImage.Question);
            Report("MessageBox.Show: " + result);
        }
        catch (PlatformNotSupportedException ex)
        {
            Report("MessageBox.Show threw: " + ex.Message);
        }
    }

    private void OnDialogSync(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new EditDialog { Owner = this };
            bool? result = dialog.ShowDialog();
            Report($"ShowDialog: {result} ({dialog.Customer.Text}, {dialog.Quantity.Text})");
        }
        catch (PlatformNotSupportedException ex)
        {
            Report("ShowDialog threw: " + ex.Message);
        }
    }

    // A nested dispatcher frame ended by a timer: the "DoEvents" idiom.
    private void OnFrameSync(object sender, RoutedEventArgs e)
    {
        try
        {
            var frame = new DispatcherFrame();
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                if (++ticks == 5)
                {
                    timer.Stop();
                    frame.Continue = false;
                }
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            Report($"Nested PushFrame: returned after {ticks} timer ticks");
        }
        catch (PlatformNotSupportedException ex)
        {
            Report("PushFrame threw: " + ex.Message);
        }
    }
}
