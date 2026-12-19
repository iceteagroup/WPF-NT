using System.Windows;

namespace Company.WpfApp1;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
#if (mcp != "off")
    public App()
    {
#if (mcp == "debug")
//-:cnd:noEmit
#if DEBUG
        // MCP: an AI agent (wpf-nt mcp) can inspect and drive the running app (desktop platforms).
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            EnableMcp();
#endif
//+:cnd:noEmit
#else
        // MCP: an AI agent (wpf-nt mcp) can inspect and drive the running app (desktop platforms).
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            EnableMcp();
#endif
    }
#endif
#if (markup)

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        new MainWindow().Show();
    }
#endif
}
