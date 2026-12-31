// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace TreeTable;

/// <summary>Runs the sample; the argument is a theme ("Dark", "Bootstrap.Light", ...).</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Application application = new() { ThemeMode = new ThemeMode(args.Length > 0 ? args[0] : "System") };
        return application.Run(new MainWindow());
    }
}
