// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace WpfNt.Modern.Tests;

/// <summary>Richer interaction with hosted winforms-nt controls: grids, popups, focus navigation, timers, dialogs.</summary>
public sealed class WindowsFormsHostInteractionTests : ModernTest
{
    static WindowsFormsHostInteractionTests() => WindowsFormsHost.EnableWindowsFormsInterop();

    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkDown = 0x28;
    private const int VkEscape = 0x1B;

    private static WF.DataGridView CreateGrid()
    {
        var grid = new WF.DataGridView
        {
            AllowUserToAddRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = WF.DataGridViewAutoSizeColumnsMode.Fill,
        };
        grid.Columns.Add("Product", "Product");
        grid.Columns.Add("Qty", "Qty");
        grid.Columns.Add(new WF.DataGridViewCheckBoxColumn { Name = "Shipped", HeaderText = "Shipped" });
        grid.Rows.Add("Chai", 12, true);
        grid.Rows.Add("Chang", 7, false);
        grid.Rows.Add("Aniseed Syrup", 30, false);
        grid.Rows.Add("Tofu", 4, true);
        return grid;
    }

    [Test]
    public void DataGridView_ClickSelectsCell_AndEditCommits()
    {
        WF.DataGridView grid = CreateGrid();
        var host = new WindowsFormsHost { Child = grid, Width = 360, Height = 150 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 400, 200, padding: new Thickness(20));

        SD.Rectangle cell = grid.GetCellDisplayRectangle(1, 2, false);
        Point p = PointIn(host, new Point(cell.X + cell.Width / 2, cell.Y + cell.Height / 2));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal(2, grid.CurrentCell.RowIndex);
        Equal(1, grid.CurrentCell.ColumnIndex);

        // Typing starts editing the current cell; Enter commits.
        window.Type("42");
        DoEvents();
        True(grid.IsCurrentCellInEditMode, "typing starts an edit");
        window.Key(VkReturn);
        DoEvents();
        Equal("42", grid.Rows[2].Cells[1].Value?.ToString());
        Snapshot(window, "Interop", "datagridview");
    }

    [Test]
    public void DataGridView_Wheel_Scrolls()
    {
        WF.DataGridView grid = CreateGrid();
        for (int i = 0; i < 40; i++)
        {
            grid.Rows.Add($"Item {i}", i, i % 2 == 0);
        }

        var host = new WindowsFormsHost { Child = grid, Width = 300, Height = 120 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 340, 160, padding: new Thickness(20));
        Equal(0, grid.FirstDisplayedScrollingRowIndex);
        Point p = CenterOf(host);
        window.MouseMove(p.X, p.Y);
        window.Wheel(p.X, p.Y, -2);
        DoEvents();
        True(grid.FirstDisplayedScrollingRowIndex > 0, $"scrolled to row {grid.FirstDisplayedScrollingRowIndex}");
    }

    [Test]
    public void ComboBox_Dropdown_OpensAsWpfPopup_AndSelects()
    {
        var combo = new WF.ComboBox { DropDownStyle = WF.ComboBoxStyle.DropDownList };
        combo.Items.AddRange(new object[] { "Red", "Green", "Blue" });
        combo.SelectedIndex = 0;
        var host = new WindowsFormsHost { Child = combo, Width = 160 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 260, 200, padding: new Thickness(20));

        Point p = CenterOf(host);
        window.Click(p.X, p.Y);
        DoEvents();
        True(combo.DroppedDown, "dropped down");
        HeadlessWindow popup = Windowing.Windows.LastOrDefault(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible);
        True(popup is not null, "the dropdown is a WPF NT popup window");

        // The dropdown sits below the combo box, in screen coordinates.
        True(popup.ScreenPosition.Y >= window.ScreenPosition.Y + (int)p.Y, $"popup at {popup.ScreenPosition.Y}, combo at {window.ScreenPosition.Y + p.Y}");
        Snapshot(popup, "Interop", "combobox-dropdown");

        // Keyboard: Down then Enter picks "Green".
        window.Key(VkDown);
        window.Key(VkReturn);
        DoEvents();
        True(!combo.DroppedDown, "closed by Enter");
        Equal("Green", combo.SelectedItem);
    }

