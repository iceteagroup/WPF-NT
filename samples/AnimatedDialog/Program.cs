// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;

namespace AnimatedDialog;

/// <summary>Runs the sample in a window.</summary>
public static class Program
{
    [STAThread]
    public static int Main() => new Application().Run(new MainWindow());
}
