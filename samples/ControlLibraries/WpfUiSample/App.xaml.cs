// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
namespace WpfUiSample;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (s, a) => Console.Error.WriteLine("UNHANDLED (dispatcher): " + a.Exception);
        AppDomain.CurrentDomain.UnhandledException += (s, a) => Console.Error.WriteLine("UNHANDLED: " + a.ExceptionObject);
        base.OnStartup(e);
    }
}