    [Test]
    public void ComboBox_Dropdown_ClickOnItem()
    {
        var combo = new WF.ComboBox { DropDownStyle = WF.ComboBoxStyle.DropDownList };
        combo.Items.AddRange(new object[] { "Red", "Green", "Blue" });
        var host = new WindowsFormsHost { Child = combo, Width = 160 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 260, 200, padding: new Thickness(20));
        Point p = CenterOf(host);
        window.Click(p.X, p.Y);
        DoEvents();
        HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible);
        // The third of the three rows: their height is the theme's (the Windows 11 theme pads them past ItemHeight).
        popup.Click(20, popup.ClientSize.Height * 5 / 6);
        DoEvents();
        Equal("Blue", combo.SelectedItem);
        True(!combo.DroppedDown, "closed after the click");
    }

    [Test]
    public void ComboBox_Dropdown_ClosesOnClickOutsideHost()
    {
        var combo = new WF.ComboBox { DropDownStyle = WF.ComboBoxStyle.DropDownList };
        combo.Items.AddRange(new object[] { "Red", "Green", "Blue" });
        var host = new WindowsFormsHost { Child = combo, Width = 160 };
        var border = new Border { Height = 80, Background = System.Windows.Media.Brushes.Transparent };
        HeadlessWindow window = Host(new StackPanel { Children = { host, border } }, 260, 200, padding: new Thickness(20));
        Point p = CenterOf(host);
        window.Click(p.X, p.Y);
        DoEvents();
        True(combo.DroppedDown, "dropped down");
        Point outside = CenterOf(border);
        window.Click(outside.X, outside.Y);
        DoEvents();
        True(!combo.DroppedDown, "closed by a click elsewhere in the WPF window");
    }

    [Test]
    public void ContextMenuStrip_Opens_AndRunsItem()
    {
        int clicked = 0;
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Copy", null, (_, _) => clicked++);
        menu.Items.Add("Paste");
        var panel = new WF.Panel { BackColor = SD.Color.White, ContextMenuStrip = menu };
        var host = new WindowsFormsHost { Child = panel, Width = 200, Height = 100 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 300, 260, padding: new Thickness(20));
        Point p = CenterOf(host);
        window.Click(p.X, p.Y, PointerButton.Right);
        DoEvents();
        True(menu.Visible, "context menu shown");
        HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.Popup && w.IsVisible);
        Snapshot(popup, "Interop", "contextmenu");
        SD.Rectangle item = menu.Items[0].Bounds;
        popup.Click(item.X + 10, item.Y + (item.Height / 2));
        DoEvents();
        Equal(1, clicked);
        True(!menu.Visible, "closed after the click");
    }

    [Test]
    public void Tab_MovesThroughHostedControls_ThenLeavesHost()
    {
        var first = new WF.TextBox { Location = new SD.Point(4, 4), Width = 80, TabIndex = 0 };
        var second = new WF.TextBox { Location = new SD.Point(90, 4), Width = 80, TabIndex = 1 };
        var panel = new WF.Panel();
        panel.Controls.Add(first);
        panel.Controls.Add(second);
        var host = new WindowsFormsHost { Child = panel, Width = 180, Height = 32 };
        var before = new System.Windows.Controls.TextBox { Width = 100 };
        var after = new System.Windows.Controls.TextBox { Width = 100 };
        HeadlessWindow window = Host(new StackPanel { Children = { before, host, after } }, 260, 160, padding: new Thickness(10));

        before.Focus();
        DoEvents();
        window.Key(VkTab);
        DoEvents();
        True(host.IsKeyboardFocusWithin, "Tab enters the host");
        True(first.Focused, "the first hosted control is focused");
        window.Key(VkTab);
        DoEvents();
        True(second.Focused, "Tab moves to the second hosted control");
        window.Key(VkTab);
        DoEvents();
        True(after.IsKeyboardFocused, "Tab leaves the host to the next WPF element");
        window.Key(VkTab, KeyModifiers.Shift);
        DoEvents();
        True(second.Focused, "Shift+Tab enters the host at its last control");
    }

    [Test]
    public void Timer_Ticks_UnderWpfDispatcher()
    {
        var label = new WF.Label { Text = "0" };
        var host = new WindowsFormsHost { Child = label, Width = 100, Height = 24 };
        Host(new StackPanel { Children = { host } }, 160, 80);
        int ticks = 0;
        using var timer = new WF.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            ticks++;
            label.Text = ticks.ToString();
        };
        timer.Start();
        Wait(300);
        timer.Stop();
        True(ticks >= 3, $"ticks: {ticks}");
    }

    [Test]
    public void BeginInvoke_FromWorkerThread_RunsOnUiThread()
    {
        var label = new WF.Label { Text = "before" };
        var host = new WindowsFormsHost { Child = label, Width = 100, Height = 24 };
        Host(new StackPanel { Children = { host } }, 160, 80);
        int uiThread = Environment.CurrentManagedThreadId;
        int ranOn = -1;
        var worker = new Thread(() => label.BeginInvoke(new Action(() =>
        {
            ranOn = Environment.CurrentManagedThreadId;
            label.Text = "after";
        })));
        worker.Start();
        worker.Join();
        Wait(100);
        Equal(uiThread, ranOn);
        Equal("after", label.Text);
    }

    [Test]
    public void ShowDialog_RunsModal_InWpfWindow()
    {
        var button = new WF.Button { Text = "Open" };
        WF.DialogResult result = WF.DialogResult.None;
        bool shownAsWindow = false;
        button.Click += (_, _) =>
        {
            using var dialog = new WF.Form { Text = "Dialog", Size = new SD.Size(240, 140), StartPosition = WF.FormStartPosition.Manual, Location = new SD.Point(100, 100) };
            var ok = new WF.Button { Text = "OK", DialogResult = WF.DialogResult.OK, Location = new SD.Point(20, 20) };
            dialog.Controls.Add(ok);
            dialog.AcceptButton = ok;
            dialog.Shown += (_, _) => dialog.BeginInvoke(new Action(() =>
            {
                shownAsWindow = Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible && w.ClientSize.Width == 240);
                HeadlessWindow dialogWindow = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel && w.IsVisible);
                Snapshot(dialogWindow, "Interop", "dialog");
                dialogWindow.Key(VkReturn);
            }));
            result = dialog.ShowDialog();
        };
        var host = new WindowsFormsHost { Child = button, Width = 100, Height = 30 };
        HeadlessWindow window = Host(new StackPanel { Children = { host } }, 200, 100, padding: new Thickness(20));
        Point p = CenterOf(host);
        window.Click(p.X, p.Y);
        DoEvents();
        True(shownAsWindow, "the dialog is a WPF NT window");
        Equal(WF.DialogResult.OK, result);
    }

    /// <summary>
    /// A winforms-nt loop that waits (a modal dialog here; <c>Application.Run</c> of a Windows Forms application on the
    /// desktop runtime, docs/COMPATIBILITY.md) sleeps in WPF's loop until something happens. It used to end its wait at
    /// every dispatcher idle, a busy loop in which the platform's input was never read.
    /// </summary>
    [Test]
    public void ModalLoop_WhenIdle_WaitsInsteadOfSpinning()
    {
        True(WinFormsBridge.TryEnableForWindowsFormsApplication(), "the bridge is installed (the Windows Forms application entry point agrees)");
        int iterations = 0;
        void OnIdle(object? sender, EventArgs e) => iterations++;
        using var dialog = new WF.Form { Text = "Idle", Size = new SD.Size(200, 120), StartPosition = WF.FormStartPosition.Manual, Location = new SD.Point(60, 60) };
        dialog.Shown += (_, _) =>
        {
            WF.Application.Idle += OnIdle;
            var close = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            close.Tick += (_, _) =>
            {
                close.Stop();
                dialog.DialogResult = WF.DialogResult.OK;
            };
            close.Start();
        };
        WF.DialogResult result = dialog.ShowDialog();
        WF.Application.Idle -= OnIdle;
        Equal(WF.DialogResult.OK, result);
        True(iterations < 200, $"{iterations} iterations of the idle modal loop in 400 ms");
    }

    [Test]
    public void Visibility_Collapsed_HidesAdapter()
    {
        var textBox = new WF.TextBox();
        var host = new WindowsFormsHost { Child = textBox, Width = 120 };
        Host(new StackPanel { Children = { host } }, 200, 80);
        True(textBox.Visible, "visible");
        host.Visibility = Visibility.Collapsed;
        DoEvents();
        True(!textBox.Visible, "hidden with the host");
        host.Visibility = Visibility.Visible;
        DoEvents();
        True(textBox.Visible, "shown again");
    }
}
