// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Threading;

namespace System.Windows.Controls;

public sealed class TempDialogTests
{
    [WpfTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Escape_WithADialogBehind(bool enabled)
    {
        Button cancel = new() { Content = "Cancel", IsCancel = true };
        ContextMenu menu = new() { IsEnabled = enabled, PlacementTarget = cancel, Placement = Primitives.PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Width = 100, Height = 20 });
        Window dialog = new() { Content = cancel, Left = 50, Top = 50, Width = 300, Height = 200, Topmost = true };
        string log = "";
        dialog.ContentRendered += (_, _) => dialog.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            dialog.Activate();
            cancel.Focus();
            menu.IsOpen = true;
            Pump();
            IntPtr hwnd = new WindowInteropHelper(dialog).Handle;
            log += $"active {dialog.IsActive}, focus {Input.Keyboard.FocusedElement?.GetType().Name}, menu open {menu.IsOpen}; ";
            for (int i = 0; i < 2; i++)
            {
                IntPtr target = GetFocus() is var f && f != IntPtr.Zero ? f : hwnd;
                PostMessage(target, 0x100, 0x1B, 0x00010001);
                PostMessage(target, 0x101, 0x1B, unchecked((nint)0xC0010001));
                Pump();
                log += $"after Escape {i + 1}: menu open {menu.IsOpen}, dialog visible {dialog.IsVisible}; ";
            }

            if (dialog.IsVisible)
            {
                dialog.Close();
            }
        });
        dialog.ShowDialog();
        Assert.Fail("RESULT enabled " + enabled + ": " + log);

        static void Pump()
        {
            for (int i = 0; i < 5; i++)
            {
                Thread.Sleep(30);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();
}
