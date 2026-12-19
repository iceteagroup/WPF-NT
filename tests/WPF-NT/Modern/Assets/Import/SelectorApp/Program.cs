// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using Acme;

namespace SelectorApp;

internal sealed class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
