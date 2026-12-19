// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using RelayCrm.Controls;
using RelayCrm.Services;

namespace RelayCrm;

/// <summary>The application: its resources are Relay's layout styles over the WPF NT theme in use, and the views of the pages.</summary>
public partial class App : Application
{
    public App()
    {
        TextBoxTools.Register();

        // As the Wisej Application.ThreadException handler: an unexpected error is a toast, not the end of the app.
        DispatcherUnhandledException += (s, e) =>
        {
            Notify.Error("Unexpected error: " + e.Exception.GetBaseException().Message);
            Console.Error.WriteLine(e.Exception);
            e.Handled = true;
        };
    }
}
