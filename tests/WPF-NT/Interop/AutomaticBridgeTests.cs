// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Threading;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Controls;
using WinFormsApplication = System.Windows.Forms.Application;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The bridge installs itself (docs/INTEROP.md, "Applications"): a WPF NT application that uses winforms-nt without
/// <c>WindowsFormsHost.EnableWindowsFormsInterop()</c> gets WPF NT windows, not winforms-nt's headless platform. This
/// class sorts first, so the bridge is not yet installed explicitly by the other tests' static constructors.
/// </summary>
public sealed class AutomaticBridgeTests : ModernTest
{
    /// <summary>
    /// winforms-nt loaded on a worker thread of a WPF NT application (ILSpy's start): WPF NT's hook asks the bridge from
    /// that thread, and the bridge must be winforms-nt's platform before that thread goes on, not only once the
    /// application's dispatcher runs an operation: a winforms-nt call on the application's thread in between (ILSpy asks
    /// for <c>Screen.AllScreens</c>) would otherwise make winforms-nt choose its own, invisible headless platform.
    /// Sorts before the other test of this class, so it installs the bridge in this process.
    /// </summary>
    [Test]
    public void Bridge_AskedFromWorkerThread_IsThePlatformAtOnce()
    {
        bool initializedBefore = WinFormsBridge.IsInitialized;
        System.Windows.Threading.Dispatcher dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        bool enabled = false;
        string platform = null;
        var worker = new Thread(() =>
        {
            enabled = WinFormsBridge.TryEnableAutomatically(dispatcher);
            platform = WinFormsApplication.Platform.Name;
        });
        worker.Start();

        // This thread runs no dispatcher operation until the worker is done.
        worker.Join();
        True(enabled, $"the bridge is installed (it was {(initializedBefore ? "already" : "not yet")} installed before)");
        Equal("WPF NT", platform);

        // Its part on the dispatcher's thread follows: a form shown on this thread is a WPF NT window.
        DoEvents();
        using var form = new System.Windows.Forms.Form { Text = "winforms-nt", Width = 240, Height = 160 };
        form.Show();
        DoEvents();
        True(form.Visible);
        form.Close();
        DoEvents();
    }

    [Test]
    public void WinFormsNt_InWpfApplication_UsesBridge_WithoutExplicitEnable()
    {
        // winforms-nt is loaded (this method references it) before the first WPF NT window: creating the window
        // installs WPF NT's hook, which finds winforms-nt loaded and installs the bridge.
        var window = new Window { Width = 200, Height = 120, Content = new TextBlock { Text = "WPF" } };
        window.Show();
        DoEvents();
        Equal("WPF NT", WinFormsApplication.Platform.Name);

        // A Windows Forms form shown by application code is a WPF NT window.
        using var form = new System.Windows.Forms.Form { Text = "winforms-nt", Width = 240, Height = 160 };
        form.Show();
        DoEvents();
        True(form.Visible);
        form.Close();
        DoEvents();
        window.Close();
    }
}
