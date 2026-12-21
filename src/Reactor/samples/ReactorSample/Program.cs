// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Reactor;

namespace ReactorSample;

public static class Program
{
    [STAThread]
    public static int Main() => ReactorApp.Run<MainPage>("NT Reactor on WPF NT", 720, 640);
}
