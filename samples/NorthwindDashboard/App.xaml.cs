// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Threading;

namespace NorthwindDashboard;

/// <summary>The application: its resources are the Northwind theme (Themes/Northwind.xaml).</summary>
public partial class App : Application
{
    public App()
    {
        // Works around a WPF NT issue: a popup that was just closed (the search palette) can still be in the layout
        // queue, and measuring it throws in Popup.PopupSecurityHelper.GetTransformToDevice (no presentation source).
        // The popup is gone, so the layout pass is safe to drop.
        DispatcherUnhandledException += (s, e) =>
        {
            if (e.Exception is NullReferenceException && e.Exception.StackTrace?.Contains("Popup.PopupSecurityHelper.GetTransformToDevice", StringComparison.Ordinal) == true)
            {
                Console.Error.WriteLine("Ignored: WPF NT measured a closed popup (Popup.GetTransformToDevice).");
                e.Handled = true;
            }
        };
    }

    /// <summary>Whether the map loads no tiles (the snapshot mode: no network, deterministic frames).</summary>
    public static bool OfflineMaps { get; set; }
}
